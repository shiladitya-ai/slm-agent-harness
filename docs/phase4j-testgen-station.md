# Phase 4j — Test Generation Station

Status: **Built (Phase 4j), gate pending on the owner's machine.**
VM verification is not the gate; the gate is the run below with
`spindle-qwen3-4b` on the jitter ticket.

## What it does

Turns the implement station's honest `completed-manual-checks` into
executable evidence. Entry requires implement Completed; the implement
patch is re-applied in a **fresh pristine sandbox**
(`.spindle/sandboxes/<ticket>-testgen/`) and its changed-files hash is
re-computed against the implement handoff packet, so the tests grade the
exact implementation that was approved — not whatever is in the working
tree. The working tree is never edited.

## Scaffold the model cannot edit

The station generates a plain-assert console self-check project from a
template under `tests/SpindleHarness.SelfChecks/`:

- `SpindleHarness.SelfChecks.csproj` — references the component project
  (or compiles the patch component files directly when the scaffold sits
  under the component project / the component is an Exe, where SDK
  globbing or referencing would break the build);
- `Program.cs` — runner discovering `public static void Check_*()`
  methods in `*Checks` classes, PASS/FAIL per method, exit 1 on any
  failure or zero checks;
- `Check.cs` — `Check.That` / `Check.Equal` / `Check.Throws<T>`.

The model proposes **`*Checks.cs` files only**, BCL-only, jailed to the
scaffold directory, small-file budgets (≤3 files, ≤8000 chars/file,
≤16000 total, ≤200 lines/file). Proposing the csproj/runner/assertions
is refused pre-write: a test suite must not grade itself.

## Deterministic guards (pre-write)

- Every acceptance check mapped in `acceptanceCheckIds` — including the
  unit-test check implement left Manual;
- ≥2 assertions and ≥1 negative/boundary assertion per check
  (false case, boundary value, or `Throws`) — mutation sanity by
  construction;
- tautologies refused (`Check.That(true)`, `1 == 1`, …);
- checks must reference the real component type from the implement patch;
- external usings refused (no xUnit/NUnit/Moq — zero NuGet deps);
- escape hatches refused (`Process.`, `File.`, `Directory.`,
  `HttpClient`, `Environment.`, Reflection);
- placeholder/stub patterns refused (shared implement guard).

## Verifier and repair loop

`dotnet run` the self-checks in the sandbox. Compiler/test failures feed
the exact errors back for at most 3 iterations (parse retries separate).
On green, a **mutation-sanity** run flips one comparison operator in the
component (`>=`→`>`, `==`→`!=`, `&&`→`||`, …) and re-runs: killed is
evidence the checks bite; survived is named evidence/open risk and earns
a repair iteration when budget remains.

Acceptance checks become **Pass only when mapped tests actually ran
green**; otherwise they stay Manual and the station checkpoints Failed,
resumable. On completion, build-break-repair is marked
**skipped-verified** (its entry criteria — a failing build — is not met;
implement build PASS is the evidence), and the next station is
code-review.

Output: separate test patch `.spindle/patches/<ticket>-tests.patch`
(scaffold + checks), handoff packet
`.spindle/handoffs/<ticket>-test-generation.json`, raw model traces
under `.spindle/traces/`. `--no-model` writes the labelled scaffold only
and never completes. `--force` supersedes a completed run, invalidates
downstream stations, and resets checks to Manual.

Honest limit: the sandbox is directory isolation; `dotnet run` executes
model-written check code as the user. Guards refuse the obvious escape
hatches, but this is not a security boundary.

## Commands

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- testgen selftest
dotnet run --project src\SpindleHarness.Cli -- ticket testgen . ticket-20261231062343-5f082e --dry-run
dotnet run --project src\SpindleHarness.Cli -- ticket testgen . ticket-20261231062343-5f082e
dotnet run --project src\SpindleHarness.Cli -- testgen eval .
Get-Content .spindle\patches\ticket-20261231062343-5f082e-tests.patch
git status
```

UI parity: Work detail → **Run test generation (sandbox)** /
**Preview test generation** (`POST /api/tickets/<id>/testgen`), same
engine as the CLI.

## Gate (owner's machine)

Expected: `TestGen self-test: ALL PASS (12/12)`; dry-run plan only;
real run on the jitter ticket completes with `PaymentRetryChecks.cs`
covering ac-1 (backoff), ac-2 (408/429/5xx, boundary 500, negative
404/200), ac-3 (tests exist and run) — checks Pass, mutation killed
(`>= 500` → `> 500` must fail the boundary assertion), next=code-review,
`git status` shows no new source files (`.spindle/` only). Golden eval
reports checks-pass first-pass vs after-repair over 10 components;
catalog gate (kill ≥70% seeded mutants) is set after this pilot, not
claimed by it.

## Windows line-ending hash fix

Changed-files hashing is canonical (`SpecStation.ChangedFilesHash`):
CRLF/CR normalize to LF, BOM stripped, one trailing newline, sorted
forward-slash paths — shared by implement (packet) and test-generation
(recompute from patch). Patch reconstruction always yields LF, while a
Windows checkout makes raw-string fixtures CRLF and model JSON may be
either; hashing raw bytes refused the exact approved implementation.
Pre-normalization packet hashes are accepted when they match only a
line-ending/trailing-newline variant of the same content (evidence
notes the legacy variant); real content differences still mismatch.
Self-test exceptions report as a FAIL line, never an unhandled crash.
