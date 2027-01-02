using System.Text.Json;
using SpindleHarness.Core;

// spindle repair <task-dir> [--yes] [--model qwen3:4b]
// spindle review <file.cs> [--json] [--model qwen3:4b]
// spindle ticket create|list|show|assess|resume|selftest ... (Phase 4a)
var argsList = args.ToList();
if (argsList.Count < 1 || argsList[0] is not ("testgen" or "implement" or "spec" or "triage" or "intake" or "work" or "repo" or "station" or "readiness" or "ticket" or "repair" or "review" or "mcp-server" or "mcp-list" or "mcp-call" or "agent" or "ui" or "rag-index" or "rag-query"))
{
    Console.WriteLine("Usage: spindle repair <task-dir> [--yes] [--model <name>]");
    Console.WriteLine("       spindle review <file.cs> [--json] [--model <name>]");
    Console.WriteLine("       spindle mcp-server <workspace-root>");
    Console.WriteLine("       spindle mcp-list <server-command...>");
    Console.WriteLine("       spindle mcp-call <tool> <json-args> <server-command...>");
    Console.WriteLine("       spindle agent <workspace-root> \"<task>\" [--model <name>]");
    Console.WriteLine("       spindle ui <workspace-root> [port]");
    Console.WriteLine("       spindle rag-index <workspace-root>");
    Console.WriteLine("       spindle rag-query <workspace-root> \"<query>\"");
    Console.WriteLine("       spindle ticket create <workspace-root> \"<goal>\" [--risk low|medium|high|critical] [--json]");
    Console.WriteLine("       spindle ticket list|show|resume <workspace-root> [ticket-id] [--json]");
    Console.WriteLine("       spindle ticket assess <workspace-root> <ticket-id> [--branch-diff] [--ci-green] [--approved-spec] [--apply] [--json]");
    Console.WriteLine("       spindle ticket selftest [workspace-root]");
    Console.WriteLine("       spindle station list|show <station-id> [--json]");
    Console.WriteLine("       spindle readiness <repo-path> [--json] | spindle readiness selftest");
    Console.WriteLine("       spindle repo probe <owner/repo> [--provider github|azuredevops|local] [--json]");
    Console.WriteLine("       spindle repo checks <owner/repo> <sha> [--provider ...] [--json]");
    Console.WriteLine("       spindle repo pr-draft <owner/repo> --head <branch> --base <branch> --title <t> [--body-file <f>] [--head-sha <sha>] [--confirm <sha-prefix>] [--work-items 1,2]");
    Console.WriteLine("       spindle repo selftest");
    Console.WriteLine("       spindle work selftest [workspace-root]");
    Console.WriteLine("       spindle intake github <owner/repo> [--label spindle] [--assignee <login>] [--workspace .] [--apply] [--json]");
    Console.WriteLine("       spindle intake list [--workspace .] [--json] | spindle intake selftest");
    Console.WriteLine("       spindle ticket triage <workspace-root> <ticket-id> [--model spindle-qwen3-4b] [--dry-run] [--no-model] [--force] [--json]");
    Console.WriteLine("       spindle triage selftest | spindle triage eval [workspace-root] [--model <name>] [--no-model]");
    Console.WriteLine("       spindle ticket spec <workspace-root> <ticket-id> [--model spindle-qwen3-4b] [--dry-run] [--no-model] [--force] [--json]");
    Console.WriteLine("       spindle ticket spec-approve <workspace-root> <ticket-id> --confirm <spec-hash-prefix>");
    Console.WriteLine("       spindle ticket spec-sendback <workspace-root> <ticket-id> --reason \"<reason>\"");
    Console.WriteLine("       spindle spec selftest | spindle spec eval [workspace-root] [--model <name>] [--no-model]");
    Console.WriteLine("       spindle ticket implement <workspace-root> <ticket-id> [--model spindle-qwen3-4b] [--dry-run] [--no-model] [--max-iters 3] [--force] [--json]");
    Console.WriteLine("       spindle implement selftest | spindle implement eval [workspace-root] [--model <name>] [--no-model]");
    Console.WriteLine("       spindle ticket testgen <workspace-root> <ticket-id> [--model spindle-qwen3-4b] [--dry-run] [--no-model] [--max-iters 3] [--force] [--json]");
    Console.WriteLine("       spindle testgen selftest | spindle testgen eval [workspace-root] [--model <name>] [--no-model]");
    return 2;
}




// Phase 4j test-generation station self-test + golden eval.
if (argsList[0] == "testgen")
{
    if (argsList.Count < 2) { Console.WriteLine("Usage: spindle testgen selftest | testgen eval [workspace-root] [--model <name>] [--no-model]"); return 2; }
    if (argsList[1] == "selftest")
    {
        try { return TestGenSelfTest.Run(); }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  testgen selftest exception: {ex.Message}");
            Console.WriteLine("TestGen self-test: 1 FAILED (exception)");
            return 1;
        }
    }
    if (argsList[1] == "eval")
    {
        var ws = argsList.Count > 2 && !argsList[2].StartsWith("--")
            ? Path.GetFullPath(argsList[2]) : Directory.GetCurrentDirectory();
        var mi = argsList.IndexOf("--model");
        var model = mi >= 0 && mi + 1 < argsList.Count ? argsList[mi + 1] : "spindle-qwen3-4b";
        IModelGateway? gw = argsList.Contains("--no-model") ? null
            : new OllamaGateway(model: model);
        return await TestGenSelfTest.EvalAsync(ws, gw, model, CancellationToken.None);
    }
    Console.WriteLine("Usage: spindle testgen selftest | testgen eval [workspace-root] [--model <name>] [--no-model]");
    return 2;
}

