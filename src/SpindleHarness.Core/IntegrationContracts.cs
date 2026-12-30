namespace SpindleHarness.Core;

// Phase 4c — Work-item and pipeline provider contracts (locked design
// §3.1 mix-and-match matrix). Contracts only in this slice: repository
// adapters (GitHub, Azure DevOps, Local) ship complete; work-item and
// pipeline adapters are the next slices behind these interfaces, so
// stations can already be written against the normalized shapes.
// Honest status per integration lives in docs/phase4c-github-adapter.md.
//
// Rules that bind every future implementation:
//   * Respect the provider workflow: work-item state moves only
//     through allowed transitions (Azure Boards JSON Patch, never
//     bypassRules; GitHub Issues labels/close only as configured).
//   * Poll-only ingress (§11). Webhooks/service hooks are hints:
//     GitHub hooks are HMAC-signed, Azure service hooks are unsigned,
//     Jenkins has no core outbound webhook. Correctness never depends
//     on a hook arriving; re-fetch the entity, dedupe, then act.
//   * CI decides, harness posts evidence. A pipeline result is read
//     back for the exact commit SHA; the harness never marks its own
//     work green and never satisfies a required check by fiat.
//   * Secrets by env-var name only, same as repository/model keys.

public sealed record WorkItemInfo(
    string Id,
    string Title,
    string State,
    string? AssignedTo,
    string? HtmlUrl,
    IReadOnlyList<string> Tags);

public interface IWorkItemProvider
{
    ProviderCapabilities Capabilities { get; }

    // Intake query (Azure Boards WIQL / GitHub Issues search / local
    // tickets). Read-only; triage decides what becomes a work-order.
    Task<IReadOnlyList<WorkItemInfo>> QueryAsync(string query, CancellationToken ct);

    Task<WorkItemInfo> GetAsync(string id, CancellationToken ct);

    // State sync through allowed transitions only. Implementations
    // must refuse (not force) a transition the provider rejects.
    Task TransitionAsync(string id, string targetState, string comment, CancellationToken ct);

    Task AddCommentAsync(string id, string body, CancellationToken ct);
}

public sealed record PipelineRunInfo(
    string Id,
    string Name,
    string Status,        // queued | running | completed
    string? Conclusion,   // success | failure | cancelled | null while running
    string CommitSha,
    string? HtmlUrl);

public interface IPipelineProvider
{
    ProviderCapabilities Capabilities { get; }

    // Trigger a run for an exact commit. Returns the queued run;
    // completion is polled, never assumed. (Jenkins note: trigger
    // returns a queue item, not a build — implementations resolve it.)
    Task<PipelineRunInfo> TriggerAsync(
        string pipeline, string commitSha, IReadOnlyDictionary<string, string> parameters,
        CancellationToken ct);

    Task<PipelineRunInfo> GetRunAsync(string runId, CancellationToken ct);

    // Latest runs for one exact SHA — the verify station's CI evidence.
    Task<IReadOnlyList<PipelineRunInfo>> ListRunsForCommitAsync(
        string commitSha, CancellationToken ct);
}
