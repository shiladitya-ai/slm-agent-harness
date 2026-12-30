using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4c — GitHub repository adapter (locked design §3.1, §11:
// first adapters Local+GitHub, poll-only ingress, draft-PR-only).
//
// Auth: fine-grained PAT read from an environment variable (default
// GITHUB_TOKEN, name configurable). The token value is never logged,
// never stored in config/tickets/traces, and never appears in error
// messages. Config holds the env-var NAME only, same rule as cloud
// model keys. Read operations (probe/checks) also work unauthenticated
// on public repos, at lower rate limits; writes require the token.
//
// Scopes for the fine-grained PAT (this repo only): Contents read/write
// (branch creation), Pull requests read/write (draft PR + evidence
// comment), Checks read, Commit statuses read. No Administration, no
// Workflows — the harness must not be able to edit its own CI.
//
// This class has no merge/approve methods by design (see
// IRepositoryProvider). Branch protection and required checks on the
// repo are respected, never bypassed: if GitHub refuses, the mapped
// error surfaces to the human.

public sealed class GitHubRepositoryProvider : IRepositoryProvider
{
    public const string DefaultTokenEnvVar = "GITHUB_TOKEN";
    private const string ApiBase = "https://api.github.com";

    private readonly HttpClient _http;
    private readonly string? _token;

    public ProviderCapabilities Capabilities { get; } = new(
        Provider: "github",
        DraftPullRequests: true,
        CheckRuns: true,
        CommitStatuses: true,
        EvidenceComments: true,
        BranchCreation: true,
        Notes: "Draft PRs native; checks polled (poll-only ingress); " +
               "no merge/approve surface exists in the harness.");

    // Production ctor: token from the named environment variable.
    public GitHubRepositoryProvider(string tokenEnvVar = DefaultTokenEnvVar)
        : this(new HttpClient(), Environment.GetEnvironmentVariable(tokenEnvVar))
    {
    }

    // Test ctor: inject a fake HttpMessageHandler. No real network.
    public GitHubRepositoryProvider(HttpMessageHandler handler, string? token)
        : this(new HttpClient(handler), token)
    {
    }

    private GitHubRepositoryProvider(HttpClient http, string? token)
    {
        _http = http;
        _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    public bool HasToken => _token is not null;

    public async Task<(ProviderCapabilities, RepoInfo)> ProbeAsync(
        string owner, string repo, CancellationToken ct) =>
        (Capabilities, await GetRepoAsync(owner, repo, ct));

    public async Task<RepoInfo> GetRepoAsync(string owner, string repo, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get,
            $"/repos/{Esc(owner)}/{Esc(repo)}", body: null, ct);
        var r = doc.RootElement;
        return new RepoInfo(
            Owner: r.GetProperty("owner").GetProperty("login").GetString() ?? owner,
            Name: r.GetProperty("name").GetString() ?? repo,
            DefaultBranch: r.GetProperty("default_branch").GetString() ?? "main",
            IsPrivate: r.TryGetProperty("private", out var p) && p.GetBoolean(),
            Description: GetNullableString(r, "description"),
            HtmlUrl: GetNullableString(r, "html_url"));
    }

    public async Task<BranchInfo> CreateBranchAsync(
        string owner, string repo, string branch, string baseSha, CancellationToken ct)
    {
        RequireToken("create a branch");
        using var doc = await SendJsonAsync(HttpMethod.Post,
            $"/repos/{Esc(owner)}/{Esc(repo)}/git/refs",
            new { @ref = $"refs/heads/{branch}", sha = baseSha }, ct);
        var r = doc.RootElement;
        return new BranchInfo(
            Name: branch,
            Sha: r.GetProperty("object").GetProperty("sha").GetString() ?? baseSha);
    }

    public async Task<BranchInfo> GetBranchAsync(
        string owner, string repo, string branch, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get,
            $"/repos/{Esc(owner)}/{Esc(repo)}/git/ref/heads/{branch}", body: null, ct);
        var r = doc.RootElement;
        return new BranchInfo(branch,
            r.GetProperty("object").GetProperty("sha").GetString() ?? "");
    }

    public async Task<PullRequestInfo> CreateDraftPullRequestAsync(
        string owner, string repo, string head, string baseRef,
        string title, string body, CancellationToken ct)
    {
        RequireToken("create a draft PR");
        using var doc = await SendJsonAsync(HttpMethod.Post,
            $"/repos/{Esc(owner)}/{Esc(repo)}/pulls",
            // draft: true is hardcoded — locked decision, not a parameter.
            new { title, head, @base = baseRef, body, draft = true }, ct);
        return ParsePullRequest(doc.RootElement);
    }

    public async Task<PullRequestInfo> GetPullRequestAsync(
        string owner, string repo, int number, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get,
            $"/repos/{Esc(owner)}/{Esc(repo)}/pulls/{number}", body: null, ct);
        return ParsePullRequest(doc.RootElement);
    }

    public async Task<IReadOnlyList<CheckRunInfo>> ListChecksAsync(
        string owner, string repo, string sha, CancellationToken ct)
    {
        var results = new List<CheckRunInfo>();
        using (var doc = await SendJsonAsync(HttpMethod.Get,
            $"/repos/{Esc(owner)}/{Esc(repo)}/commits/{Esc(sha)}/check-runs", body: null, ct))
        {
            if (doc.RootElement.TryGetProperty("check_runs", out var runs))
                foreach (var run in runs.EnumerateArray())
                    results.Add(new CheckRunInfo(
                        Name: run.GetProperty("name").GetString() ?? "(unnamed check)",
                        Status: run.GetProperty("status").GetString() ?? "unknown",
                        Conclusion: GetNullableString(run, "conclusion"),
                        HtmlUrl: GetNullableString(run, "html_url")));
        }
        // Legacy commit statuses ride along; absence is not an error.
        try
        {
            using var doc = await SendJsonAsync(HttpMethod.Get,
                $"/repos/{Esc(owner)}/{Esc(repo)}/commits/{Esc(sha)}/status", body: null, ct);
            if (doc.RootElement.TryGetProperty("statuses", out var statuses))
                foreach (var s in statuses.EnumerateArray())
                    results.Add(new CheckRunInfo(
                        Name: s.GetProperty("context").GetString() ?? "(status)",
                        Status: s.GetProperty("state").GetString() ?? "unknown",
                        Conclusion: s.GetProperty("state").GetString(),
                        HtmlUrl: GetNullableString(s, "target_url")));
        }
        catch (RepositoryProviderException ex) when (ex.Kind == RepositoryErrorKind.NotFound)
        {
            // No statuses for this SHA — check runs already collected.
        }
        return results;
    }

    // Bounded polling (poll-only ingress, §11): at most maxAttempts
    // reads, then return whatever state exists — never an unbounded
    // wait, never a fabricated green. Complete = every check completed
    // (or no checks reported at all, which the caller must treat as
    // "no CI evidence", not success).
    public async Task<IReadOnlyList<CheckRunInfo>> PollChecksAsync(
        string owner, string repo, string sha,
        int maxAttempts = 10, TimeSpan? delay = null, CancellationToken ct = default)
    {
        var wait = delay ?? TimeSpan.FromSeconds(15);
        IReadOnlyList<CheckRunInfo> checks = [];
        for (var attempt = 1; attempt <= Math.Max(1, maxAttempts); attempt++)
        {
            checks = await ListChecksAsync(owner, repo, sha, ct);
            var running = checks.Any(c =>
                c.Status is "queued" or "in_progress" or "pending");
            if (!running || attempt == maxAttempts) return checks;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        }
        return checks;
    }

    public async Task PostEvidenceCommentAsync(
        string owner, string repo, int prNumber, string body, CancellationToken ct)
    {
        RequireToken("post an evidence comment");
        using var _ = await SendJsonAsync(HttpMethod.Post,
            $"/repos/{Esc(owner)}/{Esc(repo)}/issues/{prNumber}/comments",
            new { body }, ct);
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
        Number: r.GetProperty("number").GetInt32(),
        Title: r.GetProperty("title").GetString() ?? "",
        State: r.GetProperty("state").GetString() ?? "unknown",
        Draft: r.TryGetProperty("draft", out var d) && d.GetBoolean(),
        HeadRef: r.GetProperty("head").GetProperty("ref").GetString() ?? "",
        HeadSha: r.GetProperty("head").GetProperty("sha").GetString() ?? "",
        BaseRef: r.GetProperty("base").GetProperty("ref").GetString() ?? "",
        HtmlUrl: GetNullableString(r, "html_url"));

    private static string? GetNullableString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static string Esc(string segment) => Uri.EscapeDataString(segment);

    private async Task<JsonDocument> SendJsonAsync(
        HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, ApiBase + path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("SpindleHarness/0.4 (+https://github.com/shiladitya-ai/slm-agent-harness)");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (_token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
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
                $"GitHub API unreachable for {method} {path}: {ex.Message}. " +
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

    // Error messages carry status + GitHub's message only — never the
    // Authorization header or token value.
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
        catch (JsonException) { /* non-JSON error body; status alone is enough */ }

        var rateExhausted =
            response.Headers.TryGetValues("X-RateLimit-Remaining", out var rem) &&
            rem.FirstOrDefault() == "0";
        var (kind, hint) = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => (RepositoryErrorKind.Unauthorized,
                "Token missing, expired, or revoked. Re-issue the fine-grained PAT and reset the env var."),
            HttpStatusCode.Forbidden when rateExhausted => (RepositoryErrorKind.RateLimited,
                "Rate limit exhausted. Wait for reset (X-RateLimit-Reset) or authenticate; do not retry in a tight loop."),
            HttpStatusCode.TooManyRequests => (RepositoryErrorKind.RateLimited,
                "Secondary rate limit. Back off before retrying."),
            HttpStatusCode.Forbidden => (RepositoryErrorKind.Forbidden,
                "Token lacks permission for this repo/operation, or branch protection refused. Check PAT repo selection + scopes."),
            HttpStatusCode.NotFound => (RepositoryErrorKind.NotFound,
                "Repo/branch/PR not found, or not visible to this token (fine-grained PATs only see selected repos)."),
            HttpStatusCode.UnprocessableEntity => (RepositoryErrorKind.Validation,
                "GitHub rejected the payload — commonly: PR already exists for this head->base, or branch name already exists."),
            _ when (int)response.StatusCode >= 500 => (RepositoryErrorKind.Transient,
                "GitHub server error. Safe to retry with backoff."),
            _ => (RepositoryErrorKind.Validation, "Unexpected GitHub response."),
        };
        return new RepositoryProviderException(kind,
            $"GitHub {(int)response.StatusCode} on {method} {path}" +
            (detail.Length > 0 ? $": {detail}" : "") + $". {hint}");
    }
}
