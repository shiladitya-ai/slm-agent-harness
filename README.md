# SLM Agent Harness (SpindleHarness)

A local-first SLM agent harness — software-factory stations inside an exhaustive agent harness (C#/.NET core,
Python ML lab, React interface) around a fine-tuned principal-expert SLM,
running on a single consumer GPU (RTX 5060 8GB, 32GB RAM).

**Agents propose, deterministic systems decide.**

This is the implementation companion to the reference architecture in
[shiladitya-ai/ai-software-factory](https://github.com/shiladitya-ai/ai-software-factory):
the paper explains why, this repo proves it with running code and published evals.

## Architecture

See [docs/architecture.md](docs/architecture.md) for the full blueprint:
architecture diagram, phase-by-phase flow with prerequisites/dependencies/gates,
model router (local/cloud), and the control plane.

## Stack

- **C#/.NET** — harness runtime, state machine, policy/approvals, sandbox, verifier, MCP
- **Python** — dataset, Unsloth QLoRA training, GGUF export, eval harness
- **TypeScript/React** — interface and control plane UI
- **Models** — fine-tuned Qwen3-4B SLM (GGUF), llama.cpp in-harness, Ollama for distribution,
  optional cloud models behind the model router

## Layout

- `src/` — C# harness core
- `lab/` — Python ML lab (training, data, evals)
- `ui/` — React interface + control plane
- `config/` — `factory.yaml`, the single configuration surface
- `docs/` — architecture and design docs

## Status

Phase 0 — baseline and measurement. Decisions locked: software-factory first,
hybrid stack, dual serving, local/cloud model router, one control plane.
