# AGENTS.md — SpindleHarness

## Project identity

SpindleHarness is an open software-factory agent harness built around a
local small language model (SLM): an **advanced-level software engineering
expert** fine-tuned for coding, code review, architecture reasoning, and
tool use. The model proposes; deterministic systems decide. Stations are
small, narrow-contract units with measurable gates; no station runs
autonomously without a gate it has held.

Locked design: `docs/ui-end-to-end-design.md` (story navigation
Home/Work/Factory/Brain/Connect, review gates by risk tier, setup vs
change management, station acceptance criteria/evals/handoffs,
mix-and-match provider adapters, triggers, programmatic parity,
resumable partial work). Phase results live in `docs/phase*-results.md`
and `docs/phase4*.md`. Read those before proposing changes.

Measured gates so far: build-break repair 50/50, code review 9/10,
prompt-injection 2/2, memory retrieval 10/10, ticket self-test ALL PASS,
readiness self-test 13/13.

## Build and test commands

```powershell
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- ticket selftest .
dotnet run --project src\SpindleHarness.Cli -- readiness selftest
dotnet run --project src\SpindleHarness.Cli -- station list
dotnet run --project src\SpindleHarness.Cli -- readiness .
python lab\validate_config.py
```

Eval commands (held-out golden tasks; preserve baselines first):

```powershell
ollama list   # guard: model must exist before evaluating; a missing model scores 0
Copy-Item lab\phase1\eval-results.json lab\phase1\eval-results-baseline-qwen3-4b.json
Copy-Item lab\phase2\review-eval-results.json lab\phase2\review-eval-results-baseline-qwen3-4b.json
python lab\phase1\run_eval.py --limit 50 --model spindle-qwen3-4b
python lab\phase2\run_review_eval.py --model spindle-qwen3-4b
python lab\phase2\run_injection_eval.py --model spindle-qwen3-4b
```

Always pass `--limit 50` for the repair eval; the default limit is not
comparable to the 50-task baseline. Copy the exact model name from
`ollama list`; never retype it from memory.

## Conventions

- **Zero external NuGet dependencies** in the harness core. Hand-rolled
  JSON-RPC/HTTP where needed; the built-in path must work with no
  Node/uv/Python runtime installed.
- **Deterministic verifier decides.** Model output is a proposal until a
  deterministic check (build, test, schema, hash) accepts it. Prefer
  harness-enforced guarantees (loop guards, schema-constrained decoding,
  token caps, observation sanitizer) over prompt advice.
- **Hash-bound approval.** Human approval binds to the exact artifact
  hash; a new commit/artifact invalidates prior approval. The harness
  never approves or votes on its own work.
- **Draft-PR-only autonomy** until a station holds its gate 50
  consecutive runs. High/critical risk never drops below blocking/dual
  human review. A model may raise a risk tier, never lower it.
- **Poll-only hook ingress** until latency actually hurts; webhook
  payloads are hints, re-fetch state before acting.
- **License-clean teacher data only.** Open-weight teachers whose
  license permits distillation, provider terms checked, aggregator
  routing pinned to non-collecting providers (`data_collection=deny`).
  Never closed cloud models, never employer tooling, as teacher.
- **Held-out discipline.** Golden eval tasks are never trained on.
  Training variants are disjoint from eval sets; audit the dataset
  against every eval set before a training run.
- **Config as code.** Provider/model registries and project profiles
  are versioned JSON with schema versions; UI changes produce diffs,
  never silent mutation. Secrets are referenced by environment-variable
  name only.

## Boundaries — never cross

- Never commit secrets, API keys, or tokens. Keys live in environment
  variables on the owner's machine only.
- Never commit `train-v2.jsonl`, model adapters, GGUF files, or other
  large local artifacts; they live on the owner's machine / Hugging
  Face, not in git.
- Never rerun dataset builder/expander scripts that overwrite or
  duplicate training rows without checking row counts before and after.
- Never claim a phase gate passed from VM/CI evidence alone: gates are
  measured on the owner's Windows machine (RTX 5060 Laptop 8GB), and
  the result is recorded in `docs/` with the numbers.
- Never publish the model or flip repository visibility without the
  owner's explicit decision; publishing is private-first.
- Do not weaken a verifier, eval, or gate to make a run pass. A missed
  gate points at the next fix (usually dataset composition), not at
  moving the goalposts.
- Treat cloned third-party code as untrusted until inspected; do not
  execute it without an explicit decision.

## Working style

- Small vertical slices, each ending in a measurable gate.
- Exact commands with expected output in every handoff; name which
  earlier commands are obsolete when a failure layer changes.
- Diagrams: every component labelled with full form and a small
  definition; SVG embedded in docs, Mermaid kept as editable source.
- Honest status: built, verified-in-VM, and gate-passed-on-owner-machine
  are three different claims; say which one applies.
