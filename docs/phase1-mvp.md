# Phase 1 — MVP Harness: Build-Break Repair Station

Status: scaffolded 2026-12-24. Gate: fixes agreed % of the 50 golden tasks,
zero policy violations, every run replayable from trace.

## Layout

- `src/SpindleHarness.Core/` — runtime: `RunState` + `Budget`, `Policy` +
  hash-bound `Approval`, `IModelGateway` + `OllamaGateway` (Phase 0 defaults:
  thinking off, 16K, token cap, schema-constrained output), `Verifier`
  (deterministic `dotnet build`), `TraceWriter` (JSONL), `BuildBreakStation`.
- `src/SpindleHarness.Cli/` — `spindle repair <task-dir> [--yes] [--model]`.
  Interactive hash-bound approval by default; `--yes` is eval mode only.
- `lab/phase1/run_eval.py` — copies golden tasks to temp dirs, runs the
  station, reports pass rate to `lab/phase1/eval-results.json`.

## Station loop

build (observe) → model proposes schema-shaped patch → policy path check →
hash-bound approval → apply → deterministic verify → retry with verifier
output on failure (max 3 attempts, budget-capped).

## Run it

```powershell
dotnet build src\SpindleHarness.Cli
# one task, interactive approval (work on a copy, not the golden original):
Copy-Item -Recurse lab\phase0\golden-tasks\task-001-missing-semicolon-v1 $env:TEMP\task1
dotnet run --project src\SpindleHarness.Cli -- repair $env:TEMP\task1
# eval over first 10 golden tasks:
python lab\phase1\run_eval.py --limit 10
```

## Deliberately not yet

Thin web UI, MCP client/server, memory/RAG, model router, control plane —
Phase 2+. No external NuGet dependencies in the core until the contracts settle.
