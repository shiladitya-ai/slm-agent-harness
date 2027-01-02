using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4d self-test: Work queue API logic over a temp ticket store plus
// static UI contract checks (data-testid / ARIA / escaping). No server, no
// network, no model. The HTTP layer is a thin route over WorkQueue; the
// origin/content-type guard is tested directly via UiServer.IsPostAllowed.
public static class WorkQueueSelfTest
{
    public static int Run(string workspaceRoot)
    {
        var checks = new List<(string Name, bool Ok)>();
        void Check(string name, bool ok) => checks.Add((name, ok));

        var tmp = Path.Combine(Path.GetTempPath(), "spindle-work-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            var store = new TicketStore(tmp);

            // Needs-me: fresh ticket, next=triage. Also the user's real
            // shape: assessed import, next=spec, skipped-verified evidence.
            var fresh = TicketWorkOrder.Create("Fresh <script>alert(1)</script> goal", RiskTier.Medium);
            store.Save(fresh);
            var imported = TicketWorkOrder.Create("Add retry to payment client", RiskTier.Medium);
            store.Save(imported);
            var assess = WorkQueue.Assess(tmp, imported.Id,
                new WorkQueue.AssessRequest(true, true, true, false, true));
            var assessJson = Json(assess);
            Check("assess apply: entry spec (plan approval blocked)",
                assessJson.GetProperty("entryStation").GetString() == "spec" &&
                assessJson.GetProperty("applied").GetBoolean());
            Check("assess apply: blocked skip reported",
                assessJson.GetProperty("blockedSkips").GetArrayLength() == 1);

            // Running: a station Running, nothing Failed.
            var running = TicketWorkOrder.Create("Running work", RiskTier.Low);
            store.Save(running);
            store.Checkpoint(running.Id, "implement", StationState.Running);

            // Done: every station completed/skipped.
            var done = TicketWorkOrder.Create("Finished work", RiskTier.Low);
            foreach (var s in done.StationPlan) s.State = StationState.Completed;
            store.Save(done);

            // Failed beats Running: human attention first.
            var failed = TicketWorkOrder.Create("Failed work", RiskTier.High);
            store.Save(failed);
            store.Checkpoint(failed.Id, "implement", StationState.Running);
            store.Checkpoint(failed.Id, "verify", StationState.Failed);

            var list = Json(WorkQueue.List(tmp));
            var counts = list.GetProperty("counts");
            Check("buckets: needs-me=3 running=1 done=1",
                counts.GetProperty("needsMe").GetInt32() == 3 &&
                counts.GetProperty("running").GetInt32() == 1 &&
                counts.GetProperty("done").GetInt32() == 1);
            var importedSummary = list.GetProperty("tickets").EnumerateArray()
                .First(t => t.GetProperty("id").GetString() == imported.Id);
            Check("imported ticket: needs-me, next=spec",
                importedSummary.GetProperty("bucket").GetString() == "needs-me" &&
                importedSummary.GetProperty("nextStation").GetString() == "spec");

            var detail = Json(WorkQueue.Detail(tmp, imported.Id));
            var plan = detail.GetProperty("ticket").GetProperty("stationPlan");
            var skipped = plan.EnumerateArray()
                .Where(s => s.GetProperty("state").GetString() == "SkippedVerified").ToList();
            Check("detail: 4 skipped-verified with evidence",
                skipped.Count == 4 && skipped.All(s =>
                    s.GetProperty("evidence").GetArrayLength() > 0));
            Check("detail: decision recorded",
                detail.GetProperty("ticket").GetProperty("decisions").GetArrayLength() == 1);
            var ribbon = detail.GetProperty("ribbon").EnumerateArray().ToList();
            Check("ribbon: Intake done, Plan active, Ship pending",
                ribbon.First(r => r.GetProperty("stage").GetString() == "Intake")
                      .GetProperty("state").GetString() == "done" &&
                ribbon.First(r => r.GetProperty("stage").GetString() == "Plan")
                      .GetProperty("state").GetString() == "active" &&
                ribbon.First(r => r.GetProperty("stage").GetString() == "Ship")
                      .GetProperty("state").GetString() == "pending");
            Check("detail: unknown ticket -> null",
                WorkQueue.Detail(tmp, "ticket-00000000000000-000000") is null);

            var resume = Json(WorkQueue.ResumeReport(tmp, imported.Id));
            Check("resume report: next=spec, skips listed, budget present",
                resume.GetProperty("nextStation").GetString() == "spec" &&
                resume.GetProperty("skippedVerified").GetArrayLength() == 4 &&
                resume.TryGetProperty("budget", out _));

            // Preview assess must not mutate the ticket.
            var before = store.Load(fresh.Id)!.Decisions.Count;
            WorkQueue.Assess(tmp, fresh.Id,
                new WorkQueue.AssessRequest(true, false, false, true, false));
            Check("assess preview: no mutation",
                store.Load(fresh.Id)!.Decisions.Count == before &&
                store.Load(fresh.Id)!.EntryPoint is null);

            // Security guard (existing UI audit rule, now directly tested).
            Check("origin: foreign origin POST rejected",
                !UiServer.IsPostAllowed("https://evil.example", "application/json", 5080));
            Check("origin: non-JSON POST rejected",
                !UiServer.IsPostAllowed("http://localhost:5080", "text/plain", 5080));
            Check("origin: same-origin JSON POST allowed",
                UiServer.IsPostAllowed("http://localhost:5080", "application/json; charset=utf-8", 5080));
            Check("origin: no-Origin JSON POST allowed (CLI/curl)",
                UiServer.IsPostAllowed(null, "application/json", 5080));

            // Phase 4e story summaries over the same temp store.
            var home = Json(StorySummary.Home(tmp));
            Check("home: needs-me count + list from tickets",
                home.GetProperty("needsMeCount").GetInt32() == 3 &&
                home.GetProperty("needsMe").GetArrayLength() == 3);
            Check("home: one next step names a waiting ticket",
                home.GetProperty("nextStep").GetString()!.Contains("Open Work"));
            Check("home: readiness + stations built reported",
                home.GetProperty("readiness").TryGetProperty("score", out _) &&
                home.GetProperty("stationsBuilt").GetInt32() >= 4 &&
                home.GetProperty("stationsTotal").GetInt32() == 14);
            Check("brain: default model is tuned spindle-qwen3-4b",
                StorySummary.DefaultLocalModel == "spindle-qwen3-4b" &&
                new HarnessConfig().LocalModel == "spindle-qwen3-4b" &&
                home.GetProperty("setup").GetProperty("defaultLocalModel").GetString() == "spindle-qwen3-4b");
            var stations = Json(StorySummary.Stations());
            Check("factory: 14 stations, built carry scores",
                stations.GetProperty("stations").GetArrayLength() == 14 &&
                stations.GetProperty("stations").EnumerateArray()
                    .Where(x => x.GetProperty("built").GetBoolean())
                    .All(x => x.GetProperty("measuredScore").ValueKind != JsonValueKind.Null));
            var connect = Json(StorySummary.Connect(tmp));
            Check("connect: categories + honest degraded count",
                connect.GetProperty("categories").GetArrayLength() == 5 &&
                connect.GetProperty("degradedCount").GetInt32() == 0 &&
                connect.GetProperty("contractCount").GetInt32() == 4);
            Check("factory train: past/current/next derived deterministically",
                stations.GetProperty("pastCount").GetInt32() == 8 &&
                stations.GetProperty("currentCount").GetInt32() == 1 &&
                stations.GetProperty("nextCount").GetInt32() == 5 &&
                stations.GetProperty("currentId").GetString() == "dependency-upgrade" &&
                stations.GetProperty("nextThree").GetArrayLength() == 3 &&
                stations.GetProperty("stations").EnumerateArray()
                    .Count(x => x.GetProperty("state").GetString() == "current") == 1 &&
                stations.GetProperty("stations").EnumerateArray()
                    .Where(x => x.GetProperty("state").GetString() == "next")
                    .Select(x => x.GetProperty("todoNumber").GetInt32())
                    .SequenceEqual(Enumerable.Range(1, 5)));
            Check("factory: station payload carries full contract",
                stations.GetProperty("stations").EnumerateArray().All(x =>
                    x.GetProperty("input").GetString()!.Length > 0 &&
                    x.GetProperty("output").GetString()!.Length > 0 &&
                    x.GetProperty("verifier").GetString()!.Length > 0 &&
                    x.GetProperty("entryCriteria").GetString()!.Length > 0 &&
                    x.GetProperty("exitCriteria").GetString()!.Length > 0 &&
                    x.GetProperty("evalSuite").GetString()!.Length > 0));
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }

        // Static UI contract: Playwright selectors, ARIA, escaping, empty state.
        var page = Path.Combine(workspaceRoot, "ui", "index.html");
        var html = File.Exists(page) ? File.ReadAllText(page) : "";
        foreach (var testid in new[]
                 {
                     "nav-work", "work-badge", "work-tab-needs-me", "work-tab-running",
                     "work-tab-done", "work-list", "work-detail", "work-ribbon",
                     "work-assess-preview", "work-assess-apply", "work-resume",
                     "work-empty", "work-evidence-branch-diff", "work-evidence-ci-green",
                     "work-evidence-approved-spec", "work-evidence-trivial",
                 })
            Check($"ui: data-testid {testid}", html.Contains($"data-testid=\"{testid}\""));
        Check("ui: ARIA tablist + labels",
            html.Contains("role=\"tablist\"") && html.Contains("aria-label=\"Work queue\""));
        Check("ui: ticket text rendered through esc()",
            html.Contains("esc(t.goal)") && html.Contains("esc(s.evidence"));
        Check("ui: empty state has exact create command",
            html.Contains("spindle ticket create ."));
        Check("ui: work header + empty state show intake command",
            html.Contains("spindle intake github"));
        Check("ui: ticket source chip rendered escaped",
            html.Contains("work-source-chip") && html.Contains("esc(t.sourceId)"));
        Check("ui: story ribbon rendered from API stages",
            html.Contains("d.ribbon.map") && html.Contains("work-ribbon"));

        // Phase 4e: exactly five story items, no lost views, two badges.
        Check("ui: exactly 5 story nav items",
            System.Text.RegularExpressions.Regex.Matches(html, "<button data-v=").Count == 5);
        foreach (var testid in new[]
                 {
                     "nav-home", "nav-factory", "nav-brain", "nav-connect",
                     "connect-badge", "footer-palette", "footer-terminal",
                     "footer-settings", "health-dot", "palette", "palette-input",
                     "home-needs-count", "home-readiness", "home-next-step",
                     "home-setup", "factory-line", "factory-summary", "factory-legend",
                     "factory-train-box", "factory-detail", "connect-list",
                     "factory-tab-stations", "factory-tab-tasks", "factory-tab-terminal",
                     "factory-tab-results", "factory-tab-commands", "factory-tab-requirements",
                     "brain-tab-models", "brain-tab-routing", "brain-tab-memory",
                     "brain-tab-evals", "connect-tab-providers", "connect-tab-mcp",
                     "panel-stations", "panel-tasks", "panel-terminal", "panel-results",
                     "panel-commands", "panel-requirements", "panel-brain-models",
                     "panel-brain-routing", "panel-brain-memory", "panel-brain-evals",
                     "panel-connect-providers", "panel-connect-mcp",
                 })
            Check($"ui: data-testid {testid}", html.Contains($"data-testid=\"{testid}\""));
        Check("ui: only two badges (work + connect)",
            System.Text.RegularExpressions.Regex.Matches(html, "class=\"badge\"").Count == 2);
        Check("ui: header model label is spindle-qwen3-4b",
            html.Contains("SLM Agent Harness · local spindle-qwen3-4b"));
        Check("factory train: single train box, sequential carriages",
            html.Contains("factory-train-box") && html.Contains("class=\"carriage ${x.state}\"") &&
            html.Contains("grid-template-columns:repeat(14,168px)") &&
            html.Contains("overflow-x:auto"));
        Check("work: spec run/view/approve/send-back wired",
            html.Contains("work-spec-run") && html.Contains("work-spec-view") &&
            html.Contains("work-spec-approve") && html.Contains("work-spec-sendback") &&
            html.Contains("/spec-approve"));
        Check("work: implement run/preview buttons wired",
            html.Contains("work-implement-run") && html.Contains("work-implement-dry") &&
            html.Contains("/implement"));
        Check("work: testgen run/preview buttons wired",
            html.Contains("work-testgen-run") && html.Contains("work-testgen-dry") &&
            html.Contains("/testgen"));
        Check("work: triage run/preview buttons wired",
            html.Contains("work-triage-run") && html.Contains("work-triage-dry") &&
            html.Contains("/triage"));
        Check("factory train: past/current/next visual language + legend",
            html.Contains(".carriage.past") && html.Contains(".carriage.current") &&
            html.Contains(".carriage.next") && html.Contains("Past — built") &&
            html.Contains("Current — build frontier") && html.Contains("Next todo"));
        Check("factory train: phase bands + aria-current + detail panel",
            html.Contains("phase-band") && html.Contains("aria-current") &&
            html.Contains("selectStation") && html.Contains("factory-detail"));
        Check("factory train: contract detail renders real fields",
            html.Contains("esc(x.input)") && html.Contains("esc(x.verifier)") &&
            html.Contains("esc(x.evalSuite)") && html.Contains("esc(x.reviewPolicy)"));
        Check("ui polish: content capped and centered, not left-huddled",
            html.Contains("max-width:1440px") && html.Contains("margin:0 auto"));
        Check("ui: Ctrl+K palette wired",
            html.Contains("openPalette") && html.Contains("ctrlKey"));

        var failedCount = 0;
        foreach (var (name, ok) in checks)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
            if (!ok) failedCount++;
        }
        Console.WriteLine(failedCount == 0
            ? $"Work queue self-test: ALL PASS ({checks.Count}/{checks.Count})"
            : $"Work queue self-test: {failedCount} FAILED ({checks.Count - failedCount}/{checks.Count})");
        return failedCount == 0 ? 0 : 1;
    }

    private static JsonElement Json(object? value) =>
        JsonDocument.Parse(JsonSerializer.Serialize(value,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }))
            .RootElement.Clone();
}
