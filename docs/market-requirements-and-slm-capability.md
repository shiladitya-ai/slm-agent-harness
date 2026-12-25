# Market Requirements vs SpindleHarness — and SLM Capability

## What market-standard agentic harness / software factory requires

Functional: task intake (issue/PR/chat) → plan with acceptance criteria →
context engineering (repo map, code index: embeddings + symbols + grep) →
agent loop (plan/act/observe) with tools (file, shell, search, web, MCP) →
sandboxed execution (container/microVM, no secrets, network policy) →
deterministic verification gates cheapest-first (structure, compile, tests,
secret scan, guardrails, eval score) → self-repair from verifier feedback →
PR with evidence → human approval for risky actions → traces/cost/observability
→ evals as regression gates (SWE-bench-style) → memory (AGENTS.md, episodic)
→ model routing/cost budgets → multi-agent roles with contracts
(planner/architect/builder/reviewer/verifier) → governed delivery
(CI/CD, supply-chain, rollback) at enterprise scale.

Technical: structured outputs/tool schemas, permission modes + allowlists,
hooks on lifecycle events, context compaction, checkpoint/resume, streaming
+ steer/stop, secrets from vault at runtime, policy as code, audit log.

## Gap table (2026-12-24)

| Capability | Market standard | SpindleHarness today |
|---|---|---|
| Agent loop + tools | plan/act/observe, MCP | ✅ loop, MCP client/server, guards |
| Verification gates | compile/test/scan/eval | ✅ build verifier; scan/eval partial |
| Evals | task suites, regression gate | ✅ repair 45/50, review 5/10, tool 3/3 |
| Approvals/policy | permission modes, audit | ✅ hash-bound approval; audit=traces |
| Memory/RAG | code index, AGENTS.md | ⚠️ doc RAG v0; no symbol index yet |
| Sandbox | container/microVM | ⚠️ workspace jail only |
| Model routing | local/cloud, budgets | ✅ config + router modes |
| Streaming/steer | live progress, stop | ❌ request/response only |
| Multi-agent roles | planner→verifier pipeline | ❌ single agent (Phase 4) |
| PR/CI integration | branch+PR+evidence | ❌ Phase 4 |
| Fine-tuned own SLM | rare differentiator | 🎯 Phase 3 — the moat |

## SLM capability today (qwen3:4b base, RTX 5060 8GB)

- Speed: ~76–89 tok/s, TTFT ~2.1s thinking-off, 16K context in 5.0GB VRAM.
- Repair: 45/50 (90%) compiler-verified; blind spot string-interpolation 0/5.
- Review: 5/10 seeded defects; security/performance yes, concurrency no.
- Tool use: schema JSON 3/3; loop completes with harness guards;
  exploration judgment weak (path discovery, when to stop).
- Verdict: strong narrow-station worker, weak autonomous judge — exactly
  what harness determinism + Phase 3 fine-tuning are for.
