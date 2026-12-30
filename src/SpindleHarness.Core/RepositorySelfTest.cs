using System.Net;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4c gate self-test: fake HttpMessageHandler, zero real network.
// Proves request shapes (draft:true hardcoded, auth header sent but
// never logged), error mapping, dry-run sends nothing, hash-bound
// confirm refuses on mismatch, bounded polling, and local-provider
// degradation. The live probe against the real repo is the owner's
// machine step (docs/phase4c-github-adapter.md).

public static class RepositorySelfTest
{
    private sealed record Captured(string Method, string Url, string? Body, string? Auth, string? Accept);

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Json, Dictionary<string, string>? Headers)> Responses = new();
        public List<Captured> Requests = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Captured(
                request.Method.Method,
                request.RequestUri!.ToString(),
                body,
                request.Headers.Authorization?.ToString(),
                request.Headers.Accept.ToString()));
            var (status, json, headers) = Responses.Count > 0
                ? Responses.Dequeue()
                : (HttpStatusCode.OK, "{}", null);
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            if (headers is not null)
                foreach (var (k, v) in headers) response.Headers.Add(k, v);
            return response;
        }
    }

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
        const string headSha = "adb86c05929e03cb1a3e73a49888461c588df238";
        var ct = CancellationToken.None;

        // 1) Probe parses repo + capabilities; auth + accept headers sent.
        var h1 = new FakeHandler();
        h1.Responses.Enqueue((HttpStatusCode.OK,
            """{"name":"slm-agent-harness","default_branch":"main","private":false,"description":"harness","html_url":"https://github.com/shiladitya-ai/slm-agent-harness","owner":{"login":"shiladitya-ai"}}""",
            null));
        var gh1 = new GitHubRepositoryProvider(h1, token);
        var (caps, repo) = gh1.ProbeAsync("shiladitya-ai", "slm-agent-harness", ct).GetAwaiter().GetResult();
        Check("probe: repo parsed (owner/default branch/public)",
            repo.Owner == "shiladitya-ai" && repo.DefaultBranch == "main" && !repo.IsPrivate);
        Check("probe: capabilities draft+checks+comments true",
            caps.DraftPullRequests && caps.CheckRuns && caps.EvidenceComments);
        Check("probe: bearer auth + github accept headers sent",
            h1.Requests[0].Auth == $"Bearer {token}" &&
            (h1.Requests[0].Accept?.Contains("application/vnd.github+json") ?? false));

        // 2) Draft PR: draft:true hardcoded in payload, correct endpoint.
        var h2 = new FakeHandler();
        h2.Responses.Enqueue((HttpStatusCode.Created,
            "{\"number\":7,\"title\":\"t\",\"state\":\"open\",\"draft\":true,\"html_url\":\"https://github.com/o/r/pull/7\",\"head\":{\"ref\":\"spindle/x\",\"sha\":\"" + headSha + "\"},\"base\":{\"ref\":\"main\"}}",
            null));
        var gh2 = new GitHubRepositoryProvider(h2, token);
        var pr = gh2.CreateDraftPullRequestAsync("o", "r", "spindle/x", "main", "t", "evidence", ct)
            .GetAwaiter().GetResult();
        using (var payload = JsonDocument.Parse(h2.Requests[0].Body!))
            Check("pr-draft: payload draft=true, head/base exact",
                payload.RootElement.GetProperty("draft").GetBoolean() &&
                payload.RootElement.GetProperty("head").GetString() == "spindle/x" &&
                payload.RootElement.GetProperty("base").GetString() == "main");
        Check("pr-draft: POST /repos/o/r/pulls, response draft + head sha",
            h2.Requests[0].Method == "POST" &&
            h2.Requests[0].Url.EndsWith("/repos/o/r/pulls", StringComparison.Ordinal) &&
            pr.Draft && pr.HeadSha == headSha && pr.Number == 7);

        // 3) Branch creation payload: refs/heads/<name> at exact sha.
        var h3 = new FakeHandler();
        h3.Responses.Enqueue((HttpStatusCode.Created,
            "{\"ref\":\"refs/heads/spindle/x\",\"object\":{\"sha\":\"" + headSha + "\"}}", null));
        var gh3 = new GitHubRepositoryProvider(h3, token);
        gh3.CreateBranchAsync("o", "r", "spindle/x", headSha, ct).GetAwaiter().GetResult();
        using (var payload = JsonDocument.Parse(h3.Requests[0].Body!))
            Check("branch: refs/heads payload at exact base sha",
                payload.RootElement.GetProperty("ref").GetString() == "refs/heads/spindle/x" &&
                payload.RootElement.GetProperty("sha").GetString() == headSha);

        // 3b) Remote branch head lookup (hash-bound confirm source).
        var h3b = new FakeHandler();
        h3b.Responses.Enqueue((HttpStatusCode.OK,
            "{\"ref\":\"refs/heads/spindle/x\",\"object\":{\"sha\":\"" + headSha + "\"}}", null));
        var gh3b = new GitHubRepositoryProvider(h3b, token);
        var remoteBranch = gh3b.GetBranchAsync("o", "r", "spindle/x", ct).GetAwaiter().GetResult();
        Check("branch lookup: GET git/ref/heads/<branch>, exact remote sha",
            h3b.Requests[0].Method == "GET" &&
            h3b.Requests[0].Url.EndsWith("/repos/o/r/git/ref/heads/spindle/x", StringComparison.Ordinal) &&
            remoteBranch.Sha == headSha);

        // 4) Checks: check-runs + statuses merged, conclusions parsed.
        var h4 = new FakeHandler();
        h4.Responses.Enqueue((HttpStatusCode.OK,
            """{"total_count":1,"check_runs":[{"name":"build-and-selftest","status":"completed","conclusion":"success","html_url":"https://github.com/o/r/runs/1"}]}""",
            null));
        h4.Responses.Enqueue((HttpStatusCode.OK,
            """{"state":"success","statuses":[]}""", null));
        var gh4 = new GitHubRepositoryProvider(h4, token);
        var checks = gh4.ListChecksAsync("o", "r", headSha, ct).GetAwaiter().GetResult();
        Check("checks: parsed by exact sha, success conclusion",
            checks.Count == 1 && checks[0].Conclusion == "success" &&
            h4.Requests[0].Url.Contains($"/commits/{headSha}/check-runs", StringComparison.Ordinal));

        // 5) Error mapping: 401 / 404 / 403-rate / 422, token never in message.
        RepositoryErrorKind KindFor(HttpStatusCode status, Dictionary<string, string>? headers = null)
        {
            var h = new FakeHandler();
            h.Responses.Enqueue((status, """{"message":"boom"}""", headers));
            var gh = new GitHubRepositoryProvider(h, token);
            try { gh.GetRepoAsync("o", "r", ct).GetAwaiter().GetResult(); return (RepositoryErrorKind)(-1); }
            catch (RepositoryProviderException ex)
            {
                if (ex.Message.Contains(token, StringComparison.Ordinal))
                    throw new InvalidOperationException("token leaked into error message");
                return ex.Kind;
            }
        }
        Check("errors: 401->Unauthorized, 404->NotFound, 422->Validation",
            KindFor(HttpStatusCode.Unauthorized) == RepositoryErrorKind.Unauthorized &&
            KindFor(HttpStatusCode.NotFound) == RepositoryErrorKind.NotFound &&
            KindFor(HttpStatusCode.UnprocessableEntity) == RepositoryErrorKind.Validation);
        Check("errors: 403 + rate-remaining 0 -> RateLimited; plain 403 -> Forbidden",
            KindFor(HttpStatusCode.Forbidden,
                new() { ["X-RateLimit-Remaining"] = "0" }) == RepositoryErrorKind.RateLimited &&
            KindFor(HttpStatusCode.Forbidden) == RepositoryErrorKind.Forbidden);

        // 6) Write without token refuses before any request is sent.
        var h6 = new FakeHandler();
        var gh6 = new GitHubRepositoryProvider(h6, token: null);
        var refused = false;
        try { gh6.CreateDraftPullRequestAsync("o", "r", "h", "main", "t", "b", ct).GetAwaiter().GetResult(); }
        catch (RepositoryProviderException ex) { refused = ex.Kind == RepositoryErrorKind.Unauthorized; }
        Check("no-token write: refused, zero requests sent", refused && h6.Requests.Count == 0);

        // 7) Dry-run payload + hash-bound confirm guard.
        var dryRun = DraftPrGuard.BuildPayloadJson("o", "r", "spindle/x", "main", "t", "evidence");
        Check("dry-run: payload shows draft=true and exact head",
            dryRun.Contains("\"draft\": true", StringComparison.Ordinal) &&
            dryRun.Contains("spindle/x", StringComparison.Ordinal));
        Check("confirm: matching >=7-char prefix accepted",
            DraftPrGuard.ValidateConfirm(headSha, "adb86c0") == "adb86c0");
        var mismatchRefused = false;
        try { DraftPrGuard.ValidateConfirm(headSha, "deadbeef"); }
        catch (RepositoryProviderException ex) { mismatchRefused = ex.Kind == RepositoryErrorKind.ConfirmationMismatch; }
        var shortRefused = false;
        try { DraftPrGuard.ValidateConfirm(headSha, "adb"); }
        catch (RepositoryProviderException ex) { shortRefused = ex.Kind == RepositoryErrorKind.ConfirmationMismatch; }
        Check("confirm: mismatch and too-short prefix both refuse",
            mismatchRefused && shortRefused);

        // 8) Bounded polling: stops at maxAttempts, returns running state honestly.
        var h8 = new FakeHandler();
        for (var i = 0; i < 6; i++)
        {
            h8.Responses.Enqueue((HttpStatusCode.OK,
                """{"total_count":1,"check_runs":[{"name":"ci","status":"in_progress","conclusion":null}]}""", null));
            h8.Responses.Enqueue((HttpStatusCode.OK, """{"state":"pending","statuses":[]}""", null));
        }
        var gh8 = new GitHubRepositoryProvider(h8, token);
        var polled = gh8.PollChecksAsync("o", "r", headSha, maxAttempts: 3, delay: TimeSpan.Zero, ct)
            .GetAwaiter().GetResult();
        Check("poll: bounded at maxAttempts, running state not fabricated green",
            h8.Requests.Count == 6 && polled[0].Status == "in_progress" && polled[0].Conclusion is null);

        // 9) Local provider: HEAD/origin read, degradation explicit.
        var tmp = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"spindle-repo-selftest-{Guid.NewGuid():N}"));
        try
        {
            var gitDir = Directory.CreateDirectory(Path.Combine(tmp.FullName, ".git", "refs", "heads"));
            File.WriteAllText(Path.Combine(tmp.FullName, ".git", "HEAD"), "ref: refs/heads/main\n");
            File.WriteAllText(Path.Combine(gitDir.FullName, "main"), headSha + "\n");
            File.WriteAllText(Path.Combine(tmp.FullName, ".git", "config"),
                "[remote \"origin\"]\n\turl = https://github.com/shiladitya-ai/slm-agent-harness.git\n");
            var local = new LocalRepositoryProvider(tmp.FullName);
            var (branch, sha) = local.ReadHead();
            var (owner, name, _) = local.ReadOrigin();
            Check("local: HEAD branch+sha and origin owner/repo read from .git",
                branch == "main" && sha == headSha &&
                owner == "shiladitya-ai" && name == "slm-agent-harness");
            Check("local: capabilities honestly degraded (no draft/checks/comments)",
                !local.Capabilities.DraftPullRequests && !local.Capabilities.CheckRuns &&
                !local.Capabilities.EvidenceComments);
            var unsupported = false;
            try { local.CreateDraftPullRequestAsync("o", "r", "h", "main", "t", "b", ct).GetAwaiter().GetResult(); }
            catch (RepositoryProviderException ex) { unsupported = ex.Kind == RepositoryErrorKind.Unsupported; }
            var localChecks = local.ListChecksAsync("o", "r", headSha, ct).GetAwaiter().GetResult();
            Check("local: draft PR throws Unsupported; checks empty (no CI evidence, not green)",
                unsupported && localChecks.Count == 0);
        }
        finally { tmp.Delete(recursive: true); }

        // 10) Azure DevOps: probe + Basic PAT auth form + endpoints.
        const string pat = "azure-pat-never-logged";
        var ha = new FakeHandler();
        ha.Responses.Enqueue((HttpStatusCode.OK,
            """{"id":"guid","name":"slm-agent-harness","defaultBranch":"refs/heads/main","webUrl":"https://dev.azure.com/org/proj/_git/slm-agent-harness"}""",
            null));
        var az = new AzureDevOpsRepositoryProvider("org", "proj", ha, pat);
        var (azCaps, azRepo) = az.ProbeAsync("org", "slm-agent-harness", ct).GetAwaiter().GetResult();
        var expectedBasic = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + pat));
        Check("azure probe: org/project/repo endpoint + api-version, default branch stripped",
            ha.Requests[0].Url.Contains(
                "dev.azure.com/org/proj/_apis/git/repositories/slm-agent-harness?api-version=", StringComparison.Ordinal) &&
            azRepo.DefaultBranch == "main" && azCaps.DraftPullRequests && !azCaps.CheckRuns);
        Check("azure auth: Basic base64(:PAT), raw PAT not in header",
            ha.Requests[0].Auth == expectedBasic &&
            !(ha.Requests[0].Auth?.Contains(pat, StringComparison.Ordinal) ?? true));

        // 11) Azure draft PR: isDraft hardcoded, refs, workItemRefs, no bypass.
        var hb = new FakeHandler();
        hb.Responses.Enqueue((HttpStatusCode.Created,
            "{\"pullRequestId\":42,\"title\":\"t\",\"status\":\"active\",\"isDraft\":true,\"sourceRefName\":\"refs/heads/spindle/x\",\"targetRefName\":\"refs/heads/main\",\"lastMergeSourceCommit\":{\"commitId\":\"" + headSha + "\"},\"_links\":{\"web\":{\"href\":\"https://dev.azure.com/org/proj/_git/r/pullrequest/42\"}}} ",
            null));
        var az2 = new AzureDevOpsRepositoryProvider("org", "proj", hb, pat);
        var azPr = az2.CreateDraftPullRequestAsync("org", "r", "spindle/x", "main", "t", "evidence",
            workItemIds: [123, 456], ct).GetAwaiter().GetResult();
        using (var payload = JsonDocument.Parse(hb.Requests[0].Body!))
        {
            var root = payload.RootElement;
            Check("azure pr-draft: isDraft=true, source/target refs, workItemRefs linked",
                root.GetProperty("isDraft").GetBoolean() &&
                root.GetProperty("sourceRefName").GetString() == "refs/heads/spindle/x" &&
                root.GetProperty("targetRefName").GetString() == "refs/heads/main" &&
                root.GetProperty("workItemRefs").GetArrayLength() == 2 &&
                root.GetProperty("workItemRefs")[0].GetProperty("id").GetString() == "123");
            Check("azure pr-draft: no bypassPolicy/autoComplete in payload",
                !root.TryGetProperty("bypassPolicy", out _) &&
                !root.TryGetProperty("autoCompleteSetBy", out _));
        }
        Check("azure pr-draft: POST pullrequests, response draft + id + head sha",
            hb.Requests[0].Url.Contains("/pullrequests?api-version=", StringComparison.Ordinal) &&
            azPr.Draft && azPr.Number == 42 && azPr.HeadSha == headSha);

        // 12) Azure branch: zero oldObjectId (create-only, never force).
        var hc = new FakeHandler();
        hc.Responses.Enqueue((HttpStatusCode.OK,
            """{"count":1,"value":[{"success":true,"name":"refs/heads/spindle/x"}]}""", null));
        var az3 = new AzureDevOpsRepositoryProvider("org", "proj", hc, pat);
        az3.CreateBranchAsync("org", "r", "spindle/x", headSha, ct).GetAwaiter().GetResult();
        using (var payload = JsonDocument.Parse(hc.Requests[0].Body!))
            Check("azure branch: create-only ref update (zero oldObjectId)",
                payload.RootElement[0].GetProperty("oldObjectId").GetString() == new string('0', 40) &&
                payload.RootElement[0].GetProperty("newObjectId").GetString() == headSha);

        // 12b) Azure remote branch head lookup.
        var hc2 = new FakeHandler();
        hc2.Responses.Enqueue((HttpStatusCode.OK,
            "{\"count\":1,\"value\":[{\"name\":\"refs/heads/spindle/x\",\"objectId\":\"" + headSha + "\"}]}", null));
        var az3b = new AzureDevOpsRepositoryProvider("org", "proj", hc2, pat);
        var azBranch = az3b.GetBranchAsync("org", "r", "spindle/x", ct).GetAwaiter().GetResult();
        Check("azure branch lookup: refs filter heads/<branch>, exact objectId",
            hc2.Requests[0].Url.Contains("/refs?filter=heads/spindle/x", StringComparison.Ordinal) &&
            azBranch.Sha == headSha);

        // 13) Azure statuses + error mapping, PAT never in message.
        var hd = new FakeHandler();
        hd.Responses.Enqueue((HttpStatusCode.OK,
            """{"count":1,"value":[{"state":"succeeded","context":{"name":"build-validation"},"targetUrl":"https://dev.azure.com/org/proj/_build/1"}]}""",
            null));
        var az4 = new AzureDevOpsRepositoryProvider("org", "proj", hd, pat);
        var azChecks = az4.ListChecksAsync("org", "r", headSha, ct).GetAwaiter().GetResult();
        Check("azure checks: commit statuses by exact sha, succeeded->success",
            azChecks.Count == 1 && azChecks[0].Conclusion == "success" &&
            hd.Requests[0].Url.Contains($"/commits/{headSha}/statuses", StringComparison.Ordinal));
        RepositoryErrorKind AzKindFor(HttpStatusCode status)
        {
            var h = new FakeHandler();
            h.Responses.Enqueue((status, """{"message":"boom"}""", null));
            var p = new AzureDevOpsRepositoryProvider("org", "proj", h, pat);
            try { p.GetRepoAsync("org", "r", ct).GetAwaiter().GetResult(); return (RepositoryErrorKind)(-1); }
            catch (RepositoryProviderException ex)
            {
                if (ex.Message.Contains(pat, StringComparison.Ordinal))
                    throw new InvalidOperationException("PAT leaked into error message");
                return ex.Kind;
            }
        }
        Check("azure errors: 401->Unauthorized, 404->NotFound, 409->Validation, 403->Forbidden",
            AzKindFor(HttpStatusCode.Unauthorized) == RepositoryErrorKind.Unauthorized &&
            AzKindFor(HttpStatusCode.NotFound) == RepositoryErrorKind.NotFound &&
            AzKindFor(HttpStatusCode.Conflict) == RepositoryErrorKind.Validation &&
            AzKindFor(HttpStatusCode.Forbidden) == RepositoryErrorKind.Forbidden);

        Console.WriteLine(passed == total
            ? $"Repository self-test: ALL PASS ({passed}/{total})"
            : $"Repository self-test: {passed}/{total} PASS");
        return passed == total ? 0 : 1;
    }
}
