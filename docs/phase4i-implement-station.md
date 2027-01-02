# Phase 4i — Implement station

Code from a human-approved spec, written only inside an isolated sandbox,
verified by the compiler — never by the model's own claim.

## Safety contract (deterministic, not prompt advice)

- **Entry**: spec station Completed, spec handoff packet present and not
  superseded, and the spec hash re-computed from disk equals both the
  packet artifact hash and the approved hash. A spec edited after approval
  refuses entry.
- **Sandbox**: `.spindle/sandboxes/<ticket>/` — `git worktree` (detached)
  when the workspace is a repo, else a copy excluding
  `.git`/`bin`/`obj`/`node_modules`/`.spindle` and files >5MB. The user's
  working tree is never edited. Branch name `spindle/<ticket-short>` is
  recorded for the downstream draft-PR step; this station has no
  commit/push/merge operation.
- **Path jail**: model proposals are full file contents, schema-constrained.
  Every path must be relative with no `..`, no `.spindle`/`.git`/
  `.github/workflows`, no secret-looking filenames (`.env`, `*.pem`,
  credentials…), extension allowlist (`.cs`, `.json`, `.md`, `.txt`, `.xml` — build/CI
  definition files `.csproj`/`.props`/`.targets`/YAML refused: MSBuild
  Exec and pipeline YAML execute outside the sandbox and can weaken
  the verifier; code must compile inside an existing project),
  **small-file budgets: ≤3 files, ≤8000 chars/file, ≤16000 chars total,
  ≤200 lines/file** (prompt asks under 150 lines), each file mapped to
  acceptance check ids, every ticket check mapped. A rejected proposal
  writes nothing and returns validation errors as repair feedback:
  create ONE NEW small component file.
- **Rewrite guard**: full-file rewrites of existing files over 8000
  chars, proposals deleting >30% of an existing file's lines, and edits
  to core infrastructure files (`AgentLoop.cs`, stations, ticket state,
  gateway, policy, verifier…) are refused pre-write unless the ticket
  explicitly names the exact path. New work is a new small component
  file under the same project, named after the component.
- **Verifier**: `dotnet build` in the sandbox (solution preferred, else the
  executable project), plus `dotnet test` when a test project exists.
  A changed `.cs` file outside any existing project's directory is
  refused before writing — it would never compile and green would be
  vacuous. Overwriting an existing test/self-test file is refused
  (new test files welcome); symlink/junction path components are
  refused so writes cannot escape through a link. Each run starts
  from a pristine sandbox (prior attempt kept inspectable until then),
  and repair iterations reconcile dropped files out of the sandbox,
  so the patch baseline is always the repo, never a prior attempt.
  Build/test failure feeds the output tail back to the model for at most
  `--max-iters` (default 3) repair iterations. The station completes only
  on green build (and green tests when present); otherwise it checkpoints
  **Failed** with evidence, sandbox + patch kept, resumable.
- **Acceptance evidence**: per check, mapped files + build result. Checks
  are marked **Pass** only when tests actually ran green with non-manual
  evidence; with no test project they stay **Manual** pending the
  test-generation/verify stations — build-green alone does not overclaim.
- **Output**: `.spindle/patches/<ticket>.patch` (git-applyable unified diff vs sandbox
  baseline, whole-file hunks with real counts), diff stat, changed-files hash, handoff packet
  `.spindle/handoffs/<ticket>-implement.json` to the next station in plan.
- `--dry-run` prints the plan and writes nothing. `--no-model` is a
  labelled scaffold that never completes the station.

If the component named in the spec does not exist in the repo (e.g. a
payment client in the harness repo itself), the model is instructed to
create it as a new component plus a plain-assert self-check file that
compiles in the existing project, labelled as an assumption in evidence.
That is expected behaviour for the first gate ticket, not an error.

