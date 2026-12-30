using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4c — Azure DevOps (VSO) repository adapter, same
// IRepositoryProvider contract as GitHub (locked design §3.1:
// repository, CI/CD, and work items each choose their platform;
// process/stations/UI never change).
//
// Addressing: dev.azure.com/{org}/{project}/_apis/git/repositories/{repo}
// The interface's (owner, repo) maps to (org, repo); project is fixed
// per provider instance from project config, one provider per category
// per project.
//
// Auth: PAT from an environment variable (default AZURE_DEVOPS_PAT,
// name configurable), sent as HTTP Basic base64(":" + PAT) per Azure
// DevOps convention. The value is never logged/stored and never in
// error messages. Preferred long-term: Microsoft Entra ID bearer token
// (service principal / managed identity) — pass authMode: Bearer with
// the token in the same env var; global PATs retire 2027-01-27, so
// PAT is the bootstrap path, Entra is the destination.
// PAT scopes (this project only): Code Read & Write (branch + PR),
// Pull Request Threads Read & Write (evidence comments). No Build
// administration, no release, no project administration.
//
// Rules carried over unchanged from the GitHub adapter:
//   * Draft-PR-only: isDraft=true hardcoded, no ready variant.
//   * No merge, no vote/approve surface. Branch policies are
//     respected, never bypassed (bypassPolicy is never sent; the
//     harness identity must not hold bypass permission either).
//   * Poll-only ingress. Azure DevOps service hooks are unsigned
//     (Basic-auth HTTPS only, no replay protection), so a hook payload
//     is a hint at most: re-fetch via REST, dedupe, or just poll —
//     polling is the correctness path (§11).
//   * workItemRefs link the PR to Azure Boards work items so state
//     sync follows allowed transitions; the harness never forces a
//     work-item state.

public enum AzureAuthMode { PatBasic, EntraBearer }

public sealed class AzureDevOpsRepositoryProvider : IRepositoryProvider
{
    public const string DefaultTokenEnvVar = "AZURE_DEVOPS_PAT";
    private const string ApiVersion = "7.1";
    private static readonly string ZeroSha = new('0', 40);

    private readonly HttpClient _http;
    private readonly string _org;
    private readonly string _project;
    private readonly string? _token;
    private readonly AzureAuthMode _authMode;

    public ProviderCapabilities Capabilities { get; } = new(
        Provider: "azuredevops",
        DraftPullRequests: true,
        CheckRuns: false,        // Azure has PR/commit statuses, not GitHub check-runs
        CommitStatuses: true,
        EvidenceComments: true,  // PR threads
        BranchCreation: true,
        Notes: "Draft PRs native (isDraft); statuses polled (service hooks unsigned, " +
               "poll-only ingress); branch policies respected, never bypassed; " +
               "no merge/vote surface exists in the harness.");

    public AzureDevOpsRepositoryProvider(
        string org, string project,
        string tokenEnvVar = DefaultTokenEnvVar,
        AzureAuthMode authMode = AzureAuthMode.PatBasic)
        : this(org, project, new HttpClient(),
               Environment.GetEnvironmentVariable(tokenEnvVar), authMode)
    {
    }

    // Test ctor: inject a fake HttpMessageHandler. No real network.
    public AzureDevOpsRepositoryProvider(
        string org, string project, HttpMessageHandler handler, string? token,
        AzureAuthMode authMode = AzureAuthMode.PatBasic)
        : this(org, project, new HttpClient(handler), token, authMode)
    {
    }

    private AzureDevOpsRepositoryProvider(
        string org, string project, HttpClient http, string? token, AzureAuthMode authMode)
    {
        _org = org;
        _project = project;
        _http = http;
        _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        _authMode = authMode;
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    public bool HasToken => _token is not null;

    private string RepoPath(string repo) =>
        $"/{Esc(_org)}/{Esc(_project)}/_apis/git/repositories/{Esc(repo)}";

    public async Task<(ProviderCapabilities, RepoInfo)> ProbeAsync(
        string owner, string repo, CancellationToken ct) =>
        (Capabilities, await GetRepoAsync(owner, repo, ct));

    public async Task<RepoInfo> GetRepoAsync(string owner, string repo, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get, RepoPath(repo), body: null, ct);
        var r = doc.RootElement;
        var defaultBranch = GetNullableString(r, "defaultBranch") ?? "refs/heads/main";
        return new RepoInfo(
            Owner: _org,
            Name: r.GetProperty("name").GetString() ?? repo,
            DefaultBranch: StripRef(defaultBranch),
            IsPrivate: true, // Azure DevOps repos are private to the org by default
            Description: $"Azure DevOps {_org}/{_project}",
            HtmlUrl: GetNullableString(r, "webUrl") ??
                     $"https://dev.azure.com/{_org}/{_project}/_git/{repo}");
    }