// Phase 4i implement station self-test + golden eval.
if (argsList[0] == "implement")
{
    if (argsList.Count < 2) { Console.WriteLine("Usage: spindle implement selftest | implement eval [workspace-root] [--model <name>] [--no-model]"); return 2; }
    if (argsList[1] == "selftest") return ImplementSelfTest.Run();
    if (argsList[1] == "eval")
    {
        var ws = argsList.Count > 2 && !argsList[2].StartsWith("--")
            ? Path.GetFullPath(argsList[2]) : Directory.GetCurrentDirectory();
        var mi = argsList.IndexOf("--model");
        var model = mi >= 0 && mi + 1 < argsList.Count ? argsList[mi + 1] : "spindle-qwen3-4b";
        IModelGateway? gw = argsList.Contains("--no-model") ? null
            : new OllamaGateway(model: model);
        return await ImplementSelfTest.EvalAsync(ws, gw, model, CancellationToken.None);
    }
    Console.WriteLine("Usage: spindle implement selftest | implement eval [workspace-root] [--model <name>] [--no-model]");
    return 2;
}

// Phase 4h spec station self-test + golden eval.
if (argsList[0] == "spec")
{
    if (argsList.Count < 2) { Console.WriteLine("Usage: spindle spec selftest | spec eval [workspace-root] [--model <name>] [--no-model]"); return 2; }
    if (argsList[1] == "selftest") return SpecSelfTest.Run();
    if (argsList[1] == "eval")
    {
        var ws = argsList.Count > 2 && !argsList[2].StartsWith("--")
            ? Path.GetFullPath(argsList[2]) : Directory.GetCurrentDirectory();
        var mi = argsList.IndexOf("--model");
        var model = mi >= 0 && mi + 1 < argsList.Count ? argsList[mi + 1] : "spindle-qwen3-4b";
        IModelGateway? gw = argsList.Contains("--no-model") ? null
            : new OllamaGateway(model: model);
        return await SpecSelfTest.EvalAsync(ws, gw, model, CancellationToken.None);
    }
    Console.WriteLine("Usage: spindle spec selftest | spec eval [workspace-root] [--model <name>] [--no-model]");
    return 2;
}

// Phase 4g triage station self-test + golden eval.
if (argsList[0] == "triage")
{
    if (argsList.Count < 2) { Console.WriteLine("Usage: spindle triage selftest | triage eval [workspace-root] [--model <name>] [--no-model]"); return 2; }
    if (argsList[1] == "selftest") return TriageSelfTest.Run();
    if (argsList[1] == "eval")
    {
        var ws = argsList.Count > 2 && !argsList[2].StartsWith("--")
            ? Path.GetFullPath(argsList[2]) : Directory.GetCurrentDirectory();
        var mi = argsList.IndexOf("--model");
        var model = mi >= 0 && mi + 1 < argsList.Count ? argsList[mi + 1] : "spindle-qwen3-4b";
        IModelGateway? gw = argsList.Contains("--no-model") ? null
            : new OllamaGateway(model: model);
        return await TriageSelfTest.EvalAsync(ws, gw, model, CancellationToken.None);
    }
    Console.WriteLine("Usage: spindle triage selftest | triage eval [workspace-root] [--model <name>] [--no-model]");
    return 2;
}