## Commands

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- implement selftest
dotnet run --project src\SpindleHarness.Cli -- ticket implement . ticket-20261231062343-5f082e --dry-run
dotnet run --project src\SpindleHarness.Cli -- ticket implement . ticket-20261231062343-5f082e
dotnet run --project src\SpindleHarness.Cli -- implement eval .
Get-Content .spindle\patches\ticket-20261231062343-5f082e.patch
dotnet run --project src\SpindleHarness.Cli -- ui . 5080
```

Work UI: ticket detail → **Run implement (sandbox)** / **Preview
implement**, same engine as the CLI, diff summary in the output panel.

## Gate (user machine)

1. `implement selftest` → `ALL PASS (17/17)`.
2. Dry-run on the jitter ticket prints the plan, writes nothing.
3. Real run: model proposes jailed files, sandbox build green within
   3 iterations (repair iterations are fine — they are the design),
   patch file + diff stat printed, station Completed, next advances.
   Working tree untouched: `git status` shows no new source files
   (`.spindle/` artifacts only).
4. `implement eval .` reports build-green first-pass vs after-repair on
   the 10-item golden set (`lab/phase4/implement-golden.jsonl`), honestly.

Catalog gate: checks pass, diff within declared scope. The golden set is
the first measure, not the gate itself.

## Verifier fix (2027-01-01 gate finding)

The first gate run completed vacuously: the model overwrote
`lab/phase0/golden-tasks/task-001.../Program.cs` with a PaymentClient
containing invalid syntax and a placeholder `IsTransientError`, and the
build stayed green because that file belongs to no project the verifier
built. Guards added (`ImplementGuards.cs`), all pre-write with repair
feedback:

- **Scope**: `lab/**`, `docs/diagrams`, `eval-results*`, golden/fixture
  paths refused unless the ticket explicitly names the path. New code
  goes under `src/<ExistingProject>/`.
- **Compilation coverage**: every changed `.cs` must be owned by a
  project under `src/` (or a root project) that actually includes it
  (Compile Remove / default-items-off checked), and the verifier builds
  each owning project specifically.
- **Placeholder**: TODO/FIXME/placeholder/NotImplemented/stub returns
  refused.
- **Honest completion**: build-green without test evidence is
  `completed-manual-checks`; checks stay Manual for test-generation.
- **Repo context**: lab/golden excluded, `src/` first, in-scope project
  list given to the model.
- **`--force` rerun**: supersedes a completed implement, invalidates
  downstream stations to Pending, resets acceptance checks.

Gate rerun on the same ticket:

```powershell
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- implement selftest
dotnet run --project src\SpindleHarness.Cli -- ticket implement . ticket-20261231062343-5f082e --dry-run --force
dotnet run --project src\SpindleHarness.Cli -- ticket implement . ticket-20261231062343-5f082e --force
Get-Content .spindle\patches\ticket-20261231062343-5f082e.patch
git status
```

Expected: self-test `ALL PASS (22/22)`; force rerun invalidates
downstream, patch touches only `src/<ExistingProject>/` files, build
evidence names the owning project, status `completed-manual-checks`
(no test project yet), working tree untouched.


## Proposal parsing robustness (2027-01-01 force-run finding)

The audited force rerun failed with 3× `unparseable proposal` and no
diagnostics. Audit: the output cap was already 8192 tokens, but the
prompt could exceed ~50K chars (spec 8K + 120 filenames + up to six
6K source files) against a 16K context — starving the JSON output
into truncation, and every parse failure burned a build iteration.

- **Prompt hard-capped** at 14,000 chars: spec truncated to 4K,
  relevant `src/` names only (≤40, ≤2.5K chars), at most two small
  source snippets (≤3K total), repair feedback ≤3K.
- **Minimal schema**: only `summary` + `files[]` required
  (`path`/`content`/`acceptanceCheckIds` per file); assumptions,
  rationale and check evidence optional. Prompt: JSON only, no
  fences/prose, prefer one small file.
- **Tolerant parser**: strips markdown fences/prose and extracts the
  outermost balanced JSON object; truncated JSON still fails, with
  the exact parse error, raw length and sanitized head/tail in
  evidence.
- **Parse retries separate**: up to 2 extra attempts that do not
  consume build/validation iterations; repair feedback carries the
  exact parse error + minimal-shape reminder + smaller-file guidance.
- **Raw traces**: every attempt written sanitized/truncated to
  `.spindle/traces/<ticket>-implement-iter<N>-attempt<M>.json`.
- Output cap stays 8192 tokens (full file contents); with the capped
  prompt it fits the 16K context with room to close the JSON.

Gate rerun (self-test now 26/26):

```powershell
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- implement selftest
dotnet run --project src\SpindleHarness.Cli -- ticket implement . ticket-20261231062343-5f082e --force
Get-Content .spindle\patches\ticket-20261231062343-5f082e.patch
git status
```

If it still fails unparseable, the evidence line names the trace file
— paste its `rawHead`/`rawTail`/`rawLength` for diagnosis.

## Small-file proposal budgets (2027-01-01 second force-run finding)

Diagnostics worked and named the real failure: the model rewrote
`src/SpindleHarness.Core/AgentLoop.cs` as one 34-38K-char full-file
content, the JSON truncated mid-string (`$.files[0].content`), and the
surviving patch was +37/-98 destructive. Full-file proposals that big
cannot close inside the output cap, and rewriting core infrastructure
for a feature ticket is never the right shape.

- Budgets enforced in prompt and validation: **≤3 files, ≤8000
  chars/file, ≤16000 chars total, ≤200 lines/file**; oversize is
  refused with repair feedback to create ONE NEW small component file
  (e.g. `PaymentRetry.cs`), under 150 lines.
- Rewrite guard (pre-write, against sandbox content): existing file
  over 8000 chars, >30% of existing lines deleted, or a core
  infrastructure filename — refused unless the ticket explicitly
  names the exact path.
- Output cap stays 8192 tokens; the content budgets are what keep the
  JSON closable. Eval tasks are small synthetic components and fit
  the budgets unchanged.

Gate rerun (self-test now 28/28):

```powershell
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- implement selftest
dotnet run --project src\SpindleHarness.Cli -- ticket implement . ticket-20261231062343-5f082e --force
Get-Content .spindle\patches\ticket-20261231062343-5f082e.patch
git status
```

Expected: patch touches only a new small file under
`src/SpindleHarness.Core/` (e.g. `PaymentRetry.cs`), `AgentLoop.cs`
untouched, status `completed-manual-checks` pending test generation.

## BCL-only scope and error evidence (2027-01-01 third force-run finding)

The budgets worked: the model produced a good small `PaymentClient.cs` —
paired with `PaymentClientTests.cs` using Moq/Xunit, which the Core
project does not reference, so the build failed and later iterations
were validation-rejected with only error counts shown.

- **Test files refused in implement**: `*Test.cs`/`*Tests.cs` outside a
  real test project (test SDK/framework referenced) is refused
  pre-write; tests belong to the test-generation station, acceptance
  checks stay Manual until then.
- **BCL-only usings**: every `using` must be `System.*`, a namespace
  the owning project already declares, or backed by a
  PackageReference/FrameworkReference in the owning csproj. Moq,
  Xunit, NUnit, Newtonsoft, etc. unreferenced are refused pre-write
  with repair feedback: remove the test file, implement the component
  only, BCL only. Prompt states the same up front.
- **Error evidence, not counts**: each validation error prints as its
  own evidence line, and a failed build/test prints the first
  compiler/test error lines (deduped, capped) — diagnosable from CLI
  output alone.

- **Repair own files**: the rewrite guard compares against the
  pristine sandbox baseline. A file created earlier in the same run
  is the model's own work to repair — a compact fix deleting >30% of
  its own broken first draft (RetryWithJitter.cs CS0019 gate) is
  allowed; baseline files stay protected against pristine content.
- **Manual test checks**: unit-test/manual acceptance checks may stay
  unmapped in implement; they remain Manual pending test-generation
  instead of failing validation for a mapping implement cannot make
  (it refuses test files).

Gate rerun (self-test now 31/31):

```powershell
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- implement selftest
dotnet run --project src\SpindleHarness.Cli -- ticket implement . ticket-20261231062343-5f082e --force
Get-Content .spindle\patches\ticket-20261231062343-5f082e.patch
git status
```

Expected: patch is the component file only under
`src/SpindleHarness.Core/`, no test file, status
`completed-manual-checks` pending test generation; any rejection
prints its exact validation/build errors.
