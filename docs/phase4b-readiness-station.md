# Phase 4b — Readiness station + station catalog

Status: built 2026-12-29, self-test green in VM; gate passes when the
self-test and an own-repo readiness run are green/reported on the owner's
Windows machine.

## What shipped

- `StationCatalog` — all 14 stations from locked design §3 (triage,
  readiness, spec, implement, build-break-repair, test-generation,
  dependency-upgrade, lint-debt, code-review, security, flaky-test, docs,
  release-notes, incident-postmortem), each with purpose, input/output
  contract, deterministic verifier, entry/exit criteria, eval suite, gate,
  autonomy level, review policy, routing default, status. Built stations
  carry measured scores: repair 50/50, review 9/10, injection 2/2,
  retrieval 10/10. Ticket-plan process gates (verify/approve/ship/learn)
  validate as known ids alongside catalog stations.
- `ReadinessStation` — read-only, deterministic, **no model call, no
  writes** to the scanned repo. Same input → same score.
- CLI: `spindle station list|show <id> [--json]`,
  `spindle readiness <repo-path> [--json]`, `spindle readiness selftest`.

## Scoring rubric (weighted, 0–100)

| Category | Weight | Probes |
|---|---|---|
| agent-instructions | 20 | AGENTS.md presence + depth |
| tests | 20 | discoverable tests (70) + eval suites/results (30) |
| ci | 20 | GitHub workflows / Azure Pipelines / Jenkinsfile |
| lint-format | 10 | .editorconfig / linter config |
| docs | 10 | README depth + docs/ |
| hygiene | 10 | .git, LICENSE, .gitignore |
| harness-config | 10 | .spindle/config.json or config registries |

Gaps are severity-sorted (high → low), each with evidence and a fix.

## Gate

1. `spindle readiness selftest` ALL PASS on the owner's machine
   (catalog completeness, bare vs equipped fixtures, determinism,
   no-writes).
2. Readiness run on this repo itself, score + gaps reported honestly.
   VM run on a stale local copy scored 18/100 (no AGENTS.md, no CI, no
   license, no test project in that copy; copy also lacked .git and the
   Phase 4a0 registries, so the real clone will score higher). Real gaps
   to close regardless: AGENTS.md, CI workflow (must be committed via
   browser — connector lacks workflows permission), LICENSE, test project.

## Commands (PowerShell)

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- readiness selftest
dotnet run --project src\SpindleHarness.Cli -- station list
dotnet run --project src\SpindleHarness.Cli -- station show readiness
dotnet run --project src\SpindleHarness.Cli -- readiness .
dotnet run --project src\SpindleHarness.Cli -- readiness . --json
```

Expected: `Readiness self-test: ALL PASS (13/13)`, 14 stations listed,
own-repo score with severity-sorted gaps.
