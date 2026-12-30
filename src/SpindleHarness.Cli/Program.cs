using System.Text.Json;
using SpindleHarness.Core;

// spindle repair <task-dir> [--yes] [--model qwen3:4b]
// spindle review <file.cs> [--json] [--model qwen3:4b]
// spindle ticket create|list|show|assess|resume|selftest ... (Phase 4a)
var argsList = args.ToList();
if (argsList.Count < 1 || argsList[0] is not ("station" or "readiness" or "ticket" or "repair" or "review" or "mcp-server" or "mcp-list" or "mcp-call" or "agent" or "ui" or "rag-index" or "rag-query"))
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
    return 2;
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
