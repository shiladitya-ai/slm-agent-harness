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

Expected: `Work queue self-test: ALL PASS (85/85)`. Then open
http://localhost:5080/ and screenshot **Home, Work, Factory, Brain,
Connect**: sidebar shows exactly five items, header reads
`local spindle-qwen3-4b`, Home shows your ticket under Needs you with a
next step, Factory shows the 14-station line, Brain → Models shows the
tuned default, Connect lists GitHub + Azure DevOps as built and
Boards/Pipelines/Jenkins as contract. Ctrl+K opens the palette.
