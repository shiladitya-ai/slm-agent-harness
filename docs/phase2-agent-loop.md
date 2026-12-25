# Phase 2 — Agent Loop: Model Chooses MCP Tools (slice 3)

`src/SpindleHarness.Core/AgentLoop.cs` closes the loop: the model picks
MCP tools through schema-constrained actions
(`{action: tool_call|final, tool, arguments, answer}`), the harness
executes them via `McpClient` against our own MCP server subprocess,
observations feed back into the next prompt. Max 8 steps, budget-capped,
every call and observation traced — these traces are Phase 3 tool-use
training data.

```powershell
git pull
dotnet build src\SpindleHarness.Cli
dotnet run --project src\SpindleHarness.Cli -- agent . "What docs exist and what is the Phase 1 repair score?"
dotnet run --project src\SpindleHarness.Cli -- agent . "Does the CLI project build? Use tools to check."
```

Read-only tools only in this slice. Write tools join behind hash-bound
approval, same as the repair station. Next: memory/RAG.

## Baseline observation (2026-12-24, qwen3:4b)

- Without guards: model repeats identical tool calls until budget
  exhaustion (list_dir docs x6) — never chooses final.
- Loop-guard nudge alone: insufficient; 4B ignores observation advice.
- Schema force-final (enum=[final] after 2 guards / last step): both
  test tasks complete (5 and 6 steps) with grounded answers.
- Weaknesses: did not read phase1-results.md to answer the score
  question (honestly said "not in evidence"); guessed a wrong project
  path for run_build (MSB1009) instead of listing src/ first.
- Escalation ladder: prompt -> nudge -> schema constraint. Tool-use
  judgment (path discovery, when evidence suffices) is a Phase 3
  fine-tune target; stopping is now harness-guaranteed.
