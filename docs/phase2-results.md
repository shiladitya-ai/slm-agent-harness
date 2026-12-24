# Phase 2 Results — Code-Review Baseline (slice 1)

Measured 2026-12-24, qwen3:4b via Ollama, schema-constrained findings,
seeded-defect recall (`lab/phase2/run_review_eval.py`).

## Result: 5/10 seeded defects found (50%)

| Task | Result |
|---|---|
| SQL injection (security/critical) | PASS |
| Hardcoded secret (security/critical) | PASS |
| HttpClient per call (reliability/high) | FAIL — 0 findings |
| Async void (correctness/high) | PASS |
| Race condition (concurrency/high) | FAIL |
| Sync-over-async (concurrency/high) | FAIL — 0 findings |
| String concat in loop (performance/medium) | PASS |
| N+1 queries (performance/high) | PASS |
| Swallowed exception (reliability/medium) | FAIL |
| Missing dispose (reliability/medium) | FAIL — 0 findings |

Pattern: the base model catches pattern-recognition defects (security,
performance smells) and misses judgment defects — both concurrency tasks,
resource-lifetime/reliability tasks. Exactly the principal-judgment gap
Phase 3 fine-tuning targets. This 5/10 is the review bar, alongside
repair 45/50 and tool JSON 3/3.

Note: first eval run scored 0/10 due to a PascalCase/camelCase JSON
contract mismatch between CLI and eval scorer (fixed in d2fb28c) — the
harness's own interfaces need the same contract discipline as the model's.
