using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4f — GitHub Issues work-item adapter (locked design §3.1
// mix-and-match, §11 poll-only ingress). First IWorkItemProvider
// implementation: issues labelled for the factory become ticket
// work-orders (IntakeImporter); factory state syncs back as labels
// (spindle:needs-me / spindle:running / spindle:done) plus evidence
// comments. The harness NEVER closes an issue — closing is the
// human's judgement that the work is accepted, same rule as never
// approving its own PR. There is no close method in this class.
//
// Auth: fine-grained PAT from an environment variable (default
// GITHUB_TOKEN, name configurable), same rule as the repository
// adapter: value never logged, stored, or put in error messages.
// Reads work unauthenticated on public repos (lower rate limits);
// writes (labels, comments) require the token.
// PAT scopes (this repo only): Issues read/write. Nothing else is
// needed for intake; Contents/Pull-request scopes belong to the
// repository adapter's token if the owner separates them.

public sealed record GitHubIssue(
    int Number,
    string Title,
    string Body,
    string State,
    string? HtmlUrl,
    IReadOnlyList<string> Labels,
    IReadOnlyList<string> Assignees,
    string? UpdatedAt);

public sealed class GitHubIssuesProvider : IWorkItemProvider
{
    public const string DefaultTokenEnvVar = "GITHUB_TOKEN";
    public const string IntakeLabel = "spindle";
    public static readonly string[] FactoryStateLabels =
        ["spindle:needs-me", "spindle:running", "spindle:done"];
    private const string ApiBase = "https://api.github.com";

    private readonly HttpClient _http;
    private readonly string? _token;

    public string Owner { get; }
    public string Repo { get; }
    public bool HasToken => _token is not null;

    public ProviderCapabilities Capabilities { get; } = new(
        Provider: "github-issues",
        DraftPullRequests: false,
        CheckRuns: false,
        CommitStatuses: false,
        EvidenceComments: true,
        BranchCreation: false,
        Notes: "Issues intake poll-only; factory state as spindle:* labels; " +
               "evidence comments; harness never closes an issue.");

    // Production ctor: token from the named environment variable.
    public GitHubIssuesProvider(string owner, string repo,
        string tokenEnvVar = DefaultTokenEnvVar)
        : this(new HttpClient(), Environment.GetEnvironmentVariable(tokenEnvVar), owner, repo)
    {
    }

    // Test ctor: inject a fake HttpMessageHandler. No real network.
    public GitHubIssuesProvider(HttpMessageHandler handler, string? token,
        string owner, string repo)
        : this(new HttpClient(handler), token, owner, repo)
    {
    }

    private GitHubIssuesProvider(HttpClient http, string? token, string owner, string repo)
    {
        _http = http;
        _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        Owner = owner;
        Repo = repo;
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    /// List issues for intake. GitHub's issues endpoint also returns
    /// pull requests (they carry a pull_request key) — those are
    /// excluded here, deterministically, never imported as work.
    public async Task<IReadOnlyList<GitHubIssue>> ListIssuesAsync(
        string? label = IntakeLabel, string? assignee = null,
        string state = "open", CancellationToken ct = default)
    {
        var query = new List<string> { $"state={Esc(state)}", "per_page=100" };
        if (!string.IsNullOrWhiteSpace(label)) query.Add($"labels={Esc(label)}");
        if (!string.IsNullOrWhiteSpace(assignee)) query.Add($"assignee={Esc(assignee)}");
        using var doc = await SendJsonAsync(HttpMethod.Get,
            $"/repos/{Esc(Owner)}/{Esc(Repo)}/issues?{string.Join("&", query)}",
            body: null, ct);
        var issues = new List<GitHubIssue>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.TryGetProperty("pull_request", out _)) continue; // PR, not an issue
            issues.Add(ParseIssue(el));
        }
        return issues;
    }

    public async Task<GitHubIssue> GetIssueAsync(int number, CancellationToken ct = default)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get,
            $"/repos/{Esc(Owner)}/{Esc(Repo)}/issues/{number}", body: null, ct);
        if (doc.RootElement.TryGetProperty("pull_request", out _))
            throw new RepositoryProviderException(RepositoryErrorKind.Validation,
                $"#{number} is a pull request, not an issue; intake imports issues only.");
        return ParseIssue(doc.RootElement);
    }

    /// Evidence comment on the issue. Evidence, not state: the comment
    /// says what the factory did and links the ticket; the human
    /// decides what it means.
    public async Task PostCommentAsync(int number, string body, CancellationToken ct = default)
    {
        RequireToken("post an evidence comment");
        using var _ = await SendJsonAsync(HttpMethod.Post,
            $"/repos/{Esc(Owner)}/{Esc(Repo)}/issues/{number}/comments",
            new { body }, ct);
    }

    /// Sync factory state as exactly one spindle:* label: add the
    /// target, remove the other factory-state labels. Non-factory
    /// labels are never touched. A missing label on remove (404) is
    /// already-the-desired-state, not an error.
    public async Task SetFactoryLabelAsync(int number, string stateLabel,
        CancellationToken ct = default)
    {
        if (!FactoryStateLabels.Contains(stateLabel))
            throw new RepositoryProviderException(RepositoryErrorKind.Validation,
                $"Unknown factory state label '{stateLabel}'. " +
                $"Allowed: {string.Join(", ", FactoryStateLabels)}.");
        RequireToken("sync factory state labels");
        using (var _ = await SendJsonAsync(HttpMethod.Post,
            $"/repos/{Esc(Owner)}/{Esc(Repo)}/issues/{number}/labels",
            new { labels = new[] { stateLabel } }, ct)) { }
        foreach (var other in FactoryStateLabels.Where(l => l != stateLabel))
        {
            try
            {
                using var _ = await SendJsonAsync(HttpMethod.Delete,
                    $"/repos/{Esc(Owner)}/{Esc(Repo)}/issues/{number}/labels/{Esc(other)}",
                    body: null, ct);
            }
            catch (RepositoryProviderException ex)
                when (ex.Kind == RepositoryErrorKind.NotFound)
            {
                // Label not present — desired state already holds.
            }
        }
    }

    // ---- IWorkItemProvider (normalized shapes) ----

    /// Query string: label=<l>;assignee=<a>;state=<s> (all optional;
    /// defaults label=spindle, state=open).
    public async Task<IReadOnlyList<WorkItemInfo>> QueryAsync(string query, CancellationToken ct)
    {
        string? label = IntakeLabel, assignee = null;
        var state = "open";
        foreach (var part in query.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            switch (kv[0].Trim().ToLowerInvariant())
            {
                case "label": label = kv[1].Trim(); break;
                case "assignee": assignee = kv[1].Trim(); break;
                case "state": state = kv[1].Trim(); break;
            }
        }
        var issues = await ListIssuesAsync(label, assignee, state, ct);
        return issues.Select(ToWorkItem).ToList();
    }

    public async Task<WorkItemInfo> GetAsync(string id, CancellationToken ct) =>
        ToWorkItem(await GetIssueAsync(ParseNumber(id), ct));

    /// Transition = factory-state label sync only. "closed" (and any
    /// non-factory state) is refused, not forced: the harness never
    /// closes an issue.
    public async Task TransitionAsync(string id, string targetState, string comment,
        CancellationToken ct)
    {
        var label = targetState.Trim().ToLowerInvariant() switch
        {
            "needs-me" or "spindle:needs-me" => "spindle:needs-me",
            "running" or "spindle:running" => "spindle:running",
            "done" or "spindle:done" => "spindle:done",
            _ => throw new RepositoryProviderException(RepositoryErrorKind.Unsupported,
                $"Refusing transition to '{targetState}': the harness syncs factory " +
                "state labels only and never closes an issue. Closing is the human's call."),
        };
        var number = ParseNumber(id);
        await SetFactoryLabelAsync(number, label, ct);
        if (!string.IsNullOrWhiteSpace(comment))
            await PostCommentAsync(number, comment, ct);
    }

    public Task AddCommentAsync(string id, string body, CancellationToken ct) =>
        PostCommentAsync(ParseNumber(id), body, ct);

    private WorkItemInfo ToWorkItem(GitHubIssue issue) => new(
        Id: $"{Owner}/{Repo}#{issue.Number}",
        Title: issue.Title,
        State: issue.State,
        AssignedTo: issue.Assignees.FirstOrDefault(),
        HtmlUrl: issue.HtmlUrl,
        Tags: issue.Labels);

    private static int ParseNumber(string id)
    {
        var tail = id.Split('#').Last();
        if (!int.TryParse(tail, out var n))
            throw new RepositoryProviderException(RepositoryErrorKind.Validation,
                $"Work item id '{id}' does not end in an issue number.");
        return n;
    }

    private static GitHubIssue ParseIssue(JsonElement el) => new(
        Number: el.GetProperty("number").GetInt32(),
        Title: el.GetProperty("title").GetString() ?? "",
        Body: GetNullableString(el, "body") ?? "",
        State: el.GetProperty("state").GetString() ?? "unknown",
        HtmlUrl: GetNullableString(el, "html_url"),
        Labels: el.TryGetProperty("labels", out var labels)
            ? labels.EnumerateArray()
                .Select(l => l.ValueKind == JsonValueKind.String
                    ? l.GetString() ?? ""
                    : l.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "")
                .Where(s => s.Length > 0).ToList()
            : [],
        Assignees: el.TryGetProperty("assignees", out var assignees)
            ? assignees.EnumerateArray()
                .Select(a => a.TryGetProperty("login", out var login)
                    ? login.GetString() ?? "" : "")
                .Where(s => s.Length > 0).ToList()
            : [],
        UpdatedAt: GetNullableString(el, "updated_at"));

    private void RequireToken(string action)
    {
        if (_token is null)
            throw new RepositoryProviderException(RepositoryErrorKind.Unauthorized,
                $"Cannot {action}: no token in environment variable " +
                $"{DefaultTokenEnvVar} (or the configured name). Set it in this " +
                "shell only; never put the value in config, chat, or a ticket.");
    }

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

    // Same mapping as the repository adapter; messages carry status +
    // GitHub's message only — never the token.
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
        catch (JsonException) { /* status alone is enough */ }

        var rateExhausted =
            response.Headers.TryGetValues("X-RateLimit-Remaining", out var rem) &&
            rem.FirstOrDefault() == "0";
        var (kind, hint) = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => (RepositoryErrorKind.Unauthorized,
                "Token missing, expired, or revoked. Re-issue the fine-grained PAT and reset the env var."),
            HttpStatusCode.Forbidden when rateExhausted => (RepositoryErrorKind.RateLimited,
                "Rate limit exhausted. Wait for reset or authenticate; do not retry in a tight loop."),
            HttpStatusCode.TooManyRequests => (RepositoryErrorKind.RateLimited,
                "Secondary rate limit. Back off before retrying."),
            HttpStatusCode.Forbidden => (RepositoryErrorKind.Forbidden,
                "Token lacks Issues permission for this repo. Check PAT repo selection + Issues read/write scope."),
            HttpStatusCode.NotFound => (RepositoryErrorKind.NotFound,
                "Repo/issue/label not found, or not visible to this token."),
            HttpStatusCode.UnprocessableEntity => (RepositoryErrorKind.Validation,
                "GitHub rejected the payload."),
            _ when (int)response.StatusCode >= 500 => (RepositoryErrorKind.Transient,
                "GitHub server error. Safe to retry with backoff."),
            _ => (RepositoryErrorKind.Validation, "Unexpected GitHub response."),
        };
        return new RepositoryProviderException(kind,
            $"GitHub {(int)response.StatusCode} on {method} {path}" +
            (detail.Length > 0 ? $": {detail}" : "") + $". {hint}");
    }
}
