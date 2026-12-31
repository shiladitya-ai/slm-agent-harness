using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4g triage self-test + golden eval runner. Self-test uses fake
// model gateways (zero network): deterministic pre-checks, risk floor,
// duplicate routing, underspecified questions, fallback labelling,
// checkpoint + handoff packet, dry-run writes nothing, idempotence.
// Golden eval scores category/risk/route agreement on held-out labelled
// items (lab/phase4/triage-golden.jsonl) — never used as prompt examples.

public static class TriageSelfTest
{
    private sealed class FakeGateway(string response) : IModelGateway
    {
        public int Calls;
        public Task<string> CompleteStructuredAsync(string systemPrompt,
            string userPrompt, JsonElement schema, int maxTokens, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(response);
        }
    }

    private sealed class ThrowingGateway : IModelGateway
    {
        public Task<string> CompleteStructuredAsync(string systemPrompt,
            string userPrompt, JsonElement schema, int maxTokens, CancellationToken ct) =>
            throw new HttpRequestException("connection refused (fake)");
    }

    public static int Run()
    {
        var checks = new List<(string Name, bool Ok)>();
        void Check(string name, bool ok) => checks.Add((name, ok));
        var ws = Path.Combine(Path.GetTempPath(),
            "spindle-triage-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        try
        {
            var store = new TicketStore(ws);
            TicketWorkOrder Make(string goal, RiskTier risk, params string[] checks_)
            {
                var t = TicketWorkOrder.Create(goal, risk);
                t.AcceptanceChecks = checks_.Select((c, i) => new AcceptanceCheck
                    { Id = $"ac-{i + 1}", Description = c }).ToList();
                store.Save(t);
                return t;
            }

            // Fake model: feature, low risk suggestion, spec route.
            var fake = new FakeGateway(
                """{"category":"feature","risk":"low","route":"spec","confidence":0.9,"rationale":"clear feature","questions":[]}""");
            var t1 = Make("Add retry with jitter to payment client",
                RiskTier.Medium, "Backoff with jitter", "Tests cover timing");
            var r1 = TriageStation.RunAsync(ws, t1.Id, fake,
                "spindle-qwen3-4b", dryRun: false, force: false,
                CancellationToken.None).GetAwaiter().GetResult();
            var after1 = store.Load(t1.Id)!;
            Check("model: category from schema; spec route normalized to readiness (next in plan)",
                r1.Category == "feature" && r1.Route == "readiness" && !r1.UsedFallback &&
                r1.Evidence.Any(e => e.Contains("route spec -> readiness")));
            Check("risk floor: payment scope raises low suggestion, never lowers tier",
                r1.RiskFinal == "High" && after1.RiskTier == RiskTier.High);
            Check("checkpoint: triage Completed, next advances to readiness",
                after1.Station("triage")!.State == StationState.Completed &&
                r1.NextStation == "readiness");
            Check("handoff packet written + entry validation passes",
                r1.HandoffPacketRef is not null &&
                File.Exists(Path.Combine(ws, r1.HandoffPacketRef)) &&
                JsonSerializer.Deserialize<HandoffPacket>(
                    File.ReadAllText(Path.Combine(ws, r1.HandoffPacketRef)),
                    TicketStore.JsonOptions) is { } pkt &&
                pkt.ValidateEntry(pkt.ArtifactHash,
                    ["triage-schema", "duplicate-check", "risk-floor"]) is null);
            Check("budget: one model call recorded",
                after1.Budget.ModelCalls == 1);
            Check("decision recorded with model actor",
                after1.Decisions.Any(d => d.Actor == "model:spindle-qwen3-4b"));

            // Idempotence: second run reports already triaged, no model call.
            var callsBefore = fake.Calls;
            var r1b = TriageStation.RunAsync(ws, t1.Id, fake,
                "spindle-qwen3-4b", false, false, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("idempotent: already-triaged reported, zero extra model calls",
                r1b.Category == "(already triaged)" && fake.Calls == callsBefore);

            // Duplicate detection: near-identical goal routes needs-me.
            var t2 = Make("Add retry jitter payment client",
                RiskTier.Medium, "Backoff");
            var r2 = TriageStation.RunAsync(ws, t2.Id, fake,
                "spindle-qwen3-4b", false, false, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("duplicate: similarity threshold routes needs-me with question",
                r2.DuplicateOf == t1.Id && r2.Route == "needs-me" &&
                r2.Questions.Any(q => q.Contains("duplicate")));

            // Underspecified: no checks -> needs-me + acceptance question.
            var t3 = Make("Improve onboarding experience", RiskTier.Medium);
            var r3 = TriageStation.RunAsync(ws, t3.Id, null,
                "spindle-qwen3-4b", false, false, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("underspecified: needs-me, acceptance question, fallback labelled",
                r3.Underspecified && r3.Route == "needs-me" &&
                r3.Questions.Any(q => q.Contains("acceptance")) &&
                r3.UsedFallback && r3.Model == "rule-fallback");

            // Model unavailable -> labelled fallback, still completes.
            var t4 = Make("Fix crash on empty cart checkout",
                RiskTier.Medium, "Empty cart renders");
            var r4 = TriageStation.RunAsync(ws, t4.Id, new ThrowingGateway(),
                "spindle-qwen3-4b", false, false, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("fallback: model failure labelled, rule category bug",
                r4.UsedFallback && r4.Category == "bug" && r4.Route == "readiness" &&
                store.Load(t4.Id)!.Station("triage")!.State == StationState.Completed);

            // Out-of-contract model output -> fallback, not trusted.
            var bad = new FakeGateway(
                """{"category":"banana","risk":"low","route":"ship","confidence":1,"rationale":"x","questions":[]}""");
            var t5 = Make("Document deployment guide for engineers",
                RiskTier.Low, "Guide reviewed");
            var r5 = TriageStation.RunAsync(ws, t5.Id, bad,
                "spindle-qwen3-4b", false, false, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("contract: out-of-schema category/route rejected to fallback",
                r5.UsedFallback && r5.Category == "docs");

            // Spec route stands when readiness already skipped-verified.
            var t7 = Make("Add export scheduling to reports", RiskTier.Medium,
                "Schedule persists");
            var t7loaded = store.Load(t7.Id)!;
            t7loaded.Station("readiness")!.State = StationState.SkippedVerified;
            store.Save(t7loaded);
            var r7 = TriageStation.RunAsync(ws, t7.Id, fake,
                "spindle-qwen3-4b", dryRun: true, force: false,
                CancellationToken.None).GetAwaiter().GetResult();
            Check("route: spec stands when readiness skipped-verified",
                r7.Route == "spec");

            // Dry-run writes nothing.
            var t6 = Make("Add CSV export to reports", RiskTier.Medium, "CSV downloads");
            var r6 = TriageStation.RunAsync(ws, t6.Id, fake,
                "spindle-qwen3-4b", dryRun: true, force: false,
                CancellationToken.None).GetAwaiter().GetResult();
            var after6 = store.Load(t6.Id)!;
            Check("dry-run: classified, ticket untouched, no packet",
                !r6.Applied && after6.Station("triage")!.State == StationState.Pending &&
                after6.Budget.ModelCalls == 0 && r6.HandoffPacketRef is null);

            // Blocking-questions-only guard: model questions on a
            // specified, readiness-routed item are dropped with evidence.
            var chatty = new FakeGateway(
                """{"category":"feature","risk":"medium","route":"readiness","confidence":0.8,"rationale":"specified","questions":["Which library?","What about edge cases?"]}""");
            var t8 = Make("Add pagination to audit log view", RiskTier.Medium,
                "Pages render", "Cursor stable");
            var r8 = TriageStation.RunAsync(ws, t8.Id, chatty,
                "spindle-qwen3-4b", dryRun: true, force: false,
                CancellationToken.None).GetAwaiter().GetResult();
            Check("questions: non-blocking model questions dropped on readiness route",
                r8.Route == "readiness" && r8.Questions.Count == 0 &&
                r8.Evidence.Any(e => e.Contains("non-blocking")));

            // Needs-me keeps model questions: they are the blocking reason.
            var t9 = Make("Improve performance somehow", RiskTier.Medium);
            var r9 = TriageStation.RunAsync(ws, t9.Id, chatty,
                "spindle-qwen3-4b", dryRun: true, force: false,
                CancellationToken.None).GetAwaiter().GetResult();
            Check("questions: kept when route is needs-me (blocking)",
                r9.Route == "needs-me" && r9.Questions.Count > 0);

            // Similarity sanity.
            Check("similarity: identical goals 1.0, unrelated low",
                TriageStation.Similarity("add retry payment", "add retry payment") == 1.0 &&
                TriageStation.Similarity("add retry payment", "document deployment guide") < 0.3);
        }
        finally
        {
            try { Directory.Delete(ws, recursive: true); } catch { /* temp */ }
        }

        foreach (var (name, ok) in checks)
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
        var passed = checks.Count(c => c.Ok);
        Console.WriteLine(passed == checks.Count
            ? $"Triage self-test: ALL PASS ({passed}/{checks.Count})"
            : $"Triage self-test: {passed}/{checks.Count} PASS");
        return passed == checks.Count ? 0 : 1;
    }

    /// Golden eval: held-out labelled items scored for category, risk and
    /// route agreement. Route = next station after triage (plan order
    /// triage -> readiness -> spec), so specified items label readiness.
    /// Risk is scored twice, neither gamed: suggested (model/fallback
    /// judgement alone) and final (after starting tier + deterministic
    /// floor, which may legitimately raise above the label).
    public static async Task<int> EvalAsync(string workspace,
        IModelGateway? gateway, string modelName, CancellationToken ct)
    {
        var path = Path.Combine(workspace, "lab", "phase4", "triage-golden.jsonl");
        if (!File.Exists(path))
        {
            Console.WriteLine($"Golden set not found: {path}");
            return 2;
        }
        var items = File.ReadAllLines(path)
            .Where(l => l.Trim().Length > 0)
            .Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
        int catOk = 0, riskSuggestedOk = 0, riskFinalOk = 0, routeOk = 0, qOk = 0;
        foreach (var item in items)
        {
            var ticket = TicketWorkOrder.Create(
                item.GetProperty("title").GetString()!, RiskTier.Medium);
            ticket.Constraints = [item.GetProperty("body").GetString() ?? ""];
            ticket.AcceptanceChecks = item.GetProperty("checks").EnumerateArray()
                .Select((c, i) => new AcceptanceCheck
                    { Id = $"ac-{i + 1}", Description = c.GetString() ?? "" }).ToList();
            var r = await TriageStation.ClassifyAsync(
                ticket, [], gateway, modelName, ct);
            var cat = r.Category == item.GetProperty("category").GetString();
            var riskLabel = item.GetProperty("risk").GetString();
            var riskSuggested = r.RiskSuggested == riskLabel;
            var riskFinal = r.RiskFinal == riskLabel;
            var route = r.Route == item.GetProperty("route").GetString();
            var q = (r.Questions.Count > 0) ==
                    item.GetProperty("expectQuestions").GetBoolean();
            catOk += cat ? 1 : 0;
            riskSuggestedOk += riskSuggested ? 1 : 0;
            riskFinalOk += riskFinal ? 1 : 0;
            routeOk += route ? 1 : 0; qOk += q ? 1 : 0;
            Console.WriteLine(
                $"{item.GetProperty("id").GetString()}  cat={r.Category}{(cat ? "" : "!=" + item.GetProperty("category").GetString())} " +
                $"risk={r.RiskSuggested}->{r.RiskFinal}{(riskFinal ? "" : "!=" + riskLabel)} " +
                $"route={r.Route}{(route ? "" : "!=" + item.GetProperty("route").GetString())} " +
                $"q={r.Questions.Count}{(q ? "" : " (unexpected)")}" +
                (r.UsedFallback ? " [fallback]" : ""));
        }
        var n = items.Count;
        Console.WriteLine(
            $"Triage golden eval ({(gateway is null ? "rule fallback" : modelName)}, n={n}): " +
            $"category {catOk}/{n} ({100.0 * catOk / n:F0}%), " +
            $"risk-suggested {riskSuggestedOk}/{n} ({100.0 * riskSuggestedOk / n:F0}%), " +
            $"risk-final {riskFinalOk}/{n} ({100.0 * riskFinalOk / n:F0}%), " +
            $"route {routeOk}/{n} ({100.0 * routeOk / n:F0}%), " +
            $"questions {qOk}/{n}");
        Console.WriteLine(
            "Catalog gate is >=90% agreement on a 100-item human-labelled set; " +
            "this 20-item set is the first measure, not the gate itself.");
        return 0;
    }
}
