# Phase 4f — GitHub Issues intake

Assign work to the factory from GitHub: label an issue `spindle`, run
intake, and it becomes a durable ticket work-order in Work → Needs me.
First `IWorkItemProvider` implementation; Azure Boards is the next
adapter behind the same contract.

## How assignment flows

1. **Label** — an open issue carrying the `spindle` label is factory
   work. Optional `--assignee <login>` narrows further.
2. **Dry-run (default)** — `spindle intake github <owner/repo>` lists
   matching issues (pull requests excluded deterministically) and
   prints would-create / would-update / unchanged. Writes nothing,
   sends nothing beyond the read. Works unauthenticated on public repos.
3. **Apply** — `--apply` imports each issue as a ticket:
   goal = title, constraints = source + body excerpt + labels,
   acceptance checks parsed from checklist items / Acceptance section
   (imported Pending — a checked box is a claim, not evidence),
   risk tier from labels (`critical`/`p0` → Critical,
   `high`/`priority`/`p1` → High, `low`/`p3` → Low, else Medium),
   entry assessment at **triage** (issue text is not artifact
   evidence; nothing is skipped on import).
4. **Sync back** — factory state as exactly one label
   (`spindle:needs-me` / `spindle:running` / `spindle:done`), plus an
   evidence comment on create linking the ticket id. The harness
   **never closes an issue**; closing is the human's acceptance call.
5. **Dedupe** — tickets carry `sourceProvider/sourceId/sourceUrl/
   sourceHash`. Re-running intake updates the source snapshot on the
   existing ticket (station states, budget, decisions preserved) or
   reports unchanged. Polling never duplicates work.

## Setup

- Create the label once: repo → Issues → Labels → `spindle`
  (plus `spindle:needs-me`, `spindle:running`, `spindle:done` —
  GitHub auto-creates labels on first apply via API if missing).
- Token for `--apply`: fine-grained PAT, this repo only,
  **Issues: Read and write**. Set in the shell only:

```powershell
$env:GITHUB_TOKEN = "<paste-token-here>"   # this window only, never in config/chat
[bool]$env:GITHUB_TOKEN                    # verify presence without echoing the value
```

## Commands

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- intake selftest
dotnet run --project src\SpindleHarness.Cli -- intake github shiladitya-ai/slm-agent-harness
dotnet run --project src\SpindleHarness.Cli -- intake list
```

## Gate (owner machine)

1. `intake selftest` → `Intake self-test: ALL PASS (11/11)`;
   `work selftest .` → `ALL PASS (98/98)`.
2. Dry-run against your own repo prints the plan (or "No open issues
   labelled 'spindle'") and writes nothing — `intake list` still empty.
3. Create a test issue, label it `spindle`, add an Acceptance
   checklist, set `$env:GITHUB_TOKEN`, then:

```powershell
dotnet run --project src\SpindleHarness.Cli -- intake github shiladitya-ai/slm-agent-harness --apply
dotnet run --project src\SpindleHarness.Cli -- ui . 5080
```

Expected: issue imported, `spindle:needs-me` label + evidence comment
on the issue, ticket in **Work → Needs me** with source chip
`shiladitya-ai/slm-agent-harness#<n>`, entry/next `triage`, parsed
acceptance checks in the ticket. Re-run `--apply`: reports
`unchanged`, no duplicate ticket, no second comment.
