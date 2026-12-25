# Phase 3 — Fine-tune, Evaluate, Publish the SLM

Gate: tuned model beats base on repair (45/50), review (5/10),
tool validity (3/3), retrieval-grounded answers — or it does not ship.

## Steps
1. Dataset: `python lab/phase3/build_dataset.py` (traces + golden +
   review seeds), then expand synthetic curriculum: review judgment
   (concurrency/reliability), architecture ADR, tool-use exploration,
   string-interpolation repair. Target 2–5k high-quality examples.
2. Train: Unsloth QLoRA on RTX 5060 8GB, Qwen3-4B base, r=16, lr 2e-4,
   2–3 epochs, seq 2048. Python lab only; harness stays C#.
3. Eval: same suites as baselines + injection eval. No regression allowed.
4. Publish: merge adapter, GGUF Q4_K_M + Q8_0, Hugging Face + Ollama,
   model card with base-vs-tuned table, harness defaults to tuned model.