// Phase 4f GitHub Issues intake: labelled issues -> ticket work-orders.
// Dry-run by default (prints would-create/update, writes nothing, sends
// nothing beyond the read). --apply imports, syncs the spindle:needs-me
// label, and posts an evidence comment on creates. Never closes issues.
if (argsList[0] == "intake")
{
    var jsonOut = argsList.Contains("--json");
    string Opt(string name, string fallback)
    {
        var i = argsList.IndexOf(name);
        return i >= 0 && i + 1 < argsList.Count ? argsList[i + 1] : fallback;
    }
    if (argsList.Count < 2) { Console.WriteLine("Usage: spindle intake github <owner/repo> [--apply] | intake list | intake selftest"); return 2; }
    var sub = argsList[1];
    if (sub == "selftest") return IntakeSelfTest.Run();
    var workspace = Path.GetFullPath(Opt("--workspace", "."));
    var store = new TicketStore(workspace);
    if (sub == "list")
    {
        var imported = store.List().Where(t => t.SourceProvider is not null).ToList();
        Console.WriteLine(jsonOut
            ? JsonSerializer.Serialize(imported.Select(t => new
              { t.Id, t.SourceProvider, t.SourceId, t.SourceUrl, t.Goal,
                next = t.NextStation()?.Station }), TicketStore.JsonOptions)
            : imported.Count == 0
                ? "No imported tickets. Dry-run intake: spindle intake github <owner/repo>"
                : string.Join("\n", imported.Select(t =>
                    $"{t.SourceId}  ->  {t.Id}  next={t.NextStation()?.Station ?? "done"}  {t.Goal}")));
        return 0;
    }
    if (sub != "github" || argsList.Count < 3)
    { Console.WriteLine("Usage: spindle intake github <owner/repo> [--label spindle] [--assignee <login>] [--apply]"); return 2; }
    var parts = argsList[2].Split('/', 2);
    if (parts.Length != 2) { Console.WriteLine("GitHub address must be <owner/repo>"); return 2; }
    var provider = new GitHubIssuesProvider(parts[0], parts[1],
        Opt("--token-env", GitHubIssuesProvider.DefaultTokenEnvVar));
    var apply = argsList.Contains("--apply");
    try
    {
        var issues = await provider.ListIssuesAsync(
            Opt("--label", GitHubIssuesProvider.IntakeLabel),
            Opt("--assignee", "") is { Length: > 0 } a ? a : null,
            Opt("--state", "open"), CancellationToken.None);
        if (!apply)
        {
            var plan = IntakeImporter.Plan(store, parts[0], parts[1], issues);
            Console.WriteLine(jsonOut
                ? JsonSerializer.Serialize(plan.Select(x => new
                  { issue = x.Issue.Number, x.Action, x.TicketId,
                    risk = x.Risk.ToString(), x.AcceptanceChecks, x.EntryStation }),
                    TicketStore.JsonOptions)
                : plan.Count == 0
                    ? $"No open issues labelled '{Opt("--label", GitHubIssuesProvider.IntakeLabel)}' in {argsList[2]}. Label an issue to assign it to the factory."
                    : string.Join("\n", plan.Select(x =>
                        $"  would-{x.Action,-9} #{x.Issue.Number} [{x.Risk}] entry={x.EntryStation} " +
                        $"checks={x.AcceptanceChecks}  {x.Issue.Title}")) +
                      "\nDRY RUN: nothing written, nothing sent. Re-run with --apply to import.");
            return 0;
        }
        if (!provider.HasToken)
        {
            Console.WriteLine($"--apply needs a token in {GitHubIssuesProvider.DefaultTokenEnvVar} " +
                "(label sync + evidence comment are writes). Nothing imported. " +
                "Set it in this shell only; dry-run works without it on public repos.");
            return 2;
        }
        var applied = IntakeImporter.Apply(store, parts[0], parts[1], issues);
        foreach (var item in applied)
        {
            await provider.SetFactoryLabelAsync(item.Issue.Number, "spindle:needs-me",
                CancellationToken.None);
            if (item.Action == "create")
                await provider.PostCommentAsync(item.Issue.Number,
                    $"SpindleHarness intake: imported as ticket `{item.TicketId}` " +
                    $"(risk {item.Risk}, entry triage, {item.AcceptanceChecks} acceptance check(s)). " +
                    "Factory state syncs via spindle:* labels; this issue stays open — " +
                    "closing it remains a human decision.",
                    CancellationToken.None);
            Console.WriteLine($"  {item.Action,-9} #{item.Issue.Number} -> {item.TicketId}  {item.Issue.Title}");
        }
        Console.WriteLine(applied.Count == 0
            ? "Nothing to import."
            : $"Imported {applied.Count(x => x.Action == "create")} new, " +
              $"{applied.Count(x => x.Action == "update")} updated, " +
              $"{applied.Count(x => x.Action == "unchanged")} unchanged. " +
              "See Work > Needs me in the UI (spindle ui . 5080).");
        return 0;
    }
    catch (RepositoryProviderException ex)
    {
        Console.WriteLine($"[{ex.Kind}] {ex.Message}");
        return 1;
    }
}

// Phase 4d Work queue UI: API + view over durable tickets. Self-test runs
// the queue logic over a temp store plus static UI contract checks.
if (argsList[0] == "work")
{
    if (argsList.Count >= 2 && argsList[1] == "selftest")
        return WorkQueueSelfTest.Run(argsList.Count > 2 ? Path.GetFullPath(argsList[2]) : Directory.GetCurrentDirectory());
    Console.WriteLine("Usage: spindle work selftest [workspace-root]");
    return 2;
}

