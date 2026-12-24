# Phase 0 Results — qwen3:4b on RTX 5060 Laptop (8GB)

Measured 2026-12-23/24, Ollama 0.40.25, driver 616.56, 4 prompts × 3 runs
(code repair, code review, tool-call JSON, architecture ADR).
Raw JSON in `lab/phase0/results/`.

| Config | Median TTFT | Median tok/s | Peak VRAM | Tool JSON |
|---|---|---|---|---|
| 8K context, thinking ON (default) | 27.5s | 76.5 | 3798 MiB | 3/3 |
| 8K context, thinking OFF | 2.18s | 76.2 | 3798 MiB | 0/3 |
| 16K context, thinking OFF | 2.15s | 79.2 | 4966 MiB | 0/3 |
| 16K, thinking OFF + schema + 1024 cap | 2.09s | 89.0 | 4966 MiB | **3/3** |

## Findings

1. **Generation speed is usable**: ~76–79 tok/s median across configs;
   16K context costs +1168 MiB VRAM and no meaningful speed.
2. **Thinking mode dominates latency**: median TTFT 27.5s → 2.15s with
   thinking off. A 105-char tool-call JSON took 43–52s and 3.1–3.8K tokens
   with thinking on. Thinking is a per-station routing decision:
   on for architecture/review, off for tool calls and repairs.
3. **No-think trades latency for verbosity and format drift**: unbounded
   outputs (code review up to 46K chars / 10K tokens), and tool-JSON
   validity fell to 0/3 — the model explains/expands instead of emitting
   only the object. Prompting alone does not hold format at 4B.
4. **Harness controls are therefore mandatory, not optional**:
   output token caps per station, schema/grammar-constrained decoding for
   structured calls, temperature discipline, and validate-again-in-code.
   `benchmark.py` now defaults to thinking off, `--max-tokens 1024`, and a
   JSON Schema `format` constraint on the tool-call prompt.

## Gate status

- [x] Base model runs at 8K and 16K without OOM (peak 4966 MiB of 8151)
- [x] TTFT / tok/s / peak VRAM recorded at both context sizes
- [x] Tool-JSON validity measured (3/3 think, 0/3 no-think unconstrained)
- [x] Re-measure tool JSON with schema constraint + token cap: 3/3, 38 tokens, ~2.5s per call (vs 43–52s thinking-on, invalid no-think)
- [x] 50 golden tasks generated and committed (spot-check build-break/fix in Phase 1)
- [ ] Serving default decided (Ollama vs llama.cpp/LM Studio comparison)

## Phase 0 gate verdict (2026-12-24)

Passed for Phase 1 entry. Defaults locked on evidence: 16K context,
thinking off for tool/repair stations (on only where reasoning pays),
schema-constrained structured output, per-station token caps.
Remaining optional: LM Studio / Qwen3.5-9B serving comparison.
Note: even no-think, free-text answers leak internal monologue style
("Okay, the user wants...") and hit the token cap — Phase 1 prompt packs
must enforce answer-only structure, ideally schema-shaped outputs
for repair and review stations too.
