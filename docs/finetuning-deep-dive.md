# Fine-Tuning Deep Dive — Building Our Own SLM

Phase 3 of the [architecture](architecture.md). Sequence locked: Phase 2
(memory, MCP, code-review station) first, fine-tune after — but the dataset
that feeds it accumulates from Phase 1 traces onward.

![Fine-tuning flow](diagrams/finetune-flow.png)

## Why fine-tune at all

Three channels put new learnings into the system, in order of permanence:

1. **Context (instant, no training)** — RAG/memory (Phase 2): the harness
   retrieves knowledge and puts it in the prompt. This is where *facts*
   belong: APIs, codebase, docs. A 4B cannot memorize a knowledge base;
   it can read one.
2. **Fine-tuning (baked into weights)** — QLoRA on Qwen3-4B: behavior,
   formats, process, judgment. This is where *skill and expertise* belong.
3. **Harness rules (deterministic)** — policy, schemas, verifiers: things
   that must never depend on model mood.

Rule of thumb: **behavior in weights, facts in RAG, rules in the harness.**

## What fine-tuning actually is

The base model already knows language and code from pretraining.
Fine-tuning reshapes its behavior toward our task distribution: supervised
learning on examples — predict desired output tokens, measure cross-entropy
loss, backpropagate, nudge weights so desired outputs become more probable.
Over thousands of examples and 2–3 epochs, the model answers in our formats,
follows our process, and stops doing things we trained against (e.g. the
internal-monologue leakage measured in Phase 0).

## Why QLoRA (and why it fits in 8GB)

Full fine-tuning a 4B model needs weights + gradients + optimizer states
≈ 60GB+. QLoRA splits the problem:

- **Q (quantization):** base weights frozen, compressed to 4-bit NF4
  (~2.5GB). They never change.
- **LoRA (low-rank adapters):** beside each frozen matrix `W`, two small
  trainable matrices `A`, `B` approximate the update `ΔW ≈ B·A`. Rank
  r=16–32 → <1% of parameters train. Forward: `h = W·x + (α/r)·B·A·x`.
- Gradients update only `A`, `B`. Training fits the RTX 5060 8GB via
  Unsloth in the Python lab (`lab/`); the adapter file is tens of MB, so
  multiple skill adapters can be kept and swapped.

## The dataset is the real work

SFT examples are chat-formatted triples (system / user / assistant); loss is
computed **only on assistant tokens**. Sources:

- **Traces** — committed Phase 1/2 runs: broken code + compiler evidence →
  root cause → patch → verifier verdict. Failures relabeled with the
  correct fix (string-interpolation, 0/5 for the base model, is target #1).
- **Synthetic curriculum** — repair variants at scale, seeded-defect code
  reviews with severity labels, ADR drafting/critique, MCP tool calls with
  error recovery, requirements → design → acceptance-criteria traceability.
- **Principal judgment** — review comments and architecture tradeoffs in
  the owner's voice, encoded as examples.

License-clean only: synthetic and ours, never employer-internal code or data.
Quality beats quantity: ~3,000 clean, diverse, deduplicated examples beat
30,000 sloppy ones; 10% held out to detect overfitting.

## Teacher data vs examples vs golden prompts vs QLoRA training data

Think of it as school: **seed prompts ask, the teacher answers, validation
keeps examples, QLoRA trains on them, golden tasks grade the result.**

![Teacher data flow: seed prompts, teacher data, examples, QLoRA training data, with golden tasks held out for the gate](diagrams/teacher-data-flow.svg)

*What flows into training — and what must never enter it. Golden data
judges; teacher data teaches.*

- **Seed prompts** — scenario templates plus a seed matrix: "generate a C#
  build-break task about string interpolation, with the ideal repair in
  station JSON format." Not training data. The recipe, not the meal.
- **Teacher data** — raw output from the big teacher model (Qwen3-235B via
  OpenRouter, license-clean under Apache 2.0): a candidate task plus its
  ideal answer. Untrusted until validated — in the Dec 28, 2026 full run
  ~36% of teacher output was rejected by schema/contract checks. Rejection
  is the validator doing its job, not a failure.
- **Examples** — one validated row = one example: instruction/input → ideal
  output, schema-checked and deduplicated. The pilot kept 20 examples; the
  full run keeps 1,980 more.
- **QLoRA training data** — the final file the trainer consumes:
  `train-v2.jsonl`, 2,096 rows = 96 curated/curriculum examples + 2,000
  teacher examples, formatted as chat turns. QLoRA (Quantized Low-Rank
  Adaptation) trains only the small adapter on the 8GB GPU, computing loss
  against the ideal answers.
- **Golden prompts / golden tasks** — completely separate: the 50 repair +
  10 review tasks with known answers. The exam paper. **Never trained on** —
  training on them would fake the score, which was exactly the flaw in the
  old 177-example set (60 of its rows were the eval sets themselves). Golden
  tasks only judge the finished model against the baselines: repair 45/50,
  review 5/10.

That separation — teacher data teaches, golden data judges — is what makes
the Phase 3 gate honest: the model is graded on tasks it has never seen, so
an improved score means improved skill, not memorization.

## Key hyperparameters

| Knob | Typical | Meaning |
|---|---|---|
| rank r | 16–32 | adapter capacity |
| alpha | 2r | update scale |
| learning rate | 1e-4 – 2e-4, cosine decay | step size |
| epochs | 2–3 | more = memorization |
| sequence length | 2048 | plenty for our stations |
| batch | via gradient accumulation | fit VRAM |

## Risks

- **Catastrophic forgetting** — tune too hard, general ability degrades.
  LoRA's small footprint largely prevents this.
- **Overfitting to synthetic patterns** — holdout split + golden-task eval.
- **Wrong labels at scale** — one bad pattern becomes a habit; prefer
  verifier-labeled data wherever a deterministic check exists.

## Eval gate and publishing

Merge adapter → quantize GGUF Q4_K_M/Q8_0 → evaluate tuned vs base:
repair must beat **45/50** (Phase 1 baseline), review must beat base on
seeded defects, tool JSON must stay 3/3. No improvement, no ship. Publish
to Hugging Face (safetensors + GGUF) and Ollama with a model card showing
base-vs-tuned numbers; the harness then defaults to our model.

## The flywheel

Every future trace and failure becomes new training data; periodic retrain
behind the same eval gate; versioned releases, each provably better.
A later stage — DPO/preference tuning on chosen-vs-rejected patch pairs
from traces — can sharpen judgment further. SFT first.

## How this aligns with the principal-level objective

The repair test is the floor, not the ceiling — fixing a missing semicolon
is not principal work. It aligns four ways:

1. **Process decomposition** — a 4B cannot hold principal knowledge, but it
   can learn principal process: evidence first, root cause in one line,
   minimal change, submit to verification, iterate on feedback. Repair is
   that process in smallest verifiable form; review adds severity ranking,
   architecture adds ADR structure and failure modes. Same skeleton,
   rising judgment.
2. **Eval discipline** — "principal-level SLM" is marketing without a
   number. Base = 45/50 with a named weakness; the tuned model ships only
   if it beats the bar. That measurement rigor is itself a principal-level
   artifact.
3. **Traces as training data** — every committed run is a labeled example;
   the software-factory flywheel ("every failure teaches") runs on real,
   license-clean data from day one.
4. **Trust earned at small scope** — broader autonomy is granted to a
   *system* that demonstrated policy enforcement, hash-bound approval,
   budgets, and replayable traces, with the compiler as incorruptible judge.

Skip the floor, and the principal claim has nothing to stand on.
