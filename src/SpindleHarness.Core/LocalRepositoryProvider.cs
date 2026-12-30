namespace SpindleHarness.Core;

// Phase 4c — Local Git repository provider (locked design §3.1:
// Local is the zero-cloud default). Reads .git directly from the
// filesystem — no git process, no network, no credentials. It proves
// the mix-and-match contract: the same stations run against Local
// (degraded capabilities, clearly reported) or GitHub (full) without
// code changes.
//
// Degradation, stated plainly instead of faked:
//   * No draft PRs, no evidence comments, no hosted checks. Those
//     operations throw Unsupported naming the capability; the verify
//     station falls back to the local deterministic verifier and the
//     evidence stays in the ticket/handoff packet.
//   * Branch creation is left to the human's own git workflow in this
//     slice (the harness does not mutate the working tree's refs).

public sealed class LocalRepositoryProvider(string rootPath) : IRepositoryProvider
{
    private readonly string _root = Path.GetFullPath(rootPath);

    public ProviderCapabilities Capabilities { get; } = new(
        Provider: "local",
        DraftPullRequests: false,
        CheckRuns: false,
        CommitStatuses: false,
        EvidenceComments: false,
        BranchCreation: false,
        Notes: "Zero-cloud default. Evidence stays in ticket/handoff packet; " +
               "verify uses the local deterministic verifier; no PR surface.");

    // Current HEAD branch + SHA from .git/HEAD (+ packed-refs fallback).
    public (string? Branch, string? Sha) ReadHead()
    {
        var headFile = Path.Combine(_root, ".git", "HEAD");
        if (!File.Exists(headFile)) return (null, null);
        var head = File.ReadAllText(headFile).Trim();
        if (!head.StartsWith("ref: ", StringComparison.Ordinal))
            return (null, head); // detached HEAD: raw SHA
        var refName = head[5..].Trim();
        var branch = refName.StartsWith("refs/heads/", StringComparison.Ordinal)
            ? refName["refs/heads/".Length..] : refName;
        var refFile = Path.Combine(_root, ".git", refName.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(refFile))
            return (branch, File.ReadAllText(refFile).Trim());
        var packed = Path.Combine(_root, ".git", "packed-refs");
        if (File.Exists(packed))
            foreach (var line in File.ReadLines(packed))
            {
                var parts = line.Split(' ', 2);
                if (parts.Length == 2 && parts[1].Trim() == refName)
                    return (branch, parts[0].Trim());
            }
        return (branch, null); // unborn branch: no commits yet
    }

    // origin remote URL from .git/config, parsed to owner/repo when it
    // points at github.com. Returns nulls for other hosts — the local
    // provider does not pretend to know their identity scheme.
    public (string? Owner, string? Repo, string? RemoteUrl) ReadOrigin()
    {
        var config = Path.Combine(_root, ".git", "config");
        if (!File.Exists(config)) return (null, null, null);
        string? url = null;
        var inOrigin = false;
        foreach (var raw in File.ReadLines(config))
        {
            var line = raw.Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
                inOrigin = line.Equals("[remote \"origin\"]", StringComparison.OrdinalIgnoreCase);
            else if (inOrigin && line.StartsWith("url", StringComparison.OrdinalIgnoreCase))
                url = line[(line.IndexOf('=') + 1)..].Trim();
        }
        if (url is null) return (null, null, null);
        var path = url
            .Replace("git@github.com:", "", StringComparison.OrdinalIgnoreCase)
            .Replace("https://github.com/", "", StringComparison.OrdinalIgnoreCase)
            .Replace("ssh://git@github.com/", "", StringComparison.OrdinalIgnoreCase);
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            path = path[..^4];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? (parts[0], parts[1], url) : (null, null, url);
    }

    public Task<(ProviderCapabilities, RepoInfo)> ProbeAsync(
        string owner, string repo, CancellationToken ct) =>
        Task.FromResult((Capabilities, GetRepoCore(owner, repo)));

    public Task<RepoInfo> GetRepoAsync(string owner, string repo, CancellationToken ct) =>
        Task.FromResult(GetRepoCore(owner, repo));

    private RepoInfo GetRepoCore(string owner, string repo)
    {
        var (branch, _) = ReadHead();
        var (originOwner, originRepo, _) = ReadOrigin();
        return new RepoInfo(
            Owner: originOwner ?? owner,
            Name: originRepo ?? repo,
            DefaultBranch: branch ?? "main",
            IsPrivate: true, // local-only until a hosted remote says otherwise
            Description: $"Local checkout at {_root}",
            HtmlUrl: null);
    }

    public Task<BranchInfo> CreateBranchAsync(
        string owner, string repo, string branch, string baseSha, CancellationToken ct) =>
        throw Unsupported("branch creation",
            "Create the branch with your own git workflow; the harness does not mutate local refs in this slice.");

    public Task<BranchInfo> GetBranchAsync(
        string owner, string repo, string branch, CancellationToken ct)
    {
        var refName = $"refs/heads/{branch}";
        var refFile = Path.Combine(_root, ".git", refName.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(refFile))
            return Task.FromResult(new BranchInfo(branch, File.ReadAllText(refFile).Trim()));
        var packed = Path.Combine(_root, ".git", "packed-refs");
        if (File.Exists(packed))
            foreach (var line in File.ReadLines(packed))
            {
                var parts = line.Split(' ', 2);
                if (parts.Length == 2 && parts[1].Trim() == refName)
                    return Task.FromResult(new BranchInfo(branch, parts[0].Trim()));
            }
        throw new RepositoryProviderException(RepositoryErrorKind.NotFound,
            $"Local branch '{branch}' not found under {_root}. Nothing was sent.");
    }

    public Task<PullRequestInfo> CreateDraftPullRequestAsync(
        string owner, string repo, string head, string baseRef,
        string title, string body, CancellationToken ct) =>
        throw Unsupported("draft pull requests",
            "Local provider has no PR surface. Configure the GitHub adapter for draft-PR autonomy; evidence stays in the ticket meanwhile.");

    public Task<PullRequestInfo> GetPullRequestAsync(
        string owner, string repo, int number, CancellationToken ct) =>
        throw Unsupported("pull request lookup", "Local provider has no PR surface.");

    public Task<IReadOnlyList<CheckRunInfo>> ListChecksAsync(
        string owner, string repo, string sha, CancellationToken ct) =>
        // Honest empty: no hosted CI evidence exists locally. Callers
        // must read this as "no CI evidence", never as green.
        Task.FromResult<IReadOnlyList<CheckRunInfo>>([]);

    public Task PostEvidenceCommentAsync(
        string owner, string repo, int prNumber, string body, CancellationToken ct) =>
        throw Unsupported("evidence comments",
            "Evidence stays in the ticket/handoff packet under the local provider.");

    private static RepositoryProviderException Unsupported(string capability, string guidance) =>
        new(RepositoryErrorKind.Unsupported,
            $"Local repository provider does not support {capability}. {guidance}");
}
