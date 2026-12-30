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
        Check("ui: story ribbon rendered from API stages",
            html.Contains("d.ribbon.map") && html.Contains("work-ribbon"));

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
