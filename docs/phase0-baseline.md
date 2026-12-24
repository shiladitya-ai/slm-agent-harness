# Phase 0 — Baseline and Measurement

Goal: prove the base model runs well on the target hardware (RTX 5060 8GB,
32GB RAM) and record numbers every later phase is judged against.
No fine-tuning in Phase 0. No harness code yet — measurement only.

## Prerequisites

- NVIDIA driver with CUDA 12.8+ support (`nvidia-smi` works)
- Ollama installed (distribution path) and/or llama.cpp server (in-harness path)
- .NET SDK 8+ (golden-task verifier), Python 3.11+, git

Check everything at once (Windows PowerShell, from repo root):

```powershell
.\lab\phase0\check-env.ps1
```

## Steps

1. Pull the base model:
   ```powershell
   ollama pull qwen3:4b
   ollama run qwen3:4b "Say hello in one line."
   ```
2. Benchmark at 8K context (3 runs × 4 prompts: code repair, code review,
   tool-call JSON, architecture ADR):
   ```powershell
   python lab\phase0\benchmark.py --provider ollama --model qwen3:4b --context 8192
   ```
3. Repeat at 16K context to price the KV cache:
   ```powershell
   python lab\phase0\benchmark.py --provider ollama --model qwen3:4b --context 16384
   ```
4. (Optional, dual-serving comparison) Run llama.cpp server with the same
   GGUF and benchmark the OpenAI-compatible endpoint:
   ```powershell
   python lab\phase0\benchmark.py --provider openai --base-url http://localhost:8080 --model qwen3-4b
   ```
5. Generate the 50 synthetic C# build-break golden tasks:
   ```powershell
   python lab\phase0\generate_golden_tasks.py
   ```
   Each task folder has a broken `Program.cs`, a minimal project, and
   `task.json` with the expected fix and the deterministic verifier
   (`dotnet build` green, diff only in `Program.cs`).

Results land in `lab/phase0/results/` as timestamped JSON. Commit them —
they are the published baseline.

## Gate (Phase 0 → Phase 1)

- [ ] Base model runs locally at 8K and 16K context without OOM
- [ ] Median TTFT and tokens/sec recorded for both context sizes
- [ ] Peak VRAM recorded (target: model + KV cache comfortably under 8GB)
- [ ] Tool-call JSON validity measured (baseline for the fine-tune to beat)
- [ ] 50 golden tasks generated and spot-checked (broken before fix,
      build green after the expected fix)
- [ ] Serving default decided on evidence: Ollama vs llama.cpp in-harness
