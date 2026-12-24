# Phase 1 Results — Build-Break Repair Baseline

Measured 2026-12-24 on RTX 5060 Laptop, qwen3:4b via Ollama, harness
defaults from Phase 0 (thinking off, 16K context, schema-constrained
patch proposals, 1024-token cap, max 3 attempts, deterministic
`dotnet build` verifier). Raw data: `lab/phase1/eval-results.json`,
traces in `lab/phase1/traces/`.

## Result: 45/50 golden tasks fixed (90%)

| Category | Pass |
|---|---|
| missing-semicolon | 5/5 |
| wrong-type-assignment | 5/5 |
| missing-using | 5/5 |
| nullability | 5/5 |
| missing-await | 5/5 |
| interface-not-implemented | 5/5 |
| generic-constraint | 5/5 |
| linq-typo | 5/5 |
| access-modifier | 5/5 |
| string-interpolation | **0/5** |

The failure is systematic, not noise: every string-interpolation variant
(`Console.WriteLine($"Count is {count");` — unclosed interpolation brace)
defeats the base model within 3 attempts, while the other nine categories
are perfect. This is the Phase 3 fine-tune bar: a tuned SLM must beat
45/50, starting with this category.

## Gate status

- [x] Fixes agreed % of golden tasks: 90% (45/50)
- [x] Zero policy violations (only Program.cs writable, hash-bound approval)
- [x] Every run traced (JSONL per task, committed)
- [ ] Identifier-preservation guard (`must_preserve`) against degenerate
      stub patches in auto-approve eval mode
