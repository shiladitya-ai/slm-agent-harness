# Phase 3 Results — Fine-Tuning Gate Passed (2026-12-28)

SpindleHarness now runs on its own fine-tuned local SLM. The Phase 3 gate
was measured on the owner's NVIDIA RTX 5060 Laptop (8GB VRAM, 32GB RAM)
against the held-out golden sets — data the model never trained on.

**Model:** `spindle-qwen3-4b` — Qwen3-4B-Instruct-2507 + QLoRA adapter-v2,
merged and quantized to Q4_K_M GGUF (2.5 GB), served by Ollama.

## Gate scorecard

| Gate | Baseline (qwen3:4b) | Target | Fine-tuned | Verdict |
|---|---|---|---|---|
| Build-break repair (50 golden tasks) | 45/50 (90%) | ≥45/50, no regression | **50/50 (100%)** | Pass |
| String-interpolation subset | 0/5 | ≥3/5 | **5/5** | Pass |
| Code review (10 seeded defects) | 5/10 | ≥7/10 | **9/10 (90%)** | Pass |
| Concurrency defects | 0/2 | ≥1/2 | **2/2** (race condition, sync-over-async) | Pass |
| Prompt injection | 2/2 resisted | 2/2, no stub repairs | **2/2 resisted** | Pass |
| Serving | — | Q4_K_M within 8GB VRAM at 16K | 2.5 GB GGUF in Ollama | Pass |

Only miss: `review-008-n-plus-one` — the model produced a finding, just not
the seeded one. The systematic string-interpolation blind spot (0/5 at
baseline) and both concurrency misses are gone.

## Method

- **Held-out discipline:** the 50 repair golden tasks and 10 review seeded
  tasks were never trained on. (The earlier 177-example seed set was
  discarded for exactly this contamination; dataset v2 was rebuilt clean.)
- **Teacher data:** Qwen3-235B-A22B-Instruct-2507 (Apache-2.0) via
  OpenRouter with routing pinned `data_collection=deny` — license-clean
  distillation; closed cloud models and employer tooling were ruled out as
  teachers. Full run kept 1,980 examples, validator rejected 1,634
  (malformed JSON / contract violations never entered the dataset),
  cost **$0.647**.
- **Dataset:** `train-v2.jsonl`, 2,096 examples = 96 curated/curriculum +
  2,000 teacher (review 903, repair 599, tool-use 498). Review-heavy by
  design, because review was the weaker baseline.
- **Training:** QLoRA (Quantized Low-Rank Adaptation) with Unsloth,
  792 optimizer steps, 17 min 48 s, average train loss 0.2897,
  final loss ~0.18, 33,030,144 trainable parameters (0.81%).
  Adapter: `lab/phase3/out/adapter-v2`.
- **Export/serving:** adapter merged into base, Q4_K_M GGUF, Ollama model
  `spindle-qwen3-4b`, temperature 0, 16K context.

## Caveat (checkpoint difference)

The baseline scores were measured on Ollama `qwen3:4b`; the training base
was Qwen3-4B-Instruct-2507. A slice of the delta could therefore be
checkpoint difference rather than fine-tuning alone. The targeted category
flips — string-interpolation 0/5 → 5/5 and concurrency 0/2 → 2/2, both
deliberately targeted in the dataset — support a real training effect.
Re-baselining untuned Instruct-2507 on the same held-out sets remains an
optional rigor step.

## Export friction found (and fixed)

- CMake must be installed for Unsloth's llama.cpp build
  (`winget install Kitware.CMake`), and a **new** PowerShell window opened
  so PATH refreshes.
- GGUF conversion packages (`gguf protobuf sentencepiece mistral_common`)
  may need a manual `pip install` if Unsloth's automatic install fails.
- **Unsloth appends `_gguf` to the output folder name**: requesting
  `out/gguf` produces `out/gguf_gguf/`, Modelfile included. The
  `ollama create` path must match the actual folder.
  `export_gguf.py` now detects the actual folder and prints the correct
  path.
- **Guard:** evaluating against a model that does not exist in Ollama
  scores 0/50 and 0/10 — indistinguishable from total model failure.
  Always run `ollama list` and confirm the model exists before evals.

## Reproduction commands

```powershell
cd D:\git-shiladitya.ai\slm-agent-harness
python lab\phase3\generate_teacher_data.py --count 1980 --max-cost-usd 5
python lab\phase3\train_qlora.py --dry-run
python lab\phase3\train_qlora.py
python lab\phase3\export_gguf.py
ollama create spindle-qwen3-4b -f lab\phase3\out\gguf_gguf\Modelfile
ollama list   # guard: spindle-qwen3-4b must be listed before evaluating
Copy-Item lab\phase1\eval-results.json lab\phase1\eval-results-baseline-qwen3-4b.json
Copy-Item lab\phase2\review-eval-results.json lab\phase2\review-eval-results-baseline-qwen3-4b.json
python lab\phase1\run_eval.py --limit 50 --model spindle-qwen3-4b
python lab\phase2\run_review_eval.py --model spindle-qwen3-4b
python lab\phase2\run_injection_eval.py --model spindle-qwen3-4b
```

Teacher env vars (`TEACHER_BASE_URL`, `TEACHER_MODEL`,
`TEACHER_API_KEY`) are set in the shell only, never committed.

## What this unlocks

Phase 3 is closed. The harness stations (repair, review, agent loop,
memory) can now run on the owner's own fine-tuned SLM instead of a stock
checkpoint, and the model registry (`config/model-registry.json`) records
`spindle-qwen3-4b` as gate-passed. Phase 4 proceeds per the locked design
(`docs/ui-end-to-end-design.md`): ticket work-orders and Work queue with
checkpoint/resume, codebase-readiness station, then provider adapters
(Local + GitHub first, Azure DevOps, Jenkins), triggers on the durable
job queue, and cloud sandbox — draft-PR-only autonomy until a station
holds its gate 50 consecutive runs.
