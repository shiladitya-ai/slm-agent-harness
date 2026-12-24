# Phase 2 — Code-Review Station (first slice)

Sequencing decided 2026-12-24: code-review station first, then MCP, then
memory/RAG. Rationale: next rung on the judgment ladder, richest Phase 3
training traces, reuses the Phase 1 loop without new infrastructure.

## What shipped in this scaffold

- `src/SpindleHarness.Core/CodeReviewStation.cs` — read-only station.
  Schema-constrained findings: severity (critical/high/medium/low),
  category (security/correctness/concurrency/performance/reliability/
  maintainability), title, evidence, fix, test. Harness sorts by severity,
  traces everything, writes nothing.
- CLI: `spindle review <file.cs> [--json] [--model <name>]`
  (2048-token cap; review output is larger than a patch).
- `lab/phase2/generate_review_tasks.py` — 10 seeded-defect tasks with
  ground truth (category, minimum severity, keywords): SQL injection,
  hardcoded secret, HttpClient-per-call, async void, race condition,
  sync-over-async, string-concat loop, N+1, swallowed exception,
  missing dispose.
- `lab/phase2/run_review_eval.py` — recall scoring: pass = a finding at
  >= minimum severity matching category or keyword.

## Run it

```powershell
git pull
dotnet build src\SpindleHarness.Cli
python lab\phase2\generate_review_tasks.py
dotnet run --project src\SpindleHarness.Cli -- review lab\phase2\review-tasks\review-001-sql-injection\Snippet.cs
python lab\phase2\run_review_eval.py
```

## Gate

Seeded-defect recall recorded as the base-model bar (Phase 3 tuned model
must beat it), zero writes from the review station, every run traced.
Next in Phase 2: MCP client/server, memory/RAG, approvals UI.