// Phase 4c repository providers: GitHub + Azure DevOps + Local behind
// one contract. Draft-PR-only; pr-draft is a dry run until the human
// confirms the exact head SHA prefix (hash-bound approval).
if (argsList[0] == "repo")
{
    var jsonOut = argsList.Contains("--json");
    string Opt(string name, string fallback)
    {
        var i = argsList.IndexOf(name);
        return i >= 0 && i + 1 < argsList.Count ? argsList[i + 1] : fallback;
    }
    if (argsList.Count < 2) { Console.WriteLine("Usage: spindle repo probe|checks|pr-draft|selftest ..."); return 2; }
    var sub = argsList[1];
    if (sub == "selftest") return RepositorySelfTest.Run();
    if (argsList.Count < 3) { Console.WriteLine("Missing <owner/repo> (azuredevops: <org/project/repo>, local: <path>)"); return 2; }
    var address = argsList[2];
    var providerName = Opt("--provider", "github").ToLowerInvariant();
    IRepositoryProvider provider;
    string owner, repoName;
    switch (providerName)
    {
        case "github":
        {
            var parts = address.Split('/', 2);
            if (parts.Length != 2) { Console.WriteLine("GitHub address must be <owner/repo>"); return 2; }
            (owner, repoName) = (parts[0], parts[1]);
            provider = new GitHubRepositoryProvider(Opt("--token-env", GitHubRepositoryProvider.DefaultTokenEnvVar));
            break;
        }
        case "azuredevops":
        case "azure":
        case "vso":
        {
            var parts = address.Split('/', 3);
            if (parts.Length != 3) { Console.WriteLine("Azure DevOps address must be <org/project/repo>"); return 2; }
            owner = parts[0]; repoName = parts[2];
            provider = new AzureDevOpsRepositoryProvider(parts[0], parts[1],
                Opt("--token-env", AzureDevOpsRepositoryProvider.DefaultTokenEnvVar),
                argsList.Contains("--entra") ? AzureAuthMode.EntraBearer : AzureAuthMode.PatBasic);
            break;
        }
        case "local":
            owner = "local"; repoName = Path.GetFileName(Path.GetFullPath(address).TrimEnd(Path.DirectorySeparatorChar));
            provider = new LocalRepositoryProvider(address);
            break;
        default:
            Console.WriteLine($"Unknown provider: {providerName} (github|azuredevops|local)");
            return 2;
    }
    try
    {
        switch (sub)
        {
            case "probe":
            {
                var (caps, repo) = await provider.ProbeAsync(owner, repoName, CancellationToken.None);
                Console.WriteLine(jsonOut
                    ? JsonSerializer.Serialize(new { caps, repo }, TicketStore.JsonOptions)
                    : $"{caps.Provider}: {repo.Owner}/{repo.Name} default={repo.DefaultBranch} private={repo.IsPrivate}\n" +
                      $"  draftPR={caps.DraftPullRequests} checkRuns={caps.CheckRuns} statuses={caps.CommitStatuses} " +
                      $"evidenceComments={caps.EvidenceComments} branchCreate={caps.BranchCreation}\n  {caps.Notes}" +
                      (repo.HtmlUrl is null ? "" : $"\n  {repo.HtmlUrl}"));
                return 0;
            }
            case "checks":
            {
                if (argsList.Count < 4) { Console.WriteLine("Missing <sha>"); return 2; }
                var checks = await provider.ListChecksAsync(owner, repoName, argsList[3], CancellationToken.None);
                Console.WriteLine(jsonOut
                    ? JsonSerializer.Serialize(checks, TicketStore.JsonOptions)
                    : checks.Count == 0
                        ? "No CI evidence for this SHA (not green — no checks reported)."
                        : string.Join("\n", checks.Select(c =>
                            $"  {c.Name,-30} {c.Status} {c.Conclusion ?? ""}")));
                return 0;
            }
            case "pr-draft":
            {
                var head = Opt("--head", "");
                var baseRef = Opt("--base", "main");
                var title = Opt("--title", "");
                if (head.Length == 0 || title.Length == 0)
                { Console.WriteLine("pr-draft needs --head <branch> --title <title>"); return 2; }
                var bodyFile = Opt("--body-file", "");
                var body = bodyFile.Length > 0 ? File.ReadAllText(bodyFile) : Opt("--body", "");
                var headSha = Opt("--head-sha", "");
                var confirm = Opt("--confirm", "");
                // Dry run first, always: exact payload, nothing sent.
                Console.WriteLine(DraftPrGuard.BuildPayloadJson(owner, repoName, head, baseRef, title, body));
                if (confirm.Length == 0)
                {
                    Console.WriteLine("DRY RUN: nothing sent. Re-run with --head-sha <sha> --confirm <sha-prefix> to create the draft PR.");
                    return 0;
                }
                if (headSha.Length == 0)
                { Console.WriteLine("--confirm requires --head-sha <full sha> (git rev-parse HEAD). Nothing sent."); return 2; }
                DraftPrGuard.ValidateConfirm(headSha, confirm);
                // Bind confirm to the remote branch, not just the
                // caller-supplied SHA: if the branch moved since the
                // dry run, refuse before creating anything.
                var remoteHead = await provider.GetBranchAsync(owner, repoName, head, CancellationToken.None);
                if (!string.Equals(remoteHead.Sha, headSha, StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"Remote head of '{head}' is {remoteHead.Sha}, not confirmed {headSha}. Branch moved since dry run; nothing sent. Re-run dry run and confirm the new SHA.");
                    return 2;
                }
                PullRequestInfo pr;
                if (provider is AzureDevOpsRepositoryProvider az)
                {
                    var workItems = Opt("--work-items", "")
                        .Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(x => int.Parse(x.Trim())).ToList();
                    pr = await az.CreateDraftPullRequestAsync(owner, repoName, head, baseRef, title, body, workItems, CancellationToken.None);
                }
                else
                {
                    pr = await provider.CreateDraftPullRequestAsync(owner, repoName, head, baseRef, title, body, CancellationToken.None);
                }
                Console.WriteLine(jsonOut
                    ? JsonSerializer.Serialize(pr, TicketStore.JsonOptions)
                    : $"Draft PR #{pr.Number} created: {pr.HeadRef} -> {pr.BaseRef} draft={pr.Draft}\n  {pr.HtmlUrl}");
                return 0;
            }
            default:
                Console.WriteLine($"Unknown repo command: {sub}");
                return 2;
        }
    }
    catch (RepositoryProviderException ex)
    {
        Console.WriteLine($"[{ex.Kind}] {ex.Message}");
        return 1;
    }
}

