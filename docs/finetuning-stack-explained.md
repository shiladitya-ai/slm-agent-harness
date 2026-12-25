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
