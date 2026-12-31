# Phase 4e — Story navigation: Home / Work / Factory / Brain / Connect

The sidebar is now the locked story (design §2.1): **work comes in → the
factory does it → you approve → it learns.** Five items + footer, detail
behind the story item that owns it. No functionality was removed; every
old view lives under its new home.

## Old → new mapping

| Before (grouped sidebar) | Now |
|---|---|
| Dashboard | **Home** — needs-you, factory health, Brain gates, setup, one next step, then the dashboard content |
| Work (Phase 4d) | **Work** — unchanged: Needs me / Running / Done, ribbon, assess, resume |
| Stations | **Factory → Stations** — 14-station production line from `/api/stations` |
| Tasks | **Factory → Tasks** |
| Terminal | **Factory → Terminal** (also footer Terminal jump) |
| Results & Traces | **Factory → Results & Traces** |
| Commands | **Factory → Commands** |
| Market Requirements | **Factory → Market Requirements** (statuses updated to Phase 4 reality) |
| Models & Routing | **Brain → Routing**; new **Brain → Models** shows the default |
| Memory Management | **Brain → Memory** |
| SLM Capability | **Brain → Evals & Gates** (tuned scores, baseline in brackets) |
| MCP Servers | **Connect → MCP Servers**; new **Connect → Providers** by category |

Footer: Ctrl+K palette (jump list with CLI equivalents), Terminal,
Settings (Brain → Routing), health dot. **Only two badges**: Work
needs-you count, Connect degraded/contract count.

## Brain default

`spindle-qwen3-4b` is now the default local model (header label,
`HarnessConfig.LocalModel` default, Brain → Models). Gate scores:
repair 50/50 [baseline 45/50], review 9/10 [5/10], injection 2/2,
retrieval 10/10. If an existing `.spindle/config.json` still points at
`qwen3:4b`, Home → Setup and Brain → Models say so plainly; change it in
Brain → Routing and save. Baseline stays available for shadow comparison.

## APIs added (GET, same origin rules; POST guard unchanged)

- `GET /api/home` — needs-me list/counts, readiness score+gaps, stations
  built/total, model gates, one next step, setup status.
- `GET /api/stations` — 14-station catalog with status/scores/gates.
- `GET /api/connect` — providers by category (repository, work items,
  pipelines, models, MCP) with honest status: built / contract / degraded,
  plus degraded count for the badge. Token health is env-var presence
  only; values are never read into responses.

Logic lives in `StorySummary.cs`, derived from tickets/catalog/readiness/
config — no second store.

## Gate

Self-test (VM-verified, must pass on the owner's machine) plus visual
check of all five story items:

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- work selftest .
dotnet run --project src\SpindleHarness.Cli -- ui . 5080
```

Expected: `Work queue self-test: ALL PASS (91/91)` after the UI polish below. Then open
http://localhost:5080/ and screenshot **Home, Work, Factory, Brain,
Connect**: sidebar shows exactly five items, header reads
`local spindle-qwen3-4b`, Home shows your ticket under Needs you with a
next step, Factory shows the 14-station line, Brain → Models shows the
tuned default, Connect lists GitHub + Azure DevOps as built and
Boards/Pipelines/Jenkins as contract. Ctrl+K opens the palette.


## UI polish (2026-12-30, user verdict: Factory cards clumsy)

Station production line is now a responsive grid (min 248px cards),
status is a single-line Built/Candidate pill with detail as small text,
purpose clamps to two lines, score and gate stay compact, full
contract text expands on click, and dangling flow arrows are gone.
Same density pass applied to Home/Brain grids, Connect provider cards,
and Work detail table. Visual gate: user screenshot.

Pre-push audit (2026-12-30 morning): the Contract & details expand now
renders the real catalog contract (input, output, verifier, entry/exit
criteria, eval suite, autonomy, review policy, routing) instead of
repeating the visible card fields; the Connect badge counts only truly
degraded providers (contract providers are planned work, reported as
contractCount), so it no longer shows 6 with an amber health dot for
planned adapters; content is capped at 1440px and centered so wide
screens do not leave it huddled left.

## Factory train timeline (2026-12-30, user direction)

Factory stations are one sequential train box, not a card grid:
carriages in catalog order on a single track with direction arrows,
phase bands (Intake/Build/Assurance/Ship) above their segments,
horizontal scroll on narrow screens. State language: **Past** = built
(green check), **Current** = first unbuilt station in catalog sequence
(amber, pulsing ring, aria-current — today Triage), **Next todo** =
later unbuilt stations (dashed outline, numbered in order). Header
summarizes built count, current station with reasoning, next three
todo. Clicking a carriage shows its full contract in one detail panel
below the train. Derivation lives in StorySummary.Stations()
(state/order/todoNumber), self-tested.