// Phase 4b station catalog + readiness station: deterministic, no model.
if (argsList[0] == "station")
{
    var jsonOut = argsList.Contains("--json");
    var sub = argsList.Count > 1 ? argsList[1] : "list";
    if (sub == "list")
    {
        Console.WriteLine(jsonOut
            ? JsonSerializer.Serialize(StationCatalog.All, TicketStore.JsonOptions)
            : string.Join("\n", StationCatalog.All.Select(s =>
                $"{s.Id,-22} [{s.Group}] {s.Status}" +
                (s.MeasuredScore is null ? "" : $" — {s.MeasuredScore}"))));
        return 0;
    }
    if (sub == "show" && argsList.Count > 2)
    {
        var s = StationCatalog.Find(argsList[2]);
        if (s is null) { Console.WriteLine($"Unknown station: {argsList[2]}"); return 1; }
        Console.WriteLine(jsonOut
            ? JsonSerializer.Serialize(s, TicketStore.JsonOptions)
            : $"{s.Name} ({s.Id}) [{s.Group}] {s.Status}\nPurpose: {s.Purpose}\n" +
              $"Input: {s.InputContract}\nOutput: {s.OutputContract}\nVerifier: {s.DeterministicVerifier}\n" +
              $"Entry: {s.EntryCriteria}\nExit: {s.ExitCriteria}\nEval: {s.EvalSuite}\nGate: {s.Gate}\n" +
              $"Autonomy: {s.Autonomy}\nReview: {s.ReviewPolicy}\nRouting: {s.RoutingDefault}" +
              (s.MeasuredScore is null ? "" : $"\nMeasured: {s.MeasuredScore}"));
        return 0;
    }
    Console.WriteLine("Usage: spindle station list|show <station-id> [--json]");
    return 2;
}
if (argsList[0] == "readiness")
{
    if (argsList.Count > 1 && argsList[1] == "selftest")
        return ReadinessSelfTest.Run();
    var jsonOut = argsList.Contains("--json");
    var path = argsList.Count > 1 ? argsList[1] : ".";
    var report = ReadinessStation.Scan(path);
    Console.WriteLine(jsonOut
        ? JsonSerializer.Serialize(report, TicketStore.JsonOptions)
        : $"Readiness {report.OverallScore}/100  {report.RepoPath}\n" +
          string.Join("\n", report.Categories.Select(c => $"  {c.Category,-20} {c.Score,3}  {c.Evidence}")) +
          (report.Gaps.Count == 0 ? "\nNo gaps." :
           "\nGaps (severity-sorted):\n" + string.Join("\n", report.Gaps.Select(g =>
               $"  [{g.Severity}] {g.Category}: {g.Finding} ({g.Evidence})\n      fix: {g.Fix}"))));
    return 0;
}

