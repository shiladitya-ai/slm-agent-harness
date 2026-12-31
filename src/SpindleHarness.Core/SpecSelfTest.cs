using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4h spec self-test + golden eval runner. Self-test uses fake model
// gateways (zero network): schema draft, deterministic validation rejects,
// labelled fallback, hash-bound approval (mismatch refuses), send-back
// supersedes, dry-run writes nothing, readiness checkpointed by spec run.
// Golden eval scores structure/coverage/options/risks/executable ratio on
// held-out labelled tickets (lab/phase4/spec-golden.jsonl) — never used
// as prompt examples.

public static class SpecSelfTest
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

    private const string GoodDraft = """
        {"problem":"Payment client retries hammer downstream on transient failures without backoff, amplifying outages.",
         "goals":["Bounded retry with jitter","Only transient errors retried"],
         "nonGoals":["Changing payment provider","Queue redesign"],
         "acceptanceChecks":[
           {"ticketCheckId":"ac-1","check":"Exponential backoff with jitter, max 3 attempts","executable":true,"verification":"Unit test asserts attempt count and delay bounds with fake clock"},
           {"ticketCheckId":"ac-2","check":"Retry only on transient errors (408/429/5xx)","executable":true,"verification":"Unit tests per status class assert retry or no-retry"}],
         "options":[
           {"name":"Polly-style resilience pipeline","summary":"Wrap calls in a retry policy with jittered exponential backoff.","tradeoffs":"Battle-tested semantics; new dependency and policy tuning surface."},
           {"name":"Hand-rolled retry loop","summary":"Explicit loop with delay calculation in the client.","tradeoffs":"No dependency; easy to get jitter/cancellation subtly wrong."}],
         "chosenOption":"Polly-style resilience pipeline",
         "decisionRationale":"Context: transient downstream failures. Decision: standard resilience pipeline. Consequences: bounded retries, observable attempts, dependency accepted.",
         "risks":[{"risk":"Retry storm across instances","mitigation":"Jitter plus max attempts plus circuit breaker threshold"}],
         "rollout":"Draft PR, deterministic tests, human hash approval before merge.",
         "rollback":"Revert the PR; policy removal restores previous behaviour.",
         "openQuestions":[],
         "assumptions":["Assumed the client already surfaces HTTP status codes to the retry layer"]}
        """;

    private const string BadDraft = """
        {"problem":"x","goals":[],"nonGoals":[],
         "acceptanceChecks":[{"ticketCheckId":"ac-9","check":"something else","executable":true,"verification":"test"}],
         "options":[{"name":"Only option","summary":"do it","tradeoffs":"none"}],
         "chosenOption":"Other","decisionRationale":"because",
         "risks":[],"rollout":"","rollback":"",
         "openQuestions":["Which colour?"],
         "assumptions":[]}
        """;

    public static int Run()
    {
        var checks = new List<(string Name, bool Ok)>();
        void Check(string name, bool ok) => checks.Add((name, ok));
        var ws = Path.Combine(Path.GetTempPath(),
            "spindle-spec-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        try
        {
            var store = new TicketStore(ws);
            TicketWorkOrder Make(string goal, bool triaged = true)
            {
                var t = TicketWorkOrder.Create(goal, RiskTier.High);
                t.AcceptanceChecks =
                [
                    new() { Id = "ac-1", Description = "Exponential backoff with jitter, max 3 attempts" },
                    new() { Id = "ac-2", Description = "Retry only on transient errors (408/429/5xx)" },
                ];
                store.Save(t);
                if (triaged)
                    store.Checkpoint(t.Id, "triage", StationState.Completed,
                        ["category=bug risk=High route=readiness"]);
                return store.Load(t.Id)!;
            }

            // Model draft -> awaiting approval, readiness checkpointed.
            var t1 = Make("Add retry with jitter to payment client");
            var fake = new FakeGateway(GoodDraft);
            var r1 = SpecStation.RunAsync(ws, t1.Id, fake, "fake-model",
                dryRun: false, force: false, CancellationToken.None)
                .GetAwaiter().GetResult();
            var after1 = store.Load(t1.Id)!;
            Check("model: draft awaiting approval, hash + coverage",
                r1.Status == "draft-awaiting-approval" && r1.SpecHash.Length == 64 &&
                r1.ChecksCovered == 2 && r1.Options == 2 && !r1.UsedFallback);
            Check("spec run checkpoints readiness (entry criteria)",
                after1.Station("readiness")!.State == StationState.Completed);
            Check("draft is not completion: spec Pending, next=spec",
                after1.Station("spec")!.State == StationState.Pending &&
                after1.NextStation()?.Station == "spec");
            Check("spec markdown + packet written, blocking review gate",
                File.Exists(Path.Combine(ws, r1.SpecRef)) &&
                File.Exists(Path.Combine(ws, r1.HandoffPacketRef!)) &&
                File.ReadAllText(Path.Combine(ws, r1.HandoffPacketRef!))
                    .Contains("\"gateType\": \"blocking\""));

            // Approval: mismatch refuses, exact prefix approves -> implement.
            var refused = false;
            try { SpecStation.Approve(ws, t1.Id, "0000000"); }
            catch (InvalidOperationException) { refused = true; }
            Check("approval: hash mismatch refuses", refused &&
                store.Load(t1.Id)!.Station("spec")!.State == StationState.Pending);
            var approved = SpecStation.Approve(ws, t1.Id, r1.SpecHash[..12]);
            Check("approval: exact hash completes spec, next=implement",
                approved.Status == "approved" &&
                approved.NextStation == "implement" &&
                store.Load(t1.Id)!.Station("spec")!.State == StationState.Completed);

            // Edited spec invalidates approval (re-hash from disk).
            var t2 = Make("Add retry with jitter to payment client v2");
            var r2 = SpecStation.RunAsync(ws, t2.Id, new FakeGateway(GoodDraft),
                "fake-model", false, false, CancellationToken.None)
                .GetAwaiter().GetResult();
            File.AppendAllText(Path.Combine(ws, r2.SpecRef), "\nsneaky edit\n");
            var editRefused = false;
            try { SpecStation.Approve(ws, t2.Id, r2.SpecHash[..12]); }
            catch (InvalidOperationException) { editRefused = true; }
            Check("approval: edited spec refuses (hash re-read from disk)",
                editRefused);

            // Send-back supersedes packet and invalidates approval.
            var sent = SpecStation.SendBack(ws, t2.Id, "needs smaller scope");
            var approveAfterSendBack = false;
            try { SpecStation.Approve(ws, t2.Id, r2.SpecHash[..12]); }
            catch (InvalidOperationException) { approveAfterSendBack = true; }
            Check("send-back: superseded, approval invalidated, count recorded",
                sent.Status == "sent-back" && approveAfterSendBack &&
                store.Load(t2.Id)!.SendBackCount == 1);

            // Validation rejects bad draft -> labelled fallback, still valid.
            var t3 = Make("Add retry with jitter to payment client v3");
            var r3 = SpecStation.RunAsync(ws, t3.Id, new FakeGateway(BadDraft),
                "fake-model", false, false, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("validation: bad model draft rejected to labelled fallback",
                r3.UsedFallback && r3.ValidationErrors.Count == 0 &&
                r3.Evidence.Any(e => e.Contains("fallback")));
            var bad = JsonSerializer.Deserialize<SpecDraft>(BadDraft,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            Check("validation: missing sections/coverage/options named",
                SpecStation.Validate(bad, t3, "").Count >= 5);

            // Model unavailable -> fallback; dry-run writes nothing.
            var t4 = Make("Add retry with jitter to payment client v4");
            var r4 = SpecStation.RunAsync(ws, t4.Id, new ThrowingGateway(),
                "fake-model", dryRun: true, force: false, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("dry-run: fallback draft, nothing written",
                r4.UsedFallback && !r4.Applied &&
                !File.Exists(Path.Combine(ws, SpecStation.SpecRefFor(t4.Id))) &&
                store.Load(t4.Id)!.Station("readiness")!.State == StationState.Pending);

            // Entry criteria: untriaged ticket refused.
            var t5 = Make("Untriaged work", triaged: false);
            var entryRefused = false;
            try
            {
                SpecStation.RunAsync(ws, t5.Id, null, "rule-fallback",
                    false, false, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException) { entryRefused = true; }
            Check("entry: untriaged ticket refused", entryRefused);

            // Invented path must be labelled assumption.
            var invented = JsonSerializer.Deserialize<SpecDraft>(GoodDraft,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            invented.Problem += " Edit src/Payment/RetryClient.cs directly.";
            Check("validation: invented file path rejected unless assumed",
                SpecStation.Validate(invented, t1, t1.Goal)
                    .Any(e => e.Contains("invented file path")));
            invented.Assumptions.Add("Assumed path src/Payment/RetryClient.cs exists");
            Check("validation: assumed path labelled passes",
                !SpecStation.Validate(invented, t1, t1.Goal)
                    .Any(e => e.Contains("invented file path")));
        }
        finally
        {
            try { Directory.Delete(ws, recursive: true); } catch { }
        }

        var passed = 0;
        foreach (var (name, ok) in checks)
        {
            if (ok) passed++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
        }
        Console.WriteLine(passed == checks.Count
            ? $"Spec self-test: ALL PASS ({passed}/{checks.Count})"
            : $"Spec self-test: {passed}/{checks.Count} PASS");
        return passed == checks.Count ? 0 : 1;
    }

    private sealed class GoldenItem
    {
        public string Id { get; set; } = "";
        public string Goal { get; set; } = "";
        public string Risk { get; set; } = "Medium";
        public List<string> Constraints { get; set; } = new();
        public List<string> Checks { get; set; } = new();
    }

    /// Golden eval: structure/coverage/options/risks/executable scoring,
    /// deterministic over whatever draft the model (or fallback) produces.
    public static async Task<int> EvalAsync(string workspace,
        IModelGateway? gateway, string modelName, CancellationToken ct)
    {
        var path = Path.Combine(workspace, "lab", "phase4", "spec-golden.jsonl");
        if (!File.Exists(path))
        {
            Console.WriteLine($"Golden set not found: {path}");
            return 1;
        }
        var items = File.ReadAllLines(path)
            .Where(l => l.Trim().Length > 0)
            .Select(l => JsonSerializer.Deserialize<GoldenItem>(l,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!)
            .ToList();
        int structure = 0, coverage = 0, options = 0, risks = 0, executable = 0;
        foreach (var item in items)
        {
            var ticket = TicketWorkOrder.Create(item.Goal,
                Enum.TryParse<RiskTier>(item.Risk, true, out var risk)
                    ? risk : RiskTier.Medium);
            ticket.Constraints = item.Constraints;
            ticket.AcceptanceChecks = item.Checks.Select((c, i) =>
                new AcceptanceCheck { Id = $"ac-{i + 1}", Description = c }).ToList();
            var (draft, fallback, _) = await SpecStation.DraftAsync(
                ticket, "golden eval", [], gateway, modelName, ct);
            var errors = SpecStation.Validate(draft, ticket,
                item.Goal + " " + string.Join(" ", item.Constraints));
            var sOk = !errors.Any(e => e.Contains("missing") ||
                                       e.Contains("too thin") ||
                                       e.Contains("chosen option"));
            var cOk = !errors.Any(e => e.Contains("not covered"));
            var oOk = draft.Options.Count >= 2;
            var rOk = draft.Risks.Count > 0;
            var eOk = SpecStation.ExecutableRatio(draft) >= 0.8;
            structure += sOk ? 1 : 0; coverage += cOk ? 1 : 0;
            options += oOk ? 1 : 0; risks += rOk ? 1 : 0;
            executable += eOk ? 1 : 0;
            Console.WriteLine(
                $"{item.Id}  structure={(sOk ? "ok" : "FAIL")} " +
                $"coverage={(cOk ? "ok" : "FAIL")} options={draft.Options.Count} " +
                $"risks={draft.Risks.Count} " +
                $"executable={SpecStation.ExecutableRatio(draft):P0}" +
                (fallback ? " (fallback)" : ""));
        }
        var n = items.Count;
        Console.WriteLine(
            $"Spec golden eval ({modelName}, n={n}): structure {structure}/{n}, " +
            $"coverage {coverage}/{n}, options>=2 {options}/{n}, " +
            $"risks {risks}/{n}, executable>=80% {executable}/{n}");
        Console.WriteLine(
            "Catalog gate: >=80% checks executable; zero spec-less " +
            "implementations. This set is the first measure, not the gate itself.");
        return 0;
    }
}
