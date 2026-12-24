# Phase 0 Lab — Baseline

Scripts for the Phase 0 baseline. Full runbook: [`docs/phase0-baseline.md`](../../docs/phase0-baseline.md).

- `check-env.ps1` — verify GPU/driver, .NET, Python, git, Ollama (Windows)
- `benchmark.py` — TTFT, tokens/sec, peak VRAM, tool-JSON validity against
  Ollama or any OpenAI-compatible server (llama.cpp). Stdlib only.
  `python benchmark.py --dry-run` prints the prompts without a server.
- `generate_golden_tasks.py` — 50 synthetic C# build-break tasks with a
  deterministic `dotnet build` verifier
- `results/` — timestamped baseline JSON (committed; this is the evidence)
