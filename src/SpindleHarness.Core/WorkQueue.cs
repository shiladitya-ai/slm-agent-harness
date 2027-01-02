using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4d — Work queue over tickets (locked design story navigation:
// Home / Work / Factory / Brain / Connect; Work tabs Needs me / Running /
// Done). The queue is a derived view over durable TicketWorkOrders — no
// second store, no fake data. Bucket derivation is deterministic:
//   done     — every station Completed or SkippedVerified (no next station)
//   needs-me — a station Failed, or work waits on a human judgement
//              (plan approval, approve, entry assessment, resume)
//   running  — a station is Running and nothing has Failed
// The story ribbon maps plan stations onto the retellable story:
// Intake -> Plan -> Build -> Verify -> Approve -> Ship -> Learn.

public static class WorkQueue
{
    public const string NeedsMe = "needs-me";
    public const string Running = "running";
    public const string Done = "done";

    public static readonly (string Stage, string[] Stations)[] Ribbon =
    [
        ("Intake", ["triage", "readiness"]),
        ("Plan", ["spec"]),
        ("Build", ["implement", "build-break-repair", "test-generation"]),
        ("Verify", ["code-review", "security", "verify"]),
        ("Approve", ["approve"]),
        ("Ship", ["ship"]),
        ("Learn", ["learn"]),
    ];

    public static string BucketOf(TicketWorkOrder ticket)
    {
        if (ticket.NextStation() is null) return Done;
        if (ticket.StationPlan.Any(s => s.State == StationState.Failed)) return NeedsMe;
        if (ticket.StationPlan.Any(s => s.State == StationState.Running)) return Running;
        return NeedsMe;
    }

    /// Ribbon stage state: done when every mapped station is Completed or
    /// SkippedVerified, active when it contains the next/running station,
    /// pending otherwise. Unknown plan stations map to no stage.
    public static string RibbonState(TicketWorkOrder ticket, string stage)
    {
        var stations = Ribbon.First(r => r.Stage == stage).Stations;
        var entries = ticket.StationPlan.Where(s => stations.Contains(s.Station)).ToList();
        if (entries.Count > 0 && entries.All(s =>
                s.State is StationState.Completed or StationState.SkippedVerified))
            return "done";
        var next = ticket.NextStation()?.Station;
        if (next is not null && stations.Contains(next)) return "active";
        if (entries.Any(s => s.State == StationState.Running)) return "active";
        return "pending";
    }

    public static object Summary(TicketWorkOrder t) => new
    {
        id = t.Id,
        goal = t.Goal,
        riskTier = t.RiskTier.ToString(),
        entryPoint = t.EntryPoint,
        nextStation = t.NextStation()?.Station,
        bucket = BucketOf(t),
        budget = t.Budget,
        createdAt = t.CreatedAt,
        updatedAt = t.UpdatedAt,
        stationsDone = t.StationPlan.Count(s =>
            s.State is StationState.Completed or StationState.SkippedVerified),
        stationsTotal = t.StationPlan.Count,
        sourceProvider = t.SourceProvider,
        sourceId = t.SourceId,
        sourceUrl = t.SourceUrl,
    };

    public static object List(string workspace)
    {
        var tickets = new TicketStore(workspace).List();
        var summaries = tickets.Select(Summary).ToList();
        return new
        {
            tickets = summaries,
            counts = new
            {
                needsMe = tickets.Count(t => BucketOf(t) == NeedsMe),
                running = tickets.Count(t => BucketOf(t) == Running),
                done = tickets.Count(t => BucketOf(t) == Done),
            },
        };
    }

    /// Full ticket plus handoff packets referenced by the plan. Packet refs
    /// are workspace-relative; a ref escaping the workspace jail is reported
    /// as a ref only, never read.
    public static object? Detail(string workspace, string ticketId)
    {
        var ticket = new TicketStore(workspace).Load(ticketId);
        if (ticket is null) return null;
        var root = Path.GetFullPath(workspace);
        var packets = new List<object>();
        foreach (var entry in ticket.StationPlan.Where(s => s.HandoffPacketRef is not null))
        {
            var full = Path.GetFullPath(Path.Combine(root, entry.HandoffPacketRef!));
            var jailed = full.StartsWith(root + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
            object? packet = null;
            if (jailed && File.Exists(full))
            {
                try { packet = JsonDocument.Parse(File.ReadAllText(full)).RootElement.Clone(); }
                catch (JsonException) { packet = null; }
            }
            packets.Add(new { station = entry.Station, @ref = entry.HandoffPacketRef, packet });
        }
        return new
        {
            ticket,
            bucket = BucketOf(ticket),
            nextStation = ticket.NextStation()?.Station,
            ribbon = Ribbon.Select(r => new
            {
                stage = r.Stage,
                state = RibbonState(ticket, r.Stage),
                stations = r.Stations,
            }).ToList(),
            handoffPackets = packets,
        };
    }

    public sealed record AssessRequest(
        bool BranchDiff, bool CiGreen, bool ApprovedSpec, bool Trivial, bool Apply,
        string? DiffHash = null, string? SpecHash = null, string? CiHash = null);

    /// Deterministic EntryAssessment over UI-supplied evidence flags,
    /// mirroring the CLI assess flags. Apply is the human confirmation:
    /// skips become SkippedVerified with evidence, decision recorded.
    public static object? Assess(string workspace, string ticketId, AssessRequest req)
    {
        var store = new TicketStore(workspace);
        var ticket = store.Load(ticketId);
        if (ticket is null) return null;
        var diffHash = req.DiffHash ?? "local-diff";
        var state = new ArtifactState
        {
            HasBranchDiff = req.BranchDiff,
            DiffHash = diffHash,
            HasApprovedSpec = req.ApprovedSpec,
            SpecHash = req.SpecHash ?? "local-spec",
            CiGreen = req.CiGreen,
            CiCommitHash = req.CiHash ?? diffHash,
            NonTrivialScope = !req.Trivial,
        };
        var result = EntryAssessment.Assess(ticket, state);
        if (req.Apply)
        {
            EntryAssessment.Apply(ticket, result, actor: "human");
            store.Save(ticket);
        }
        return new
        {
            entryStation = result.EntryStation,
            skips = result.Skips,
            blockedSkips = result.BlockedSkips,
            rationale = result.Rationale,
            mayAutoApply = result.MayAutoApply,
            applied = req.Apply,
            bucket = BucketOf(ticket),
            nextStation = ticket.NextStation()?.Station,
        };
    }

    /// Phase 4g triage from the UI: same engine as CLI ticket triage.
    /// Model from harness config; unavailable model = labelled fallback.
    public static async Task<object?> Triage(string workspace, string ticketId,
        bool dryRun, bool force, CancellationToken ct)
    {
        if (new TicketStore(workspace).Load(ticketId) is null) return null;
        var config = HarnessConfig.Load(workspace);
        var r = await TriageStation.RunAsync(workspace, ticketId,
            config.BuildGateway(), config.LocalModel, dryRun, force, ct);
        return new
        {
            r.TicketId, r.Category, r.RiskSuggested, r.RiskFinal, r.Route,
            r.Confidence, r.Rationale, r.Questions, r.DuplicateOf,
            r.DuplicateSimilarity, r.Underspecified, r.UsedFallback, r.Model,
            r.Evidence, r.Applied, r.NextStation, r.HandoffPacketRef,
        };
    }

    /// Phase 4h spec station from the UI: same engine as CLI ticket spec.
    public static async Task<object?> Spec(string workspace, string ticketId,
        bool dryRun, bool force, CancellationToken ct)
    {
        if (new TicketStore(workspace).Load(ticketId) is null) return null;
        var config = HarnessConfig.Load(workspace);
        var r = await SpecStation.RunAsync(workspace, ticketId,
            config.BuildGateway(), config.LocalModel, dryRun, force, ct);
        return SpecShape(r);
    }

    public static object? SpecView(string workspace, string ticketId)
    {
        if (new TicketStore(workspace).Load(ticketId) is null) return null;
        var path = Path.Combine(workspace, SpecStation.SpecRefFor(ticketId));
        if (!File.Exists(path))
            return new { ticketId, exists = false, specRef = SpecStation.SpecRefFor(ticketId) };
        var markdown = File.ReadAllText(path);
        return new
        {
            ticketId, exists = true, specRef = SpecStation.SpecRefFor(ticketId),
            specHash = SpecStation.HashOf(markdown), markdown,
        };
    }

    public static object? SpecApprove(string workspace, string ticketId,
        string confirm)
    {
        if (new TicketStore(workspace).Load(ticketId) is null) return null;
        return SpecShape(SpecStation.Approve(workspace, ticketId, confirm));
    }

    public static object? SpecSendBack(string workspace, string ticketId,
        string reason)
    {
        if (new TicketStore(workspace).Load(ticketId) is null) return null;
        return SpecShape(SpecStation.SendBack(workspace, ticketId, reason));
    }

    private static object SpecShape(SpecResult r) => new
    {
        r.TicketId, r.Status, r.SpecRef, r.SpecHash, r.ChosenOption,
        r.Options, r.ChecksCovered, r.ChecksTotal, r.ExecutableRatio,
        r.OpenQuestions, r.UsedFallback, r.Model, r.Evidence,
        r.ValidationErrors, r.Applied, r.NextStation, r.HandoffPacketRef,
    };

    /// Phase 4i implement station from the UI: same engine as CLI
    /// ticket implement. Sandbox-only writes; diff summary returned.
    public static async Task<object?> Implement(string workspace, string ticketId,
        bool dryRun, CancellationToken ct)
    {
        if (new TicketStore(workspace).Load(ticketId) is null) return null;
        var config = HarnessConfig.Load(workspace);
        var r = await ImplementStation.RunAsync(workspace, ticketId,
            config.BuildGateway(), config.LocalModel, dryRun,
            maxIters: 3, ct);
        return new
        {
            r.TicketId, r.Status, r.SpecHash, r.SandboxRef, r.SandboxMode,
            r.Branch, r.PatchRef, r.ChangedFilesHash, r.ChangedFiles,
            r.Insertions, r.Deletions, r.BuildPassed, r.TestsPassed,
            r.Iterations, r.ModelCalls, r.UsedFallback, r.Model,
            r.Evidence, r.ValidationErrors, r.Applied, r.NextStation,
            r.HandoffPacketRef,
        };
    }

    /// Phase 4j test-generation from the UI: same engine as CLI
    /// ticket testgen. Sandbox-only writes; results returned.
    public static async Task<object?> TestGen(string workspace, string ticketId,
        bool dryRun, bool force, CancellationToken ct)
    {
        if (new TicketStore(workspace).Load(ticketId) is null) return null;
        var config = HarnessConfig.Load(workspace);
        var r = await TestGenStation.RunAsync(workspace, ticketId,
            config.BuildGateway(), config.LocalModel, dryRun,
            maxIters: 3, ct, force: force);
        return new
        {
            r.TicketId, r.Status, r.SandboxRef, r.SandboxMode,
            r.ImplementPatchRef, r.TestPatchRef, r.ChangedFilesHash,
            r.ChangedFiles, r.ComponentFiles, r.PassedChecks, r.ManualChecks,
            r.Assertions, r.TestMethods, r.Mutation, r.Insertions, r.Deletions,
            r.Iterations, r.ModelCalls, r.UsedFallback, r.Model,
            r.Evidence, r.ValidationErrors, r.Applied, r.NextStation,
            r.HandoffPacketRef,
        };
    }

    public static object? ResumeReport(string workspace, string ticketId)
    {
        var store = new TicketStore(workspace);
        if (store.Load(ticketId) is null) return null;
        var r = store.Resume(ticketId);
        return new
        {
            ticketId = r.TicketId,
            nextStation = r.NextStation,
            interruptedMidStation = r.InterruptedMidStation,
            completed = r.Completed,
            skippedVerified = r.SkippedVerified,
            budget = r.Budget,
        };
    }
}
