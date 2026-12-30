namespace SpindleHarness.Core;

// Phase 4c — Repository provider contracts (locked design §3.1 provider
// matrix, §11 locked decisions).
//
// Mix-and-match rule: process, stations, and UI never change when the
// repository provider changes. Local Git is the zero-cloud default,
// GitHub is the first hosted adapter, Azure Repos follows. One provider
// per category per project.
//
// Autonomy ceiling, enforced by the shape of this interface:
//   * Draft-PR-only. CreateDraftPullRequest has no "ready" variant and
//     no parameter that can turn the draft flag off.
//   * No merge, no approve, no vote. Those operations are absent from
//     the interface, so no station can call them even by mistake. The
//     harness never approves or merges its own pull request; a human
//     does, bound to the exact head SHA they reviewed (§2.3).
//   * Poll-only ingress (§11). Checks/status are pulled; no webhook is
//     required for correctness.
//
// Degradation rules when a capability is missing (ProviderCapabilities):
//   * No draft PRs  -> open a normal PR labelled "spindle:draft", never
//     auto-merge, and say so in the evidence comment. (GitHub supports
//     drafts, so this path is for later adapters, e.g. some Jenkins /
//     Azure configurations.)
//   * No check runs -> poll commit statuses; if neither exists, the
//     verify station runs the local deterministic verifier and posts
//     the result as an evidence comment instead of inventing a check.
//   * No evidence comments -> evidence stays in the ticket/handoff
//     packet only; the PR body carries the summary at creation time.
//   * Unsupported operations throw RepositoryProviderException with
//     Kind=Unsupported and a message naming the missing capability —
//     never a silent no-op.

public sealed record ProviderCapabilities(
    string Provider,
    bool DraftPullRequests,
    bool CheckRuns,
    bool CommitStatuses,
    bool EvidenceComments,
    bool BranchCreation,
    string Notes);

public sealed record RepoInfo(
    string Owner,
    string Name,
    string DefaultBranch,
    bool IsPrivate,
    string? Description,
    string? HtmlUrl);

public sealed record PullRequestInfo(
    int Number,
    string Title,
    string State,
    bool Draft,
    string HeadRef,
    string HeadSha,
    string BaseRef,
    string? HtmlUrl);

public sealed record CheckRunInfo(
    string Name,
    string Status,        // queued | in_progress | completed | pending | success | failure ...
    string? Conclusion,   // success | failure | neutral | cancelled | timed_out | null while running
    string? HtmlUrl);

public sealed record BranchInfo(string Name, string Sha);

public enum RepositoryErrorKind
{
    Unauthorized,        // 401 — token missing/invalid
    Forbidden,           // 403 — permission or abuse limit
    RateLimited,         // 403/429 with rate-limit headers exhausted
    NotFound,            // 404 — repo/branch/PR absent or not visible to token
    Validation,          // 422 — e.g. PR already exists for head->base
    Transient,           // 5xx / network — safe to retry with backoff
    Unsupported,         // capability absent on this provider
    ConfirmationMismatch // hash-bound confirm did not match the head SHA
}

public sealed class RepositoryProviderException(RepositoryErrorKind kind, string message)
    : Exception(message)
{
    public RepositoryErrorKind Kind { get; } = kind;
}

public interface IRepositoryProvider
{
    ProviderCapabilities Capabilities { get; }

    // Read-only reachability + identity probe. Safe to run any time.
    Task<(ProviderCapabilities Capabilities, RepoInfo Repo)> ProbeAsync(
        string owner, string repo, CancellationToken ct);

    Task<RepoInfo> GetRepoAsync(string owner, string repo, CancellationToken ct);

    // Creates refs/heads/<branch> at exactly baseSha. Never force-updates
    // an existing branch: a name collision is a Validation error.
    Task<BranchInfo> CreateBranchAsync(
        string owner, string repo, string branch, string baseSha, CancellationToken ct);

    // Current remote head of a branch. Hash-bound confirm verifies
    // against this, never against a caller-supplied SHA alone.
    Task<BranchInfo> GetBranchAsync(
        string owner, string repo, string branch, CancellationToken ct);

    // Always a draft. There is deliberately no parameter to change that.
    Task<PullRequestInfo> CreateDraftPullRequestAsync(
        string owner, string repo, string head, string baseRef,
        string title, string body, CancellationToken ct);

    Task<PullRequestInfo> GetPullRequestAsync(
        string owner, string repo, int number, CancellationToken ct);

    // Check runs + commit statuses for one exact commit SHA (poll-only).
    Task<IReadOnlyList<CheckRunInfo>> ListChecksAsync(
        string owner, string repo, string sha, CancellationToken ct);

    // Evidence pack as a PR comment. Findings/evidence only — this is
    // not a review vote and carries no approval semantics.
    Task PostEvidenceCommentAsync(
        string owner, string repo, int prNumber, string body, CancellationToken ct);
}

// Hash-bound confirmation for write operations (§2.3: approval is a
// capability over an exact hash, not a boolean). The CLI prints the
// exact payload as a dry run; the human re-runs with
// --confirm <head-sha-prefix> to authorize that exact head commit.
// A mismatch refuses before anything is sent.
public static class DraftPrGuard
{
    public const int MinConfirmLength = 7;

    public static string BuildPayloadJson(
        string owner, string repo, string head, string baseRef, string title, string body) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            endpoint = $"POST /repos/{owner}/{repo}/pulls",
            title,
            head,
            @base = baseRef,
            body,
            draft = true, // locked decision: draft-PR-only autonomy
        }, TicketStore.JsonOptions);

    // Throws ConfirmationMismatch unless confirm is a >=7-char prefix of
    // headSha (case-insensitive). Returns the normalized prefix.
    public static string ValidateConfirm(string headSha, string? confirm)
    {
        if (string.IsNullOrWhiteSpace(confirm))
            throw new RepositoryProviderException(RepositoryErrorKind.ConfirmationMismatch,
                "No --confirm given. Dry run only: nothing was sent. " +
                "Re-run with --confirm <head-sha-prefix> to create the draft PR.");
        var c = confirm.Trim().ToLowerInvariant();
        if (c.Length < MinConfirmLength)
            throw new RepositoryProviderException(RepositoryErrorKind.ConfirmationMismatch,
                $"--confirm prefix too short ({c.Length} chars, need >= {MinConfirmLength}). Nothing was sent.");
        if (!headSha.ToLowerInvariant().StartsWith(c, StringComparison.Ordinal))
            throw new RepositoryProviderException(RepositoryErrorKind.ConfirmationMismatch,
                $"--confirm '{c}' does not match head SHA {headSha}. " +
                "The head moved since the dry run, or the wrong SHA was confirmed. Nothing was sent.");
        return c;
    }
}
