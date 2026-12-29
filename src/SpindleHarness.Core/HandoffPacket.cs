using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpindleHarness.Core;

// Phase 4a — Handoff packet contract (locked design §3.1, versioning §2.5).
// One contract for all stations: the next station validates the packet
// before starting. Entry check = schema valid + hash matches artifact +
// required verifier results present and passing + review satisfied for the
// risk tier. Any failure returns the packet with reason; it never silently
// proceeds.
//
// Compatibility (§2.5): SchemaVersion on every packet; reader accepts N-1
// (migrates in memory), two versions behind is a human-visible error;
// unknown fields are preserved round-trip via ExtensionData so a packet
// written by a newer station, read by an older harness, loses nothing.

public sealed class VerifierResult
{
    public string Name { get; set; } = "";
    public bool Passed { get; set; }
    public string? EvidenceRef { get; set; }
}

public sealed class ReviewState
{
    /// none | async-notify | blocking | dual (§2.1 review types).
    public string GateType { get; set; } = "none";
    public string? Approver { get; set; }
    /// Approval binds to this exact artifact hash; a new commit/diff
    /// invalidates it automatically (§2.1).
    public string? ApprovedHash { get; set; }
    public DateTimeOffset? SlaDueAt { get; set; }
    public bool SatisfiedFor(string artifactHash) =>
        GateType == "none" || (Approver is not null && ApprovedHash == artifactHash);
}

public sealed class HandoffPacket
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string TicketId { get; set; } = "";
    public string FromStation { get; set; } = "";
    public string ToStation { get; set; } = "";
    /// Diff/plan/report reference; approval binds to ArtifactHash.
    public string ArtifactRef { get; set; } = "";
    public string ArtifactHash { get; set; } = "";
    public List<VerifierResult> VerifierResults { get; set; } = new();
    /// Acceptance check ids from the spec, each pass/fail/manual.
    public List<AcceptanceCheck> AcceptanceChecks { get; set; } = new();
    public List<string> OpenRisks { get; set; } = new();
    public BudgetConsumed Budget { get; set; } = new();
    public string TraceId { get; set; } = "";
    /// Pinned config/prompt/model versions for this run (§2.5).
    public string ConfigVersion { get; set; } = "config-v1";
    public ReviewState Review { get; set; } = new();
    /// Send-back marks downstream packets superseded — kept for audit,
    /// never deleted (§2.3).
    public bool Superseded { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// Deterministic entry validation for the receiving station.
    /// Returns null when the packet may proceed, else the return reason.
    public string? ValidateEntry(string expectedArtifactHash, IEnumerable<string> requiredVerifiers)
    {
        if (SchemaVersion > CurrentSchemaVersion + 1 || SchemaVersion < CurrentSchemaVersion - 1)
            return $"packet schemaVersion {SchemaVersion} outside supported " +
                   $"{CurrentSchemaVersion - 1}..{CurrentSchemaVersion + 1}; migration required";
        if (Superseded) return "packet superseded by send-back; re-form from target station";
        if (ArtifactHash != expectedArtifactHash)
            return $"artifact hash mismatch: packet {ArtifactHash}, actual {expectedArtifactHash}";
        foreach (var name in requiredVerifiers)
        {
            var result = VerifierResults.FirstOrDefault(v => v.Name == name);
            if (result is null) return $"required verifier '{name}' missing from packet";
            if (!result.Passed) return $"required verifier '{name}' did not pass";
        }
        if (!Review.SatisfiedFor(ArtifactHash))
            return $"review gate '{Review.GateType}' not satisfied for artifact hash";
        return null;
    }
}
