using System.Text.Json.Serialization;

namespace SpindleHarness.Core;

// Phase 4a — Ticket work-orders (locked design §2.3/§2.4/§2.5, §10 step 1).
// The ticket is the durable source of truth for a unit of factory work:
// goal, constraints, policy scope, acceptance checks, station plan and
// checkpoint state are persisted BEFORE execution, so a restarted session
// resumes from the ticket alone — never from chat context or process memory.

public enum RiskTier { Low, Medium, High, Critical }

public enum StationState { Pending, Running, Completed, SkippedVerified, Failed }

public enum AcceptanceStatus { Pending, Pass, Fail, Manual }

/// Cumulative budget accounting. Resume never launders a spent budget into
/// a fresh one: tokens/cost/attempts before an interruption count (§2.3).
public sealed class BudgetConsumed
{
    public long Tokens { get; set; }
    public decimal CostUsd { get; set; }
    public double SandboxMinutes { get; set; }
    public double WallSeconds { get; set; }
    public int ModelCalls { get; set; }

    public void Add(BudgetConsumed other)
    {
        Tokens += other.Tokens;
        CostUsd += other.CostUsd;
        SandboxMinutes += other.SandboxMinutes;
        WallSeconds += other.WallSeconds;
        ModelCalls += other.ModelCalls;
    }
}

/// Version pins (§2.5): in-flight work finishes on the versions it started
/// on unless a human migrates it. Pins make that mechanical, not aspirational.
public sealed class VersionPins
{
    public int SchemaVersion { get; set; } = TicketWorkOrder.CurrentSchemaVersion;
    public string ConfigVersion { get; set; } = "config-v1";
    public string Model { get; set; } = "spindle-qwen3-4b";
    public Dictionary<string, string> StationVersions { get; set; } = new();
}

public sealed class AcceptanceCheck
{
    public string Id { get; set; } = "";
    public string Description { get; set; } = "";
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AcceptanceStatus Status { get; set; } = AcceptanceStatus.Pending;
    public string? Evidence { get; set; }
}

public sealed class StationPlanEntry
{
    public string Station { get; set; } = "";
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public StationState State { get; set; } = StationState.Pending;
    /// Evidence refs proving completion or justifying a skip. A skip without
    /// evidence does not happen (§2.3); skipped is never invisible.
    public List<string> Evidence { get; set; } = new();
    public string? SkipJustification { get; set; }
    public string? HandoffPacketRef { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// Every judgement — entry, skip, tier, override, send-back — is recorded
/// with rationale, evidence, actor and timestamp (§2.4). Overrides are
/// labelled data; override rate per station is a health metric.
public sealed class DecisionRecord
{
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string Actor { get; set; } = "";        // human | rule | model+version
    public string Decision { get; set; } = "";
    public string Rationale { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
}

public sealed class TicketWorkOrder
{
    public const int CurrentSchemaVersion = 1;

    /// Default station plan in story order (locked design §3 catalog subset
    /// for the local-provider slice; candidates join by gate value, §10.10).
    public static readonly string[] DefaultStations =
    [
        "triage", "readiness", "spec", "implement", "build-break-repair",
        "test-generation", "code-review", "security", "verify", "approve",
        "ship", "learn",
    ];

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = "";
    public string Goal { get; set; } = "";
    public List<string> Constraints { get; set; } = new();
    /// Policy scope: paths/areas the work may touch (Policy, Phase 1).
    public List<string> PolicyScope { get; set; } = new();
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RiskTier RiskTier { get; set; } = RiskTier.Medium;
    public List<AcceptanceCheck> AcceptanceChecks { get; set; } = new();
    public List<StationPlanEntry> StationPlan { get; set; } = new();
    /// Station where work entered the pipeline (assessment-proposed,
    /// human-confirmed; §2.3). Null until assessed/started.
    public string? EntryPoint { get; set; }
    public BudgetConsumed Budget { get; set; } = new();
    public VersionPins Pins { get; set; } = new();
    public List<DecisionRecord> Decisions { get; set; } = new();
    public int SendBackCount { get; set; }
    /// Who/what created the ticket: human, trigger id, provider event (§7).
    /// External source for imported work (Phase 4f intake): provider,
    /// stable external id (dedupe key), URL, and content hash of the
    /// source as last imported. Null for locally created tickets.
    /// Additive fields: older tickets deserialize with nulls (§2.5).
    public string? SourceProvider { get; set; }
    public string? SourceId { get; set; }
    public string? SourceUrl { get; set; }
    public string? SourceHash { get; set; }
    public string Actor { get; set; } = "human";
    public string TriggerSource { get; set; } = "manual";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// Unknown fields from a newer schema round-trip intact (forward
    /// compatibility, §2.5): an older harness reading a newer ticket must
    /// not destroy evidence on save.
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; set; }

    public static TicketWorkOrder Create(string goal, RiskTier risk = RiskTier.Medium,
        string actor = "human", string triggerSource = "manual")
    {
        var now = DateTimeOffset.UtcNow;
        return new TicketWorkOrder
        {
            Id = $"ticket-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}",
            Goal = goal,
            RiskTier = risk,
            Actor = actor,
            TriggerSource = triggerSource,
            CreatedAt = now,
            UpdatedAt = now,
            StationPlan = DefaultStations
                .Select(s => new StationPlanEntry { Station = s })
                .ToList(),
        };
    }

    public StationPlanEntry? Station(string name) =>
        StationPlan.FirstOrDefault(s => s.Station == name);

    /// Next station to run on resume: a Running station was interrupted and
    /// re-enters idempotently; otherwise the first Failed/Pending station.
    /// Completed and SkippedVerified stations are verified-not-repeated.
    public StationPlanEntry? NextStation() =>
        StationPlan.FirstOrDefault(s => s.State == StationState.Running)
        ?? StationPlan.FirstOrDefault(s => s.State is StationState.Failed or StationState.Pending);

    public void RecordDecision(string actor, string decision, string rationale,
        IEnumerable<string>? evidence = null)
    {
        Decisions.Add(new DecisionRecord
        {
            Actor = actor,
            Decision = decision,
            Rationale = rationale,
            Evidence = evidence?.ToList() ?? new(),
        });
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
