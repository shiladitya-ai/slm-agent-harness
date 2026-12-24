using System.Text.Json;

namespace SpindleHarness.Core;

public sealed record RepairProposal(string RootCause, string PatchedFileContent);
public sealed record StationResult(RunState FinalState, string Detail, int ModelCalls);

/// Station 1: build-break repair. Loop: build (observe errors) -> model
/// proposes schema-shaped patch -> policy check -> hash-bound approval ->
/// apply -> deterministic verify. Retries feed verifier output back.
public sealed class BuildBreakStation(IModelGateway model, Policy policy, TraceWriter trace, Budget budget)
{
    private const string SystemPrompt =
        "You are a build-repair station in an agent harness. Reply ONLY with the JSON object " +
        "matching the schema: root_cause in one line, and patched_file_content containing the " +
        "complete corrected file. Make the minimal change that fixes the build. No explanations.";

    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {"type":"object","properties":{
          "root_cause":{"type":"string"},
          "patched_file_content":{"type":"string"}},
         "required":["root_cause","patched_file_content"]}
        """).RootElement.Clone();

    public async Task<StationResult> RunAsync(string taskDir, Func<string, string, Task<bool>> approve, CancellationToken ct)
    {
        var state = RunState.Running;
        trace.Event("run_started", new { taskDir, policy = policy.Version });
        var programPath = Path.Combine(taskDir, "Program.cs");
        var projectPath = Path.Combine(taskDir, "GoldenTask.csproj");
        if (!policy.IsPathAllowed("Program.cs"))
            return Finish(RunState.Failed, "Program.cs not allowed by policy");

        var build = await Verifier.DotnetBuildAsync(projectPath, ct);
        trace.Event("initial_build", new { build.Success });
        if (build.Success) return Finish(RunState.Completed, "Already green; nothing to repair");

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var source = await File.ReadAllTextAsync(programPath, ct);
            var prompt = $"File Program.cs:\n```csharp\n{source}\n```\n\nBuild output:\n{Trim(build.Output, 3000)}";
            budget.ConsumeModelCall();
            var raw = await model.CompleteStructuredAsync(SystemPrompt, prompt, Schema, budget.MaxOutputTokensPerCall, ct);
            RepairProposal proposal;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                proposal = new RepairProposal(
                    doc.RootElement.GetProperty("root_cause").GetString() ?? "",
                    doc.RootElement.GetProperty("patched_file_content").GetString() ?? "");
            }
            catch (Exception ex)
            {
                trace.Event("proposal_parse_failed", new { attempt, error = ex.Message });
                continue;
            }
            trace.Event("proposal", new { attempt, proposal.RootCause });

            state = RunState.WaitingForApproval;
            var hash = Approval.HashAction("write_file", "Program.cs", proposal.PatchedFileContent);
            if (!await approve(hash, proposal.PatchedFileContent))
                return Finish(RunState.Cancelled, $"Approval declined at attempt {attempt}");
            var approval = new Approval(hash, policy.Version, "cli", DateTimeOffset.UtcNow.AddMinutes(10));
            if (!approval.IsValidFor(hash, policy.Version))
                return Finish(RunState.Failed, "Approval invalid for action hash");

            await File.WriteAllTextAsync(programPath, proposal.PatchedFileContent, ct);
            state = RunState.Verifying;
            build = await Verifier.DotnetBuildAsync(projectPath, ct);
            trace.Event("verify_build", new { attempt, build.Success });
            if (build.Success)
                return Finish(RunState.Completed, $"Fixed on attempt {attempt}: {proposal.RootCause}");
        }
        return Finish(RunState.Failed, "Exhausted attempts; verifier still red");

        StationResult Finish(RunState s, string detail)
        {
            trace.Event("run_finished", new { state = s.ToString(), detail, budget.ModelCallsUsed });
            return new StationResult(s, detail, budget.ModelCallsUsed);
        }
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[^max..];
}
