# Phase 4c — Repository adapters: GitHub + Azure DevOps + Local

Locked design §3.1 (mix-and-match providers), §11 (first adapters
Local+GitHub, poll-only ingress, draft-PR-only autonomy until a
station holds its gate 50 consecutive runs). Azure DevOps (VSO) ships
in the same slice behind the identical contract, per owner direction
2026-12-29.

## What shipped

| File | Role |
|---|---|
| `RepositoryProvider.cs` | `IRepositoryProvider`, capabilities, normalized entities, error kinds, degradation rules, `DraftPrGuard` hash-bound confirm (verified against the remote branch head before creating) |
| `GitHubRepositoryProvider.cs` | REST `api.github.com`, draft PRs, check-runs + statuses, evidence comments |
| `AzureDevOpsRepositoryProvider.cs` | REST `dev.azure.com/{org}/{project}/_apis`, `isDraft` PRs, `workItemRefs`, commit statuses, PR-thread evidence |
| `LocalRepositoryProvider.cs` | Zero-cloud default; reads `.git` HEAD/origin; degraded capabilities stated, not faked |
| `IntegrationContracts.cs` | `IWorkItemProvider` + `IPipelineProvider` contracts for next slices |
| `RepositorySelfTest.cs` | Fake-handler gate test, zero real network (27 checks) |

## Rules enforced by construction

- **Draft-PR-only.** `draft: true` / `isDraft: true` hardcoded; no
  parameter, overload, or config can turn it off.
- **No merge, no approve, no vote.** Those operations do not exist in
  the interface. The harness never approves its own PR; a human
  completes it, bound to the exact head SHA reviewed.
- **Branch policies respected.** Azure `bypassPolicy` is never sent;
  GitHub branch protection refusals surface as mapped errors.
- **Hash-bound confirm.** `repo pr-draft` is a dry run printing the
  exact payload until re-run with `--head-sha <sha> --confirm
  <sha-prefix>` (>= 7 chars). Mismatch refuses before anything sends.
- **Poll-only ingress.** GitHub webhooks are HMAC-signed, Azure
  service hooks are unsigned (Basic-auth HTTPS, no replay
  protection), Jenkins has no core outbound webhook. Hooks are hints
  at most; polling by exact SHA is the correctness path.
- **Secrets by env-var name only.** Token values never logged, never
  in config/tickets/traces/error messages. Self-test asserts this.

## Auth setup

### GitHub — fine-grained PAT in `GITHUB_TOKEN`

GitHub → Settings → Developer settings → Fine-grained tokens →
repository access: only the target repo. Permissions: Contents
Read/Write, Pull requests Read/Write, Checks Read, Commit statuses
Read. No Administration, no Workflows (the harness must not edit its
own CI). Read-only probe/checks also work unauthenticated on public
repos.

```powershell
$env:GITHUB_TOKEN = "<paste in your shell only, never in chat>"
```

### Azure DevOps — PAT in `AZURE_DEVOPS_PAT` (Entra is the destination)

Azure DevOps → User settings → Personal access tokens → organization:
your org, scopes: Code Read & Write, Pull Request Threads Read &
Write. Sent as Basic `base64(":" + PAT)`. Global PATs retire
2027-01-27; the adapter already supports Entra ID bearer tokens
(`--entra`, service principal / managed identity token in the same
env var) as the long-term path.

```powershell
$env:AZURE_DEVOPS_PAT = "<paste in your shell only, never in chat>"
```

Env vars live in one PowerShell window only; a new window needs them
set again. Verify presence without echoing:
`[bool]$env:GITHUB_TOKEN`.

## CLI

```powershell
# Probe (read-only; safe any time)
dotnet run --project src\SpindleHarness.Cli -- repo probe shiladitya-ai/slm-agent-harness
dotnet run --project src\SpindleHarness.Cli -- repo probe <org>/<project>/<repo> --provider azuredevops
dotnet run --project src\SpindleHarness.Cli -- repo probe . --provider local

# CI evidence for one exact commit (empty = no evidence, never green)
dotnet run --project src\SpindleHarness.Cli -- repo checks shiladitya-ai/slm-agent-harness <sha>

# Draft PR: dry run first, then hash-bound confirm (verified against the remote branch head before creating)
dotnet run --project src\SpindleHarness.Cli -- repo pr-draft shiladitya-ai/slm-agent-harness --head spindle/my-branch --base main --title "..." --body-file evidence.md
git rev-parse HEAD
dotnet run --project src\SpindleHarness.Cli -- repo pr-draft shiladitya-ai/slm-agent-harness --head spindle/my-branch --base main --title "..." --body-file evidence.md --head-sha <full-sha> --confirm <first-7+>
# Azure: add --provider azuredevops and --work-items 123,456 to link Boards items
```

## Integrations roadmap — honest status

| Integration | Category | Status |
|---|---|---|
| Local Git | Repository | **Built** (Phase 4c, degraded by design) |
| GitHub repos + draft PRs + checks | Repository | **Built** (Phase 4c) |
| Azure Repos + draft PRs + statuses | Repository | **Built** (Phase 4c) |
| Azure Boards work items (WIQL intake, transition-safe sync) | Work items | Contract defined (`IWorkItemProvider`); adapter next slice |
| GitHub Issues | Work items | Contract defined; adapter next slice |
| Local tickets | Work items | **Built** (Phase 4a work-orders) |
| Azure Pipelines (YAML CI, build validation) | CI/CD | Contract defined (`IPipelineProvider`); adapter next slice |
| GitHub Actions (Checks API, required checks) | CI/CD | Contract defined; check-runs already readable via repo adapter |
| Jenkins (queue-item trigger, no native PR checks → post result as GitHub check / Azure PR status) | CI/CD | Contract defined; adapter after Azure Pipelines |
| Local deterministic verifier | CI/CD | **Built** (Phase 1/2) |
| Azure Container Apps Jobs sandbox | Sandbox | Design locked; not built |
| MCP built-in + marketplace | Tools | **Built** (Phase 2) |

## .gitignore hardening (same commit)

`train-v2.jsonl`, `lab/**/traces/`, `unsloth_compiled_cache/` added;
`*.gguf`, `lab/phase3/out/` (adapter + GGUF), `.spindle/` (tickets)
were already covered. One careless `git add .` can no longer commit
the training set, raw traces, or model outputs.

## Gate

Passes on the owner's Windows machine when:

1. `repo selftest` → `Repository self-test: ALL PASS (27/27)`
2. `repo probe shiladitya-ai/slm-agent-harness` → capabilities +
   repo identity read back live (read-only)
3. Optional: one real draft PR from a throwaway branch via the
   dry-run → confirm flow, then close it unmerged. Azure probe
   likewise when an org/project is configured.

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- repo selftest
dotnet run --project src\SpindleHarness.Cli -- repo probe shiladitya-ai/slm-agent-harness
dotnet run --project src\SpindleHarness.Cli -- repo probe . --provider local
git status --short
```

`git status` should no longer list `train-v2.jsonl`, traces, or
`unsloth_compiled_cache/` as untracked.