// Phase 4a ticket work-orders: local provider, no model required.
if (argsList[0] == "ticket")
{
    var jsonOut = argsList.Contains("--json");
    string Opt(string name, string fallback)
    {
        var i = argsList.IndexOf(name);
        return i >= 0 && i + 1 < argsList.Count ? argsList[i + 1] : fallback;
    }
    void Emit(object value, string human)
    {
        Console.WriteLine(jsonOut
            ? JsonSerializer.Serialize(value, TicketStore.JsonOptions)
            : human);
    }
    if (argsList.Count < 2) { Console.WriteLine("Usage: spindle ticket create|list|show|assess|resume|selftest ..."); return 2; }
    var sub = argsList[1];
    if (sub == "selftest")
    {
        var ws = argsList.Count > 2 ? Path.GetFullPath(argsList[2]) : Directory.GetCurrentDirectory();
        return TicketSelfTest.Run(ws, Console.Out) ? 0 : 1;
    }
    if (argsList.Count < 3) { Console.WriteLine("Missing <workspace-root>"); return 2; }
    var workspace = Path.GetFullPath(argsList[2]);
    var store = new TicketStore(workspace);
    switch (sub)
    {
        case "create":
        {
            var goal = string.Join(" ", argsList.Skip(3)
                .TakeWhile(a => a is not ("--risk" or "--json")));
            if (goal.Length == 0) { Console.WriteLine("Missing <goal>"); return 2; }
            var risk = Enum.TryParse<RiskTier>(Opt("--risk", "medium"), ignoreCase: true, out var r)
                ? r : RiskTier.Medium;
            var ticket = TicketWorkOrder.Create(goal, risk);
            store.Save(ticket);
            Emit(ticket, $"Created {ticket.Id}  [{ticket.RiskTier}]  {ticket.Goal}\n" +
                         $"Plan: {string.Join(" -> ", ticket.StationPlan.Select(s => s.Station))}");
            return 0;
        }
        case "list":
        {
            var tickets = store.List();
            Emit(tickets, tickets.Count == 0
                ? "No tickets. Create one: spindle ticket create <workspace> \"<goal>\""
                : string.Join("\n", tickets.Select(t =>
                    $"{t.Id}  [{t.RiskTier}]  next={t.NextStation()?.Station ?? "done"}  {t.Goal}")));
            return 0;
        }
        case "show":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            var ticket = store.Load(argsList[3]);
            if (ticket is null) { Console.WriteLine($"Ticket not found: {argsList[3]}"); return 1; }
            Emit(ticket, $"{ticket.Id}  [{ticket.RiskTier}]  entry={ticket.EntryPoint ?? "(not assessed)"}\n" +
                         $"Goal: {ticket.Goal}\n" +
                         string.Join("\n", ticket.StationPlan.Select(s =>
                             $"  {s.Station,-20} {s.State}" +
                             (s.Evidence.Count > 0 ? $"  evidence: {string.Join("; ", s.Evidence)}" : ""))) +
                         $"\nBudget: tokens={ticket.Budget.Tokens} cost=${ticket.Budget.CostUsd} calls={ticket.Budget.ModelCalls}");
            return 0;
        }
        case "assess":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            var ticket = store.Load(argsList[3]);
            if (ticket is null) { Console.WriteLine($"Ticket not found: {argsList[3]}"); return 1; }
            var state = new ArtifactState
            {
                HasBranchDiff = argsList.Contains("--branch-diff"),
                DiffHash = Opt("--diff-hash", "local-diff"),
                HasApprovedSpec = argsList.Contains("--approved-spec"),
                SpecHash = Opt("--spec-hash", "local-spec"),
                CiGreen = argsList.Contains("--ci-green"),
                CiCommitHash = Opt("--ci-hash", Opt("--diff-hash", "local-diff")),
                HasSecurityScan = argsList.Contains("--security-scan"),
                SecurityScanHash = Opt("--diff-hash", "local-diff"),
                NonTrivialScope = !argsList.Contains("--trivial"),
            };
            var result = EntryAssessment.Assess(ticket, state);
            var applied = false;
            if (argsList.Contains("--apply"))
            {
                EntryAssessment.Apply(ticket, result, actor: "human");
                store.Save(ticket);
                applied = true;
            }
            Emit(new { result.EntryStation, result.Skips, result.BlockedSkips,
                       result.Rationale, result.MayAutoApply, applied },
                $"Proposed entry: {result.EntryStation}  ({result.Rationale})\n" +
                string.Join("\n", result.Skips.Select(s => $"  skipped-verified {s.Station}: {s.Evidence}")) +
                (result.BlockedSkips.Count > 0 ? "\n" + string.Join("\n",
                    result.BlockedSkips.Select(b => $"  skip BLOCKED {b.Station}: {b.Reason}")) : "") +
                (applied ? "\nApplied to ticket." : "\nNot applied. Re-run with --apply to confirm."));
            return 0;
        }
        case "triage":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            var model = Opt("--model", "spindle-qwen3-4b");
            IModelGateway? gw = argsList.Contains("--no-model") ? null
                : new OllamaGateway(model: model);
            try
            {
                var r = await TriageStation.RunAsync(workspace, argsList[3], gw, model,
                    dryRun: argsList.Contains("--dry-run"),
                    force: argsList.Contains("--force"), CancellationToken.None);
                Emit(r,
                    $"Triage {r.TicketId}: category={r.Category} risk={r.RiskFinal} " +
                    $"(suggested {r.RiskSuggested}) route={r.Route} " +
                    $"confidence={r.Confidence:F2} via {r.Model}\n" +
                    $"Rationale: {r.Rationale}\n" +
                    string.Join("\n", r.Evidence.Select(e => $"  evidence: {e}")) +
                    (r.Questions.Count > 0
                        ? "\nQuestions (Needs me):\n" +
                          string.Join("\n", r.Questions.Select(q => $"  ? {q}")) : "") +
                    (r.Applied
                        ? $"\nApplied: triage Completed, next={r.NextStation ?? "done"}, packet={r.HandoffPacketRef}"
                        : "\nDry run / already triaged: ticket unchanged."));
                return 0;
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }
        }
        case "spec":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            var model = Opt("--model", "spindle-qwen3-4b");
            IModelGateway? gw = argsList.Contains("--no-model") ? null
                : new OllamaGateway(model: model);
            try
            {
                var r = await SpecStation.RunAsync(workspace, argsList[3], gw, model,
                    dryRun: argsList.Contains("--dry-run"),
                    force: argsList.Contains("--force"), CancellationToken.None);
                Emit(r,
                    $"Spec {r.TicketId}: {r.Status} via {r.Model}\n" +
                    $"Chosen: {r.ChosenOption} (options {r.Options}) coverage " +
                    $"{r.ChecksCovered}/{r.ChecksTotal} executable {r.ExecutableRatio:P0}\n" +
                    string.Join("\n", r.Evidence.Select(e => $"  evidence: {e}")) +
                    (r.OpenQuestions.Count > 0
                        ? "\nOpen questions (blocking):\n" +
                          string.Join("\n", r.OpenQuestions.Select(q => $"  ? {q}")) : "") +
                    (r.Applied
                        ? $"\nDraft: {r.SpecRef} hash {r.SpecHash[..12]}\n" +
                          $"Approve plan: spindle ticket spec-approve . {r.TicketId} --confirm {r.SpecHash[..12]}"
                        : "\nDry run: nothing written."));
                return r.Status == "validation-failed" ? 1 : 0;
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }
        }
        case "spec-approve":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            try
            {
                var r = SpecStation.Approve(workspace, argsList[3],
                    Opt("--confirm", ""));
                Emit(r, $"Plan approved: {r.TicketId} spec hash {r.SpecHash[..12]} " +
                        $"(exact-hash bound), next={r.NextStation ?? "done"}");
                return 0;
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }
        }
        case "spec-sendback":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            try
            {
                var r = SpecStation.SendBack(workspace, argsList[3],
                    Opt("--reason", "sent back for revision"));
                Emit(r, $"Spec sent back: {r.TicketId}, packet superseded, " +
                        $"approval invalidated, next={r.NextStation ?? "done"}. " +
                        "Redraft: spindle ticket spec . " + r.TicketId + " --force");
                return 0;
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }
        }
        case "implement":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            var model = Opt("--model", "spindle-qwen3-4b");
            IModelGateway? gw = argsList.Contains("--no-model") ? null
                : new OllamaGateway(model: model);
            var maxIters = int.TryParse(Opt("--max-iters", "3"), out var mi2) ? mi2 : 3;
            try
            {
                var r = await ImplementStation.RunAsync(workspace, argsList[3], gw, model,
                    dryRun: argsList.Contains("--dry-run"),
                    maxIters: maxIters, CancellationToken.None,
                    force: argsList.Contains("--force"));
                Emit(r,
                    $"Implement {r.TicketId}: {r.Status} via {r.Model} " +
                    $"(spec hash {r.SpecHash[..12]}, branch {r.Branch})\n" +
                    string.Join("\n", r.Evidence.Select(e => $"  evidence: {e}")) +
                    (r.ChangedFiles.Count > 0
                        ? $"\nDiff: {r.ChangedFiles.Count} file(s) +{r.Insertions}/-{r.Deletions} " +
                          $"[{string.Join(", ", r.ChangedFiles)}] patch={r.PatchRef} sandbox={r.SandboxRef}"
                        : "") +
                    (r.Status is "completed" or "completed-manual-checks"
                        ? $"\nApplied in sandbox only (working tree untouched): implement Completed, next={r.NextStation ?? "done"}, packet={r.HandoffPacketRef}"
                        : r.Status == "dry-run-plan"
                            ? "\nDry run: plan only, nothing written."
                            : $"\nNot completed ({r.Status}); sandbox kept for inspection, resumable."));
                return r.Status is "completed" or "completed-manual-checks" or "dry-run-plan" or "already-completed" ? 0 : 1;
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }
        }
        case "testgen":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            var model = Opt("--model", "spindle-qwen3-4b");
            IModelGateway? gw = argsList.Contains("--no-model") ? null
                : new OllamaGateway(model: model);
            var maxIters = int.TryParse(Opt("--max-iters", "3"), out var mi3) ? mi3 : 3;
            try
            {
                var r = await TestGenStation.RunAsync(workspace, argsList[3], gw, model,
                    dryRun: argsList.Contains("--dry-run"),
                    maxIters: maxIters, CancellationToken.None,
                    force: argsList.Contains("--force"));
                Emit(r,
                    $"TestGen {r.TicketId}: {r.Status} via {r.Model} " +
                    $"(mutation {r.Mutation}, {r.TestMethods} methods, {r.Assertions} assertions)\n" +
                    string.Join("\n", r.Evidence.Select(e => $"  evidence: {e}")) +
                    (r.ChangedFiles.Count > 0
                        ? $"\nDiff: {r.ChangedFiles.Count} file(s) +{r.Insertions}/-{r.Deletions} " +
                          $"[{string.Join(", ", r.ChangedFiles)}] patch={r.TestPatchRef} sandbox={r.SandboxRef}"
                        : "") +
                    (r.Status == "completed"
                        ? $"\nSandbox only (working tree untouched): checks Pass [{string.Join(", ", r.PassedChecks)}], next={r.NextStation ?? "done"}, packet={r.HandoffPacketRef}"
                        : r.Status == "dry-run-plan"
                            ? "\nDry run: plan only, nothing written."
                            : $"\nNot completed ({r.Status}); checks stay Manual, sandbox kept, resumable."));
                return r.Status is "completed" or "dry-run-plan" or "already-completed" ? 0 : 1;
            }
            catch (InvalidOperationException ex)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }
        }
        case "resume":
        {
            if (argsList.Count < 4) { Console.WriteLine("Missing <ticket-id>"); return 2; }
            var report = store.Resume(argsList[3]);
            Emit(report,
                $"Resume {report.TicketId}: next={report.NextStation ?? "done"}" +
                (report.InterruptedMidStation ? " (interrupted mid-station, re-enter idempotently)" : "") +
                $"\nCompleted (verified, not repeated): {string.Join(", ", report.Completed)}" +
                $"\nSkipped-verified: {string.Join(", ", report.SkippedVerified)}" +
                $"\nBudget spent (cumulative): tokens={report.Budget.Tokens} cost=${report.Budget.CostUsd} calls={report.Budget.ModelCalls}");
            return 0;
        }
        default:
            Console.WriteLine($"Unknown ticket command: {sub}");
            return 2;
    }
}

