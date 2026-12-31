# Phase 4h — Spec / ADR station

Catalog station `spec`: acceptance checks + architecture decision record.
Model proposes, deterministic decides, human approves.

## How it works

- **Entry criteria**: ticket triaged (Completed or SkippedVerified).
  The spec run scans readiness and checkpoints the readiness station
  first — readiness known is mechanical, not assumed.
- **Draft**: the local SLM drafts schema-constrained — problem,
  goals/non-goals, acceptance checks mapped by exact ticket check id
  (executable with concrete verification, or explicitly manual), at
  least 2 design options with tradeoffs, chosen option, ADR-style
  decision rationale, risks/mitigations, rollout, rollback,
  blocking-only open questions, labelled assumptions.
- **Deterministic validation**: sections present, every ticket check
  covered, options >= 2 and distinct, chosen option is one of the
  options, risks present, and no invented file paths — a path the
  ticket/readiness never mentioned must be labelled an assumption.
  A model draft that fails validation is rejected to the labelled
  rule-based template fallback; fallback is never passed off as model.
- **Duplicate question**: a duplicate-suspect question from triage is
  carried into the spec open questions for the approver, not buried.
- **Artifact**: `.spindle/specs/<ticket>-spec.md` plus handoff packet
  `.spindle/handoffs/<ticket>-spec.json` with a **blocking** plan-approval
  review gate. A draft is not a completed spec: the station stays
  Pending until approval.
- **Plan approval is hash-bound**: `spec-approve --confirm <hash-prefix>`
  re-hashes the spec file from disk at approve time. Wrong prefix or an
  edited spec refuses. Approval records the decision (open questions
  acknowledged) and completes the station; next is implement.
- **Send-back**: packet superseded (kept for audit), approval
  invalidated, station returns to Pending, send-back count recorded.
  Redraft with `--force`.

## Commands

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- spec selftest
dotnet run --project src\SpindleHarness.Cli -- ticket spec . ticket-20261231062343-5f082e --dry-run
dotnet run --project src\SpindleHarness.Cli -- ticket spec . ticket-20261231062343-5f082e
# read .spindle\specs\ticket-20261231062343-5f082e-spec.md, then approve
# with the exact hash prefix printed by the spec run:
dotnet run --project src\SpindleHarness.Cli -- ticket spec-approve . ticket-20261231062343-5f082e --confirm <hash-prefix-from-output>
dotnet run --project src\SpindleHarness.Cli -- spec eval .
dotnet run --project src\SpindleHarness.Cli -- ui . 5080
```

Work UI: ticket detail → Run spec / Preview spec / View spec, hash
prefix field, Approve plan (hash-bound), Send back — same engine as CLI.

## Gate

- `Spec self-test: ALL PASS (14/14)` on the owner's machine.
- Spec drafted for the imported jitter ticket
  (`ticket-20261231062343-5f082e`); the duplicate question from triage
  appears in open questions; coverage 3/3.
- Approval with a wrong hash prefix refuses; approval with the printed
  prefix completes spec, next=implement.
- Golden eval (`lab/phase4/spec-golden.jsonl`, 15 held-out tickets)
  reported honestly: structure / coverage / options / risks /
  executable>=80%. Catalog gate: >=80% checks executable, zero
  spec-less implementations; this set is the first measure.
- Factory train: Spec moves to Past, Implement becomes Current.

VM verification at build time: build clean (1 pre-existing warning),
spec self-test 14/14, work self-test 100/100, fallback golden eval
structure 15/15, coverage 15/15, options 15/15, risks 15/15,
executable>=80% 14/15. Gate passes on the owner's machine with
`spindle-qwen3-4b`, not in the VM.
