using System.Net;
using System.Text;

namespace SpindleHarness.Core;

// Phase 4f gate self-test: fake HttpMessageHandler, zero real network,
// temp ticket store. Proves PR exclusion, issue->ticket mapping,
// dedupe/update/unchanged, dry-run writes nothing, factory label sync
// payload, never-close refusal, and token absence from errors. The
// live dry-run + labelled test issue import is the owner's machine
// step (docs/phase4f-github-issues-intake.md).

public static class IntakeSelfTest
{
    private sealed record Captured(string Method, string Url, string? Body, string? Auth);

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Json)> Responses = new();
        public List<Captured> Requests = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Captured(request.Method.Method,
                request.RequestUri!.ToString(), body,
                request.Headers.Authorization?.ToString()));
            var (status, json) = Responses.Count > 0
                ? Responses.Dequeue() : (HttpStatusCode.OK, "{}");
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }

    private const string IssueJson = """
        {"number":7,"title":"Add retry to payment client","state":"open",
         "html_url":"https://github.com/o/r/issues/7","updated_at":"2026-12-30T00:00:00Z",
         "body":"Retries with backoff.\n\n## Acceptance criteria\n- [ ] 3 attempts with jitter\n- [ ] Circuit breaker after 5 failures\n- Metrics emitted\n",
         "labels":[{"name":"spindle"},{"name":"priority: high"}],
         "assignees":[{"login":"shiladitya-ai"}]}
        """;

    private const string PrJson = """
        {"number":8,"title":"A pull request, not work","state":"open",
         "html_url":"https://github.com/o/r/pull/8","body":"","labels":[],
         "assignees":[],"pull_request":{"url":"https://api.github.com/repos/o/r/pulls/8"}}
        """;

    public static int Run()
    {
        var passed = 0;
        var total = 0;
        void Check(string name, bool ok)
        {
            total++;
            if (ok) passed++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
        }
        const string token = "test-token-never-logged";
        var ct = CancellationToken.None;
        var tmp = Path.Combine(Path.GetTempPath(), $"spindle-intake-{Guid.NewGuid():N}");
        try
        {
            // 1) List filters by label and excludes PRs.
            var h1 = new FakeHandler();
            h1.Responses.Enqueue((HttpStatusCode.OK, $"[{IssueJson},{PrJson}]"));
            var provider = new GitHubIssuesProvider(h1, token, "o", "r");
            var issues = provider.ListIssuesAsync("spindle", null, "open", ct)
                .GetAwaiter().GetResult();
            Check("list: label filter in query, PR excluded",
                issues.Count == 1 && issues[0].Number == 7 &&
                h1.Requests[0].Url.Contains("/repos/o/r/issues?") &&
                h1.Requests[0].Url.Contains("labels=spindle") &&
                h1.Requests[0].Auth == $"Bearer {token}");

            // 2) Mapping: risk from labels, acceptance parsed, source set.
            var store = new TicketStore(tmp);
            var plan = IntakeImporter.Plan(store, "o", "r", issues);
            Check("plan: create, high risk from priority label, 3 acceptance checks",
                plan.Count == 1 && plan[0].Action == "create" &&
                plan[0].Risk == RiskTier.High && plan[0].AcceptanceChecks == 3 &&
                plan[0].EntryStation == "triage");
            Check("dry-run: plan writes nothing", store.List().Count == 0);

            // 3) Apply creates ticket in Needs me at triage.
            var applied = IntakeImporter.Apply(store, "o", "r", issues);
            var ticket = store.Load(applied[0].TicketId!)!;
            Check("import: ticket created with source + entry triage",
                ticket.Goal == "Add retry to payment client" &&
                ticket.SourceProvider == "github-issues" &&
                ticket.SourceId == "o/r#7" && ticket.EntryPoint == "triage" &&
                ticket.NextStation()?.Station == "triage" &&
                WorkQueue.BucketOf(ticket) == WorkQueue.NeedsMe &&
                ticket.AcceptanceChecks.Count == 3 &&
                ticket.AcceptanceChecks.All(c => c.Status == AcceptanceStatus.Pending));

            // 4) Re-import unchanged: no duplicate, no rewrite.
            var again = IntakeImporter.Apply(store, "o", "r", issues);
            Check("dedupe: re-import unchanged, still one ticket",
                again[0].Action == "unchanged" && store.List().Count == 1);

            // 5) Changed issue updates source, preserves station states.
            store.Checkpoint(ticket.Id, "triage", StationState.Completed,
                evidence: ["triaged by human"]);
            var changed = issues[0] with
            {
                Title = "Add retry + circuit breaker to payment client",
                Body = issues[0].Body + "- [ ] Dashboard panel\n",
            };
            var updated = IntakeImporter.Apply(store, "o", "r", [changed]);
            var after = store.Load(ticket.Id)!;
            Check("update: goal/checks refreshed, station state preserved",
                updated[0].Action == "update" && store.List().Count == 1 &&
                after.Goal.Contains("circuit breaker") &&
                after.AcceptanceChecks.Count == 4 &&
                after.Station("triage")!.State == StationState.Completed);

            // 6) Label sync: add target, remove other factory labels only.
            var h2 = new FakeHandler();
            h2.Responses.Enqueue((HttpStatusCode.OK, "[]"));          // POST labels
            h2.Responses.Enqueue((HttpStatusCode.OK, "[]"));          // DELETE running
            h2.Responses.Enqueue((HttpStatusCode.NotFound, """{"message":"Label does not exist"}""")); // DELETE done 404 tolerated
            var p2 = new GitHubIssuesProvider(h2, token, "o", "r");
            p2.SetFactoryLabelAsync(7, "spindle:needs-me", ct).GetAwaiter().GetResult();
            Check("label sync: POST needs-me, DELETE other factory labels, 404 tolerated",
                h2.Requests.Count == 3 &&
                h2.Requests[0].Method == "POST" &&
                h2.Requests[0].Url.EndsWith("/issues/7/labels") &&
                h2.Requests[0].Body!.Contains("spindle:needs-me") &&
                h2.Requests.Skip(1).All(r => r.Method == "DELETE" &&
                    r.Url.Contains("spindle%3A")) &&
                h2.Requests.All(r => !r.Url.Contains("spindle%22")));

            // 7) Never close: transition to closed refused, zero requests.
            var h3 = new FakeHandler();
            var p3 = new GitHubIssuesProvider(h3, token, "o", "r");
            var refused = false;
            try
            {
                p3.TransitionAsync("o/r#7", "closed", "", ct).GetAwaiter().GetResult();
            }
            catch (RepositoryProviderException ex)
            {
                refused = ex.Kind == RepositoryErrorKind.Unsupported &&
                          ex.Message.Contains("never closes");
            }
            Check("never close: closed transition refused, nothing sent",
                refused && h3.Requests.Count == 0);

            // 8) No-token write refused before any request; error has no token.
            var h4 = new FakeHandler();
            var p4 = new GitHubIssuesProvider(h4, null, "o", "r");
            var noToken = false;
            try { p4.PostCommentAsync(7, "evidence", ct).GetAwaiter().GetResult(); }
            catch (RepositoryProviderException ex)
            {
                noToken = ex.Kind == RepositoryErrorKind.Unauthorized;
            }
            Check("no-token write: refused, zero requests", noToken && h4.Requests.Count == 0);

            var h5 = new FakeHandler();
            h5.Responses.Enqueue((HttpStatusCode.Unauthorized, """{"message":"Bad credentials"}"""));
            var p5 = new GitHubIssuesProvider(h5, token, "o", "r");
            var mapped = "";
            try { p5.ListIssuesAsync("spindle", null, "open", ct).GetAwaiter().GetResult(); }
            catch (RepositoryProviderException ex) { mapped = ex.Message; }
            Check("errors: 401 mapped, token never in message",
                mapped.Contains("401") && !mapped.Contains(token));

            // 9) Risk mapping defaults.
            Check("risk: critical/low/default-medium from labels",
                IntakeImporter.RiskFromLabels(["p0"]) == RiskTier.Critical &&
                IntakeImporter.RiskFromLabels(["low"]) == RiskTier.Low &&
                IntakeImporter.RiskFromLabels(["spindle"]) == RiskTier.Medium);
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
        Console.WriteLine(passed == total
            ? $"Intake self-test: ALL PASS ({passed}/{total})"
            : $"Intake self-test: {total - passed} FAILED ({passed}/{total})");
        return passed == total ? 0 : 1;
    }
}
