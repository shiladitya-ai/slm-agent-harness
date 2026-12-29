namespace SpindleHarness.Core;

// Phase 4a — Entry assessment (locked design §2.3 state discovery,
// §2.4 judgement matrix). Read-only and deterministic: given observed
// artifact state, propose an entry station and a skip list with evidence
// per skip. Entry is proposed, never assumed — a human confirms or
// overrides (auto-apply only low tier with complete evidence, recorded).
//
// Skip rules (§2.3): a station is skipped only when its exit criteria are
// demonstrably met by existing artifacts on the exact hash. Risk tier can
// forbid skipping outright: Security is never skipped for high/critical;
// plan approval (spec) is never skipped for non-trivial scope.

/// Observed state of existing artifacts. In 4a these flags come from CLI
/// arguments / local probes; provider adapters (4c+) fill them from PR/CI
/// read-back. Hashes tie evidence to the exact artifact assessed.
public sealed class ArtifactState
{
    public bool HasApprovedSpec { get; set; }
    public string? SpecHash { get; set; }
    public bool HasBranchDiff { get; set; }
    public string? DiffHash { get; set; }
    public bool CiGreen { get; set; }
    public string? CiCommitHash { get; set; }
    public bool HasReviewPacket { get; set; }
    public string? ReviewDiffHash { get; set; }
    public bool HasSecurityScan { get; set; }
    public string? SecurityScanHash { get; set; }
    /// Non-trivial scope forbids skipping plan approval (§2.3).
    public bool NonTrivialScope { get; set; } = true;
}

public sealed record ProposedSkip(string Station, string Evidence);
public sealed record BlockedSkip(string Station, string Reason);

public sealed record AssessmentResult(
    string EntryStation,
    IReadOnlyList<ProposedSkip> Skips,
    IReadOnlyList<BlockedSkip> BlockedSkips,
    string Rationale,
    bool MayAutoApply);

public static class EntryAssessment
{
    public static AssessmentResult Assess(TicketWorkOrder ticket, ArtifactState state)
    {
        var skips = new List<ProposedSkip>();
        var blocked = new List<BlockedSkip>();
        var highRisk = ticket.RiskTier is RiskTier.High or RiskTier.Critical;

        void TrySkip(string station, bool evidenceMet, string evidence, string? forbidReason)
        {
            if (!evidenceMet) return;
            if (forbidReason is not null) blocked.Add(new BlockedSkip(station, forbidReason));
            else skips.Add(new ProposedSkip(station, evidence));
        }

        string entry;
        string rationale;

        if (state.HasBranchDiff)
        {
            // Existing branch/PR imported: enter at Review (+ Verify).
            entry = "code-review";
            rationale = $"existing branch diff {Short(state.DiffHash)} imported; " +
                        "work enters at Review, not Intake";
            TrySkip("triage", true, "work item already exists and was imported", null);
            TrySkip("readiness", true, "repo already produced a branch diff", null);
            TrySkip("spec", state.HasApprovedSpec,
                $"approved spec {Short(state.SpecHash)} on record",
                state.NonTrivialScope || highRisk
                    ? "plan approval never skipped for non-trivial scope / high risk (§2.3)"
                    : null);
            TrySkip("implement", true,
                $"diff {Short(state.DiffHash)} already exists; authorship taken as given", null);
            TrySkip("verify", state.CiGreen && state.CiCommitHash is not null &&
                              state.CiCommitHash == state.DiffHash,
                $"CI green on exact commit {Short(state.CiCommitHash)}", null);
            if (blocked.Any(b => b.Station == "spec"))
            {
                entry = "spec";
                rationale += "; plan approval required before Review";
            }
            TrySkip("security", state.HasSecurityScan &&
                                state.SecurityScanHash == state.DiffHash,
                $"security scan on exact diff {Short(state.SecurityScanHash)}",
                highRisk ? "Security never skipped for high/critical (§2.3)" : null);
        }
        else if (state.HasApprovedSpec)
        {
            // Spec already approved: enter at Implement, approval hash
            // checked, not re-litigated.
            entry = "implement";
            rationale = $"approved spec {Short(state.SpecHash)}; enter at Implement";
            TrySkip("triage", true, "ticket already triaged into an approved spec", null);
            TrySkip("readiness", true, "readiness implied by approved spec", null);
            TrySkip("spec", true, $"approved spec {Short(state.SpecHash)} with acceptance checks",
                highRisk ? "plan approval never skipped for high/critical (§2.3)" : null);
            if (blocked.Any(b => b.Station == "spec")) entry = "spec";
        }
        else
        {
            entry = "triage";
            rationale = "fresh work item, no code and no approved spec; full plan from Triage";
        }

        var mayAutoApply = ticket.RiskTier == RiskTier.Low && blocked.Count == 0;
        return new AssessmentResult(entry, skips, blocked, rationale, mayAutoApply);
    }

    /// Apply a confirmed assessment to the ticket: entry point recorded,
    /// skips become SkippedVerified with evidence, decision logged (§2.4).
    /// Caller (CLI/UI) is responsible for human confirmation unless
    /// MayAutoApply. Blocked skips are never applied.
    public static void Apply(TicketWorkOrder ticket, AssessmentResult result, string actor)
    {
        ticket.EntryPoint = result.EntryStation;
        foreach (var skip in result.Skips)
        {
            var entry = ticket.Station(skip.Station);
            if (entry is null || entry.State != StationState.Pending) continue;
            entry.State = StationState.SkippedVerified;
            entry.Evidence.Add(skip.Evidence);
            entry.SkipJustification = $"assessment rule: {result.Rationale}";
            entry.UpdatedAt = DateTimeOffset.UtcNow;
        }
        ticket.RecordDecision(actor,
            $"entry at {result.EntryStation}, {result.Skips.Count} skipped-verified",
            result.Rationale,
            result.Skips.Select(s => $"{s.Station}: {s.Evidence}"));
    }

    private static string Short(string? hash) =>
        string.IsNullOrEmpty(hash) ? "(no hash)" : hash[..Math.Min(12, hash.Length)];
}
