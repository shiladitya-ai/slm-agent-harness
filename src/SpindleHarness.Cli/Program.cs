using SpindleHarness.Core;

// spindle repair <task-dir> [--yes] [--model qwen3:4b]
// --yes auto-approves (eval mode); otherwise hash-bound approval is interactive.
var argsList = args.ToList();
if (argsList.Count < 2 || argsList[0] != "repair")
{
    Console.WriteLine("Usage: spindle repair <task-dir> [--yes] [--model <name>]");
    return 2;
}
var taskDir = Path.GetFullPath(argsList[1]);
var autoApprove = argsList.Contains("--yes");
var modelIdx = argsList.IndexOf("--model");
var modelName = modelIdx >= 0 && modelIdx + 1 < argsList.Count ? argsList[modelIdx + 1] : "qwen3:4b";

var tracePath = Path.Combine(taskDir, ".spindle", $"trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.jsonl");
var station = new BuildBreakStation(
    new OllamaGateway(model: modelName),
    Policy.GoldenTaskDefault(),
    new TraceWriter(tracePath),
    new Budget());

var result = await station.RunAsync(taskDir, (hash, patched) =>
{
    Console.WriteLine($"--- Proposed Program.cs (action hash {hash[..12]}…) ---");
    Console.WriteLine(patched);
    if (autoApprove) { Console.WriteLine("[auto-approved: eval mode]"); return Task.FromResult(true); }
    Console.Write("Approve this exact patch? [y/N] ");
    return Task.FromResult(Console.ReadLine()?.Trim().Equals("y", StringComparison.OrdinalIgnoreCase) == true);
}, CancellationToken.None);

Console.WriteLine($"[{result.FinalState}] {result.Detail} (model calls: {result.ModelCalls})");
Console.WriteLine($"Trace: {tracePath}");
return result.FinalState == RunState.Completed ? 0 : 1;
