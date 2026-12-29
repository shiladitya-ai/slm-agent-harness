# Phase 4a — Ticket Work-Orders, Handoff Packets, Checkpoint/Resume

Status: first vertical slice implemented 2026-12-29, after the Phase 3
gate passed (repair 50/50, review 9/10, injection 2/2). The Hugging Face
model stays private by owner decision; Phase 4 proceeds locally.
Design source: `docs/ui-end-to-end-design.md` §2.3 (partial completion /
mid-pipeline entry), §2.4 (judgement), §2.5 (compatibility), §3.1
(handoff), §10 step 1 (build order). Candidate origin:
`docs/phase4-candidates.md` item 1.

## What landed

| Piece | File | Design rule it implements |
|---|---|---|
| `TicketWorkOrder` durable record | `src/SpindleHarness.Core/TicketWorkOrder.cs` | Goal, constraints, policy scope, risk tier, acceptance checks, station plan with per-station state (`Pending/Running/Completed/SkippedVerified/Failed`), entry point, cumulative budget, version pins (schema/config/model/station), decision records, actor/trigger source. Unknown fields preserved round-trip (§2.5). |
| `HandoffPacket` contract | `src/SpindleHarness.Core/HandoffPacket.cs` | `SchemaVersion`, artifact ref+hash, verifier results, acceptance checks, open risks, budget, trace id, review state. Entry validation: schema range, hash match, required verifiers passing, review satisfied for the hash. Send-back supersedes, never deletes. |
| `TicketStore` local JSON store | `src/SpindleHarness.Core/TicketStore.cs` | One JSON per ticket under `.spindle/tickets/`, atomic write (temp + rename) on every station checkpoint. Kill/crash/sleep resumes from the last checkpoint; budget is cumulative across resumes. |
| `EntryAssessment` | `src/SpindleHarness.Core/EntryAssessment.cs` | Read-only deterministic entry proposal with skip evidence. Imported branch → enter at `code-review`; approved spec → `implement`; fresh → `triage`. Security never skipped high/critical; plan approval never skipped non-trivial/high-risk; verify skipped only on CI green at the exact hash. |
| CLI `spindle ticket …` | `src/SpindleHarness.Cli/Program.cs` | `create / list / show / assess [--apply] / resume / selftest`, `--json` on data commands. No model required — local provider slice (§10: no external integration yet). |
| Gate self-test | `src/SpindleHarness.Core/TicketSelfTest.cs` | Kill-mid-station resume from ticket alone; import-branch entry at Review with skip evidence; risk-tier skip forbids; packet unknown-field round-trip and entry-validation rejects. |

Zero external NuGet dependencies, matching the existing scaffold.

## Gate

Phase 4a gate (locked design §10): *kill mid-station, restart, resume
from the ticket alone with completed stations verified-not-repeated and
budget cumulative; import an existing branch and enter at Review with
skip evidence shown.*

The self-test encodes exactly that. **The gate is passed only when the
self-test runs green on the owner's Windows machine** — code pushed is
not gate passed.

## Run it (PowerShell, owner's machine)

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- ticket selftest .
```

Expected: every line `PASS`, ending `Ticket self-test: ALL PASS`,
exit code 0. Any `FAIL` line names the broken rule — paste it back.

Then try the real flow:

```powershell
dotnet run --project src\SpindleHarness.Cli -- ticket create . "Add retry to payment client" --risk medium
dotnet run --project src\SpindleHarness.Cli -- ticket list .
# assess an imported-branch scenario (propose only, then confirm):
dotnet run --project src\SpindleHarness.Cli -- ticket assess . <ticket-id> --branch-diff --ci-green --approved-spec
dotnet run --project src\SpindleHarness.Cli -- ticket assess . <ticket-id> --branch-diff --ci-green --approved-spec --apply
dotnet run --project src\SpindleHarness.Cli -- ticket show . <ticket-id>
dotnet run --project src\SpindleHarness.Cli -- ticket resume . <ticket-id>
```

Expected: assess proposes entry `spec` with skipped-verified
evidence per station (spec skip blocked at medium risk with non-trivial
scope, so plan approval runs before Review — that is the rule working,
not a bug; add `--trivial` to see entry at `code-review`); after `--apply`, `show`
displays the ribbon states and `resume` names the next station with
cumulative budget. Tickets live in `.spindle\tickets\*.json` — open one
and read it; it is the durable record a restarted session recovers from.

## Not in this slice (by design)

Work queue / Work Detail UI, provider adapters (GitHub 4c, Azure DevOps
4d, Jenkins 4e), readiness station (4b), durable job queue + triggers,
send-back execution wiring into stations, hash-bound approval UI. Each
lands in its §10 order with its own gate.
