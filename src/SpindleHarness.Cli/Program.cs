using System.Text.Json;
using SpindleHarness.Core;

// spindle repair <task-dir> [--yes] [--model qwen3:4b]
// spindle review <file.cs> [--json] [--model qwen3:4b]
var argsList = args.ToList();
if (argsList.Count < 2 || argsList[0] is not ("repair" or "review" or "mcp-server" or "mcp-list" or "mcp-call" or "agent"))
{
    Console.WriteLine("Usage: spindle repair <task-dir> [--yes] [--model <name>]");
    Console.WriteLine("       spindle review <file.cs> [--json] [--model <name>]");
    Console.WriteLine("       spindle mcp-server <workspace-root>");
    Console.WriteLine("       spindle mcp-list <server-command...>");
    Console.WriteLine("       spindle mcp-call <tool> <json-args> <server-command...>");
    Console.WriteLine("       spindle agent <workspace-root> \"<task>\" [--model <name>]");
    return 2;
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
if (argsList[0] == "agent")
{
    var workspace = Path.GetFullPath(argsList[1]);
    var task = string.Join(" ", argsList.Skip(2).TakeWhile(a => a != "--model"));
    var selfDll = System.Reflection.Assembly.GetExecutingAssembly().Location;
    using var mcp = new McpClient("dotnet", $"\"{selfDll}\" mcp-server \"{workspace}\"");
    var tracePath = Path.Combine(workspace, ".spindle", $"agent-trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");
    var loop = new AgentLoop(gateway, mcp, new TraceWriter(tracePath), new Budget { MaxModelCalls = 10 });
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
