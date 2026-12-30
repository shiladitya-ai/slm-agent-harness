# Phase 4d — Work queue UI over tickets

Locked design story navigation (Home / Work / Factory / Brain / Connect)
lands its second item: **Work**, a derived queue view over the durable
ticket work-orders from Phase 4a. No second store, no fake data — if
there are no tickets, the view says so and shows the create command.

## What shipped

- **Ticket API** on the existing local UI server (`UiServer.cs`), same
  security as the UI audit fixes: loopback only, foreign-Origin or
  non-JSON POSTs rejected 403 before any handler runs, no secrets.
  - `GET /api/tickets` — summaries with derived bucket + counts
  - `GET /api/tickets/<id>` — full ticket, story ribbon, handoff packets
    referenced by the plan (workspace-jailed reads only)
  - `POST /api/tickets/<id>/assess` — deterministic `EntryAssessment`
    over evidence flags (`branchDiff`, `ciGreen`, `approvedSpec`,
    `trivial`); `apply: true` is the human confirmation, skips become
    SkippedVerified with evidence and the decision is recorded
  - `POST /api/tickets/<id>/resume` — resume report from the ticket alone
- **Bucket derivation** (`WorkQueue.cs`, deterministic): `done` when no
  next station remains; `needs-me` when a station Failed or work waits
  on human judgement (plan approval, approve, assessment); `running`
  when a station is Running and nothing Failed.
- **Work view** (`ui/index.html`): story-nav entry with needs-you badge,
  tabs **Needs me / Running / Done**, ticket cards (goal, risk tier,
  entry, next station, budget, updated), detail panel with station plan
  states + skipped-verified evidence, decision records, and the story
  ribbon Intake → Plan → Build → Verify → Approve → Ship → Learn.
  Assess (evidence checkboxes, preview vs apply) and Resume report act
  on the same engine as the CLI. All ticket text renders through
  `esc()`. Interactive elements carry `data-testid` + ARIA labels —
  the Playwright contract from the locked design.
- **Self-test**: `spindle work selftest .` — queue logic over a temp
  ticket store (buckets, assess apply/preview, detail, ribbon, resume,
  origin guard) plus static UI contract checks (testids, ARIA, escaping,
  empty state). No server, no network, no model.

Existing views are untouched; Work sits beside Dashboard in the sidebar
until the full story navigation replaces the process-grouped sidebar.

## Run it

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- work selftest .
dotnet run --project src\SpindleHarness.Cli -- ui . 5080
```

Then open http://localhost:5080/ and click **Work**.

## Gate

1. `work selftest` green on the owner's machine:
   `Work queue self-test: ALL PASS (34/34)`.
2. Work view shows the existing ticket `ticket-20261229235806-a62f9c`
   in **Needs me** (badge 1), next station `spec`, detail showing
   triage/readiness/implement/verify SkippedVerified with evidence,
   ribbon Intake done / Plan active.
3. Assess preview and Resume report work from the UI; preview changes
   nothing on the ticket.

Gate passes on the owner's machine, not in CI: model evals stay local,
and the queue's truth is the ticket store on that machine.