var modelIdx = argsList.IndexOf("--model");
var modelName = modelIdx >= 0 && modelIdx + 1 < argsList.Count ? argsList[modelIdx + 1] : "qwen3:4b";
if (argsList[0] == "mcp-server")
{
    await McpServer.RunAsync(Path.GetFullPath(argsList[1]), CancellationToken.None);
    return 0;
}
if (argsList[0] is "mcp-list" or "mcp-call")
{
    var cmdStart = argsList[0] == "mcp-list" ? 1 : 3;
    if (argsList.Count <= cmdStart) { Console.WriteLine("Missing server command"); return 2; }
    using var client = new McpClient(argsList[cmdStart], string.Join(" ", argsList.Skip(cmdStart + 1)));
    await client.InitializeAsync(CancellationToken.None);
    var result = argsList[0] == "mcp-list"
        ? await client.RequestAsync("tools/list", null, CancellationToken.None)
        : await client.RequestAsync("tools/call", new
          {
              name = argsList[1],
              arguments = JsonDocument.Parse(argsList[2]).RootElement.Clone(),
          }, CancellationToken.None);
    Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
var gateway = new OllamaGateway(model: modelName);
if (argsList[0] is "rag-index" or "rag-query")
{
    var workspace = Path.GetFullPath(argsList[1]);
    var store = new MemoryStore(Path.Combine(workspace, ".spindle", "memory-index.json"));
    if (argsList[0] == "rag-index")
    {
        var n = await store.IndexDirectoryAsync(workspace, CancellationToken.None);
        Console.WriteLine($"Indexed {n} chunks from *.md under {workspace}");
    }
    else
    {
        var query = string.Join(" ", argsList.Skip(2));
        foreach (var hit in await store.SearchAsync(query, 5, CancellationToken.None))
            Console.WriteLine($"[{hit.Score:F3}] {hit.Source}\n{hit.Text[..Math.Min(300, hit.Text.Length)]}\n---");
    }
    return 0;
}
if (argsList[0] == "ui")
{
    var workspace = Path.GetFullPath(argsList[1]);
    var port = argsList.Count > 2 && int.TryParse(argsList[2], out var p) ? p : 5080;
    var store = new MemoryStore(Path.Combine(workspace, ".spindle", "memory-index.json"));
    await UiServer.RunAsync(workspace, port, new UiServer.Handlers(
        RunAgent: async task =>
        {
            var selfDll = System.Reflection.Assembly.GetExecutingAssembly().Location;
            using var mcp = new McpClient("dotnet", $"\"{selfDll}\" mcp-server \"{workspace}\"");
            var tracePath = Path.Combine(workspace, ".spindle", $"agent-trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");
            var loop = new AgentLoop(HarnessConfig.Load(workspace).BuildGateway(), mcp, new TraceWriter(tracePath), new Budget { MaxModelCalls = 10 });
            var r = await loop.RunAsync(task, CancellationToken.None);
            return $"[{r.FinalState}] steps={r.Steps}\n{r.Answer}\nTrace: {Path.GetFileName(tracePath)}";
        },
        RagSearch: async query => new
        {
            hits = (await store.SearchAsync(query, 5, CancellationToken.None))
                .Select(h => new { source = h.Source, text = h.Text, score = h.Score }).ToArray(),
        },
        RagIndex: () => store.IndexDirectoryAsync(workspace, CancellationToken.None)),
        CancellationToken.None);
    return 0;
}
if (argsList[0] == "agent")
{
    var workspace = Path.GetFullPath(argsList[1]);
    var task = string.Join(" ", argsList.Skip(2).TakeWhile(a => a != "--model"));
    var selfDll = System.Reflection.Assembly.GetExecutingAssembly().Location;
    using var mcp = new McpClient("dotnet", $"\"{selfDll}\" mcp-server \"{workspace}\"");
    var tracePath = Path.Combine(workspace, ".spindle", $"agent-trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");
    var loop = new AgentLoop(HarnessConfig.Load(workspace).BuildGateway(), mcp, new TraceWriter(tracePath), new Budget { MaxModelCalls = 10 });
    var result = await loop.RunAsync(task, CancellationToken.None);
    Console.WriteLine($"[{result.FinalState}] steps={result.Steps}");
    Console.WriteLine(result.Answer);
    Console.Error.WriteLine($"Trace: {tracePath}");
    return result.FinalState == RunState.Completed ? 0 : 1;
}

if (argsList[0] == "review")
{
    var file = Path.GetFullPath(argsList[1]);
    var tracePath = Path.Combine(Path.GetDirectoryName(file)!, ".spindle", $"review-trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");
    var station = new CodeReviewStation(gateway, new TraceWriter(tracePath), new Budget { MaxOutputTokensPerCall = 2048 });
    var result = await station.RunAsync(file, CancellationToken.None);
    if (argsList.Contains("--json"))
    {
        Console.WriteLine(JsonSerializer.Serialize(new { state = result.FinalState.ToString(), findings = result.Findings },
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
    else
    {
        foreach (var f in result.Findings)
            Console.WriteLine($"[{f.Severity.ToUpperInvariant()}] ({f.Category}) {f.Title}\n  evidence: {f.Evidence}\n  fix: {f.Fix}\n  test: {f.Test}");
        Console.WriteLine($"[{result.FinalState}] {result.Detail}");
    }
    Console.Error.WriteLine($"Trace: {tracePath}");
    return result.FinalState == RunState.Completed ? 0 : 1;
}

var taskDir = Path.GetFullPath(argsList[1]);
var autoApprove = argsList.Contains("--yes");
var repairTrace = Path.Combine(taskDir, ".spindle", $"trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");
var repair = new BuildBreakStation(gateway, Policy.GoldenTaskDefault(), new TraceWriter(repairTrace), new Budget());
var repairResult = await repair.RunAsync(taskDir, (hash, patched) =>
{
    Console.WriteLine($"--- Proposed Program.cs (action hash {hash[..12]}…) ---");
    Console.WriteLine(patched);
    if (autoApprove) { Console.WriteLine("[auto-approved: eval mode]"); return Task.FromResult(true); }
    Console.Write("Approve this exact patch? [y/N] ");
    return Task.FromResult(Console.ReadLine()?.Trim().Equals("y", StringComparison.OrdinalIgnoreCase) == true);
}, CancellationToken.None);
Console.WriteLine($"[{repairResult.FinalState}] {repairResult.Detail} (model calls: {repairResult.ModelCalls})");
Console.WriteLine($"Trace: {repairTrace}");
return repairResult.FinalState == RunState.Completed ? 0 : 1;
