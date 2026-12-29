# The Fine-Tuning Stack, Explained

![Harness bigger picture, zoom on fine-tuning](diagrams/finetune-stack-zoom.png)

Bottom to top (hardware -> runtime -> framework -> technique -> optimizer):

1. **Blackwell** — RTX 5060 GPU architecture generation. New silicon needs
   new software builds.
2. **CUDA 12.8** — NVIDIA GPU runtime/API (the CLR for GPUs). First version
   with Blackwell support.
3. **Torch (PyTorch)** — ML framework: tensors + autograd, executes via
   CUDA. Install the cu128 build to match Blackwell.
4. **QLoRA** — technique: frozen 4-bit base model + trainable rank-16 LoRA
   adapters (~0.5% of params). Fits 4B training in 8GB VRAM.
5. **Unsloth** — optimization library: hand-written kernels, ~2x faster
   QLoRA, less VRAM. Wraps TRL/PEFT/bitsandbytes.

Flywheel: harness traces + curriculum -> dataset -> QLoRA adapter ->
merge -> GGUF -> publish (HF + Ollama) -> harness defaults to tuned SLM ->
better traces.

Where the dataset comes from — seed prompts, teacher data, validated
examples, and the held-out golden tasks that judge the result — is explained
in [Teacher data vs examples vs golden prompts vs QLoRA training
data](finetuning-deep-dive.md#teacher-data-vs-examples-vs-golden-prompts-vs-qlora-training-data).

## Glossary

- **GGUF** — **GPT-Generated Unified Format**. Single-file model format from
  the llama.cpp project (successor to GGML). Packs quantized weights +
  tokenizer + chat template + metadata into one `.gguf` file that
  llama.cpp, Ollama, and LM Studio load directly, memory-mapped, with
  partial GPU offload. Quantization levels (Q4_K_M, Q8_0) trade size for
  fidelity: Q4_K_M ~0.55 bytes/param (4B model ~2.5GB), Q8_0 ~1 byte/param.
  Training produces safetensors; publishing for local inference means
  converting to GGUF.
- **safetensors** — Hugging Face weight format; training/checkpoint side.
- **NF4** — 4-bit NormalFloat quantization used by QLoRA for the frozen base.
- **Adapter** — the small LoRA matrices training actually updates.