    public async Task<BranchInfo> CreateBranchAsync(
        string owner, string repo, string branch, string baseSha, CancellationToken ct)
    {
        RequireToken("create a branch");
        // oldObjectId = zero SHA means "must not already exist": a name
        // collision fails instead of force-updating someone's branch.
        using var doc = await SendJsonAsync(HttpMethod.Post, RepoPath(repo) + "/refs",
            new[] { new { name = $"refs/heads/{branch}", oldObjectId = ZeroSha, newObjectId = baseSha } }, ct);
        var first = doc.RootElement.GetProperty("value")[0];
        if (first.TryGetProperty("success", out var ok) && !ok.GetBoolean())
            throw new RepositoryProviderException(RepositoryErrorKind.Validation,
                $"Azure DevOps refused branch '{branch}': " +
                (GetNullableString(first, "customMessage") ?? "ref update rejected") +
                ". The branch may already exist; the harness never force-updates.");
        return new BranchInfo(branch, baseSha);
    }

    public async Task<BranchInfo> GetBranchAsync(
        string owner, string repo, string branch, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get,
            RepoPath(repo) + $"/refs?filter=heads/{branch}", body: null, ct);
        foreach (var r in doc.RootElement.GetProperty("value").EnumerateArray())
            if (GetNullableString(r, "name") == $"refs/heads/{branch}")
                return new BranchInfo(branch, GetNullableString(r, "objectId") ?? "");
        throw new RepositoryProviderException(RepositoryErrorKind.NotFound,
            $"Azure DevOps branch '{branch}' not found in {repo}. Nothing was sent.");
    }

    public Task<PullRequestInfo> CreateDraftPullRequestAsync(
        string owner, string repo, string head, string baseRef,
        string title, string body, CancellationToken ct) =>
        CreateDraftPullRequestAsync(owner, repo, head, baseRef, title, body,
            workItemIds: [], ct);

    // Azure Boards linking: workItemRefs attach the PR to its work
    // items so Boards state sync follows the project's allowed
    // transitions. Linking is not state forcing.
    public async Task<PullRequestInfo> CreateDraftPullRequestAsync(
        string owner, string repo, string head, string baseRef,
        string title, string body, IReadOnlyList<int> workItemIds, CancellationToken ct)
    {
        RequireToken("create a draft PR");
        using var doc = await SendJsonAsync(HttpMethod.Post, RepoPath(repo) + "/pullrequests",
            new
            {
                sourceRefName = $"refs/heads/{head}",
                targetRefName = $"refs/heads/{baseRef}",
                title,
                description = body,
                isDraft = true, // locked decision: draft-PR-only autonomy
                workItemRefs = workItemIds.Select(id => new { id = id.ToString() }).ToArray(),
                // bypassPolicy / autoComplete deliberately absent:
                // branch policies decide, a human completes the PR.
            }, ct);
        return ParsePullRequest(doc.RootElement);
    }

    public async Task<PullRequestInfo> GetPullRequestAsync(
        string owner, string repo, int number, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get,
            RepoPath(repo) + $"/pullrequests/{number}", body: null, ct);
        return ParsePullRequest(doc.RootElement);
    }

    // Commit statuses for one exact SHA (build validation + external
    // status posters). Poll-only; see header note on unsigned hooks.
    public async Task<IReadOnlyList<CheckRunInfo>> ListChecksAsync(
        string owner, string repo, string sha, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get,
            RepoPath(repo) + $"/commits/{Esc(sha)}/statuses", body: null, ct);
        var results = new List<CheckRunInfo>();
        if (doc.RootElement.TryGetProperty("value", out var values))
            foreach (var s in values.EnumerateArray())
            {
                var state = GetNullableString(s, "state") ?? "unknown";
                var context = s.TryGetProperty("context", out var c)
                    ? GetNullableString(c, "name") ?? "(status)" : "(status)";
                results.Add(new CheckRunInfo(
                    Name: context,
                    Status: state,
                    Conclusion: state is "succeeded" ? "success"
                        : state is "failed" or "error" ? "failure" : null,
                    HtmlUrl: GetNullableString(s, "targetUrl")));
            }
        return results;
    }

    public async Task<IReadOnlyList<CheckRunInfo>> PollChecksAsync(
        string owner, string repo, string sha,
        int maxAttempts = 10, TimeSpan? delay = null, CancellationToken ct = default)
    {
        var wait = delay ?? TimeSpan.FromSeconds(15);
        IReadOnlyList<CheckRunInfo> checks = [];
        for (var attempt = 1; attempt <= Math.Max(1, maxAttempts); attempt++)
        {
            checks = await ListChecksAsync(owner, repo, sha, ct);
            var running = checks.Any(c => c.Status is "pending" or "notSet" or "notApplicable");
            if (!running || attempt == maxAttempts) return checks;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        }
        return checks;
    }

    // Evidence pack as a PR thread comment. Not a vote: reviewers[]
    // and vote fields are never touched by this adapter.
    public async Task PostEvidenceCommentAsync(
        string owner, string repo, int prNumber, string body, CancellationToken ct)
    {
        RequireToken("post an evidence comment");
        using var _ = await SendJsonAsync(HttpMethod.Post,
            RepoPath(repo) + $"/pullrequests/{prNumber}/threads",
            new
            {
                comments = new[] { new { parentCommentId = 0, content = body, commentType = 1 } },
                status = 1, // active thread; resolution is a human decision
            }, ct);
    }

    private void RequireToken(string action)
    {
        if (_token is null)
            throw new RepositoryProviderException(RepositoryErrorKind.Unauthorized,
                $"Cannot {action}: no token in environment variable " +
                $"{DefaultTokenEnvVar} (or the configured name). Set it in this " +
                "shell only; never put the value in config, chat, or a ticket.");
    }

    private static PullRequestInfo ParsePullRequest(JsonElement r) => new(
        Number: r.GetProperty("pullRequestId").GetInt32(),
        Title: r.GetProperty("title").GetString() ?? "",
        State: r.GetProperty("status").GetString() ?? "unknown",
        Draft: r.TryGetProperty("isDraft", out var d) && d.GetBoolean(),
        HeadRef: StripRef(GetNullableString(r, "sourceRefName") ?? ""),
        HeadSha: r.TryGetProperty("lastMergeSourceCommit", out var c)
            ? GetNullableString(c, "commitId") ?? "" : "",
        BaseRef: StripRef(GetNullableString(r, "targetRefName") ?? ""),
        HtmlUrl: r.TryGetProperty("_links", out var links) &&
                 links.TryGetProperty("web", out var web)
            ? GetNullableString(web, "href") : null);

    private static string StripRef(string refName) =>
        refName.StartsWith("refs/heads/", StringComparison.Ordinal)
            ? refName["refs/heads/".Length..] : refName;

    private static string? GetNullableString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static string Esc(string segment) => Uri.EscapeDataString(segment);

    private async Task<JsonDocument> SendJsonAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var url = $"https://dev.azure.com{path}?api-version={ApiVersion}";
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("SpindleHarness/0.4 (+https://github.com/shiladitya-ai/slm-agent-harness)");
        if (_token is not null)
            request.Headers.Authorization = _authMode == AzureAuthMode.EntraBearer
                ? new AuthenticationHeaderValue("Bearer", _token)
                : new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + _token)));
        if (body is not null)
            request.Content = new StringContent(
                JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new RepositoryProviderException(RepositoryErrorKind.Transient,
                $"Azure DevOps API unreachable for {method} {path}: {ex.Message}. " +
                "Safe to retry; nothing was confirmed written.");
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode)
                return JsonDocument.Parse(text.Length == 0 ? "{}" : text);
            throw MapError(response, method, path, text);
        }
    }

    private static RepositoryProviderException MapError(
        HttpResponseMessage response, HttpMethod method, string path, string body)
    {
        var detail = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m))
                detail = m.GetString() ?? "";
        }
        catch (JsonException) { /* HTML sign-in page on bad PAT is common; status is enough */ }

        var (kind, hint) = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.NonAuthoritativeInformation =>
                (RepositoryErrorKind.Unauthorized,
                "PAT missing/expired or wrong org. Azure DevOps PATs are org-scoped; re-issue for this org and reset the env var."),
            HttpStatusCode.Forbidden => (RepositoryErrorKind.Forbidden,
                "PAT lacks Code/PR scope for this project, or branch policy refused. The harness never bypasses policy; check scopes and policy."),
            HttpStatusCode.NotFound => (RepositoryErrorKind.NotFound,
                "Org/project/repo/PR not found, or the PAT identity cannot see it."),
            HttpStatusCode.Conflict => (RepositoryErrorKind.Validation,
                "Conflict — commonly an active PR already exists for this source->target, or the branch already exists."),
            HttpStatusCode.BadRequest => (RepositoryErrorKind.Validation,
                "Azure DevOps rejected the payload (ref names, work item id, or title/description constraints)."),
            HttpStatusCode.TooManyRequests => (RepositoryErrorKind.RateLimited,
                "Throttled by Azure DevOps. Back off before retrying."),
            _ when (int)response.StatusCode >= 500 => (RepositoryErrorKind.Transient,
                "Azure DevOps server error. Safe to retry with backoff."),
            _ => (RepositoryErrorKind.Validation, "Unexpected Azure DevOps response."),
        };
        return new RepositoryProviderException(kind,
            $"Azure DevOps {(int)response.StatusCode} on {method} {path}" +
            (detail.Length > 0 ? $": {detail}" : "") + $". {hint}");
    }
}
