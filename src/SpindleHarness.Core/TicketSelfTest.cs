using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4a gate self-test (locked design §10 step 1):
//   1. Kill mid-station, restart, resume from the ticket alone — completed
//      stations verified-not-repeated, budget cumulative.
//   2. Import an existing branch and enter at Review with skip evidence
//      shown; high risk forbids Security/spec skips.
//   3. Handoff packet unknown fields round-trip (forward compat, §2.5)
//      and entry validation rejects hash mismatch / missing verifier.
// Run: spindle ticket selftest [workspace]. Exit code 0 = all pass.
// This proves the slice mechanics; the Phase 4a gate itself is only
// passed when this runs green on the owner's machine (see
// docs/phase4a-ticket-workorders.md).

public static class TicketSelfTest
{
    public static bool Run(string workspaceRoot, TextWriter output)
    {
        var failures = 0;
        void Check(string name, bool condition, string detail = "")
        {
            output.WriteLine($"{(condition ? "PASS" : "FAIL")}  {name}" +
                             (detail.Length > 0 ? $"  ({detail})" : ""));
            if (!condition) failures++;
        }

        var root = Path.Combine(workspaceRoot, ".spindle", "selftest-" +
                                Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            // --- 1. Kill mid-station -> resume from ticket alone ---
            var store = new TicketStore(root);
            var ticket = TicketWorkOrder.Create("Add retry to payment client", RiskTier.Medium);
            ticket.AcceptanceChecks.Add(new AcceptanceCheck
                { Id = "ac-1", Description = "build green", Status = AcceptanceStatus.Pending });
            store.Save(ticket);
            store.Checkpoint(ticket.Id, "triage", StationState.Completed,
                evidence: ["class=feature route=spec"],
                budgetDelta: new BudgetConsumed { Tokens = 1200, CostUsd = 0.01m, ModelCalls = 1 });
            store.Checkpoint(ticket.Id, "readiness", StationState.Completed,
                evidence: ["score=82 gaps=1"],
                budgetDelta: new BudgetConsumed { Tokens = 300, ModelCalls = 0 });
            store.Checkpoint(ticket.Id, "spec", StationState.Running,
                budgetDelta: new BudgetConsumed { Tokens = 500, ModelCalls = 1 });
            // Simulate kill: drop every in-memory reference, fresh store.
            var restarted = new TicketStore(root);
            var report = restarted.Resume(ticket.Id);
            Check("resume: next station is interrupted spec",
                report.NextStation == "spec" && report.InterruptedMidStation,
                $"next={report.NextStation}");
            Check("resume: completed verified-not-repeated",
                report.Completed.SequenceEqual(["triage", "readiness"]),
                string.Join(",", report.Completed));
            Check("resume: budget cumulative across kill",
                report.Budget.Tokens == 2000 && report.Budget.ModelCalls == 2,
                $"tokens={report.Budget.Tokens} calls={report.Budget.ModelCalls}");
            var reloaded = restarted.Load(ticket.Id)!;
            Check("resume: acceptance checks + pins survive",
                reloaded.AcceptanceChecks.Count == 1 &&
                reloaded.Pins.Model.Length > 0 && reloaded.SchemaVersion == 1);

            // --- 2. Import branch -> enter at Review with skip evidence ---
            var imported = TicketWorkOrder.Create("Imported PR work", RiskTier.Medium);
            var assessment = EntryAssessment.Assess(imported, new ArtifactState
            {
                HasBranchDiff = true, DiffHash = "abc123def4567890",
                HasApprovedSpec = true, SpecHash = "spec999",
                CiGreen = true, CiCommitHash = "abc123def4567890",
                NonTrivialScope = false,
            });
            Check("assess: entry at code-review", assessment.EntryStation == "code-review");
            Check("assess: implement skipped-verified with diff evidence",
                assessment.Skips.Any(s => s.Station == "implement" &&
                                          s.Evidence.Contains("abc123def456")));
            Check("assess: verify skipped only on exact CI hash",
                assessment.Skips.Any(s => s.Station == "verify"));
            EntryAssessment.Apply(imported, assessment, actor: "rule");
            Check("assess: applied skips visible on ticket, decision recorded",
                imported.Station("implement")!.State == StationState.SkippedVerified &&
                imported.EntryPoint == "code-review" && imported.Decisions.Count == 1);

            var ciMismatch = EntryAssessment.Assess(
                TicketWorkOrder.Create("x", RiskTier.Low),
                new ArtifactState
                {
                    HasBranchDiff = true, DiffHash = "aaa111",
                    CiGreen = true, CiCommitHash = "bbb222",
                });
            Check("assess: CI green on wrong hash does not skip verify",
                ciMismatch.Skips.All(s => s.Station != "verify"));

            var highRisk = EntryAssessment.Assess(
                TicketWorkOrder.Create("x", RiskTier.High),
                new ArtifactState
                {
                    HasBranchDiff = true, DiffHash = "abc123def4567890",
                    HasApprovedSpec = true, SpecHash = "spec999",
                    HasSecurityScan = true, SecurityScanHash = "abc123def4567890",
                    NonTrivialScope = true,
                });
            Check("assess: high risk forbids security + spec skips",
                highRisk.BlockedSkips.Any(b => b.Station == "security") &&
                highRisk.BlockedSkips.Any(b => b.Station == "spec") &&
                highRisk.Skips.All(s => s.Station is not ("security" or "spec")));

            var fresh = EntryAssessment.Assess(
                TicketWorkOrder.Create("x", RiskTier.Low), new ArtifactState());
            Check("assess: fresh item enters at triage, no skips",
                fresh.EntryStation == "triage" && fresh.Skips.Count == 0);

            // --- 3. Handoff packet compat + entry validation ---
            var packetJson = """
                {"schemaVersion":1,"ticketId":"t1","fromStation":"implement",
                 "toStation":"code-review","artifactRef":"diff.patch",
                 "artifactHash":"hash42","futureField":{"nested":true},
                 "verifierResults":[{"name":"build","passed":true}],
                 "review":{"gateType":"none"}}
                """;
            var packet = JsonSerializer.Deserialize<HandoffPacket>(
                packetJson, TicketStore.JsonOptions)!;
            var roundTrip = JsonSerializer.Serialize(packet, TicketStore.JsonOptions);
            Check("packet: unknown fields preserved round-trip",
                roundTrip.Contains("futureField"));
            Check("packet: entry validation passes on matching hash + verifier",
                packet.ValidateEntry("hash42", ["build"]) is null);
            Check("packet: entry validation rejects hash mismatch",
                packet.ValidateEntry("other", ["build"]) is not null);
            Check("packet: entry validation rejects missing verifier",
                packet.ValidateEntry("hash42", ["tests"]) is not null);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
        }

        output.WriteLine(failures == 0
            ? "Ticket self-test: ALL PASS"
            : $"Ticket self-test: {failures} FAILURE(S)");
        return failures == 0;
    }
}
