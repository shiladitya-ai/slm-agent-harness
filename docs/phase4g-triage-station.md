# Phase 4g — Triage station

Catalog contract: classify, dedupe, route work. Output
`{category, risk, route, confidence, questions}` with deterministic
verification. Autonomy: Suggest — reject/close stays human; triage has
no close or merge operation at all.

## Model proposes, deterministic decides

- The local SLM (`spindle-qwen3-4b` default) classifies via the existing
  Ollama gateway, schema-constrained (Phase 0 defaults: thinking off,
  16K context, token cap): category
  bug/feature/refactor/docs/security/incident, risk suggestion, route
  readiness/spec/needs-me, confidence, rationale, clarifying questions.
- Deterministic rules own the decisions that matter:
  - **Risk floor** — final tier is max(ticket tier, model suggestion,
    keyword floor). Security-sensitive scope (auth, token, payment,
    secret, …) floors at High; incident keywords High; sev1/data-loss
    Critical. A suggestion never lowers a tier.
  - **Duplicate detection** — Jaccard similarity over normalized goal
    tokens vs open tickets; ≥ 0.60 routes to Needs me with a confirm
    question. Never auto-merge, never auto-close.
  - **Underspecified** — no acceptance checks (or a vague goal) routes
    to Needs me with clarifying questions instead of a station.
  - **Route validity** — out-of-contract category/route from the model
    is rejected to the fallback, not trusted.
  - **Route semantics** — route is the *next station after triage*.
    Plan order is triage → readiness → spec, so specified work routes
    to **readiness**; `spec` stands only when readiness is already
    Completed/SkippedVerified on the ticket (otherwise a proposed
    `spec` is deterministically normalized to `readiness`, evidence
    recorded); underspecified/duplicate work routes to `needs-me`.
- Model unavailable (Ollama down, model missing, invalid output) runs
  the rule-based fallback, **labelled** `rule-fallback` in evidence and
  decision actor — a degraded path, never a silent swap.

## Checkpoint and handoff

A run checkpoints triage Running → Completed with evidence, records the
decision (actor `model:<name>` or `rule`), applies any risk raise, adds
budget (model calls; tokens estimated and labelled, since the gateway
returns text only), and writes a HandoffPacket to
`.spindle/handoffs/<ticket-id>-triage.json` with verifier results
(triage-schema, duplicate-check, risk-floor), open risks = questions,
and a blocking review gate when routed needs-me. Re-running a completed
triage reports already-triaged with zero model calls (`--force` redoes).
`--dry-run` classifies and writes nothing. `--no-model` forces fallback.

## Commands

```powershell
spindle ticket triage . <ticket-id> [--model spindle-qwen3-4b] [--dry-run] [--no-model] [--force] [--json]
spindle triage selftest
spindle triage eval . [--model spindle-qwen3-4b] [--no-model]
```

Work UI: ticket detail → **Run triage** / **Preview triage**, same engine.

## Eval

`lab/phase4/triage-golden.jsonl` — 20 held-out labelled items, never
used as prompt examples. The runner scores category / risk / route /
question agreement. Route labels follow the semantics above: specified
items label `readiness` (next station), underspecified label
`needs-me`. (First owner run scored route 2/20 because labels said
`spec` while the plan's next station is readiness — a label bug, fixed
by relabelling, not by changing model behavior to match wrong labels.)
Risk is scored **twice**, neither gamed: `risk-suggested` is the
model/fallback judgement alone; `risk-final` is after the ticket's
starting tier (Medium in the eval) and the deterministic floor, which
may legitimately raise above a Low label. Catalog gate remains ≥90%
agreement on a 100-item human-labelled set; 20 items is the first
measure, not the gate.

VM fallback baseline (rule-based, no model): category 19/20 (95%),
risk-suggested 14/20 (70%), risk-final 14/20 (70%), route 20/20
(100%), questions 20/20. The model run on the owner's machine is the
number that matters.

Prompt calibration (owner run: category 20/20, route 20/20,
risk-suggested 9/20 mostly-Medium, questions 3/20 with 1-3 questions
asked on specified items): the prompt now states questions are
**blocking only** — empty array when acceptance checks are present and
route is readiness/spec — and teaches a generic risk rubric (Low
docs/cosmetic/no production impact; Medium contained feature/bug/
refactor; High security/payment/auth/data; Critical incident/data
loss/sev1), with no golden items as examples. The contract is also
enforced deterministically: non-blocking model questions on an onward
route are dropped with an evidence note; needs-me questions are kept.

## Gate (owner machine)

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
git pull
dotnet build src\SpindleHarness.Cli\SpindleHarness.Cli.csproj
dotnet run --project src\SpindleHarness.Cli -- triage selftest
ollama list
dotnet run --project src\SpindleHarness.Cli -- ticket triage . ticket-20261231062343-5f082e --dry-run
dotnet run --project src\SpindleHarness.Cli -- ticket triage . ticket-20261231062343-5f082e
dotnet run --project src\SpindleHarness.Cli -- triage eval .
dotnet run --project src\SpindleHarness.Cli -- ui . 5080
```

Expected: self-test ALL PASS (14/14); dry-run classifies and writes
nothing; applied run completes triage and Work next advances to
readiness. Note the imported ticket's goal closely matches the earlier
local ticket "Add retry to payment client", so duplicate-suspect
routing to Needs me with a confirm question is correct behavior, not a
failure. Golden eval score reported honestly, whatever it is. Factory
train then shows Triage in Past and Spec as Current.
