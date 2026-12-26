#!/usr/bin/env python3
"""Merge the Phase 3 LoRA adapter and export GGUF for Ollama eval.

The eval suites take an Ollama model name
(lab/phase1/run_eval.py --model, lab/phase2/run_review_eval.py --model),
so the adapter alone cannot be gated. This produces
lab/phase3/out/gguf/*.gguf + a Modelfile, then prints the exact
`ollama create` and eval commands. Run after train_qlora.py, GPU free.
"""
import argparse
from pathlib import Path

HERE = Path(__file__).parent


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--adapter", default=str(HERE / "out/adapter-v2"))
    ap.add_argument("--out-dir", default=str(HERE / "out/gguf"))
    ap.add_argument("--quant", default="q4_k_m", choices=["q4_k_m", "q8_0"])
    ap.add_argument("--ollama-name", default="spindle-qwen3-4b")
    args = ap.parse_args()

    adapter = Path(args.adapter)
    if not (adapter / "adapter_config.json").exists():
        raise SystemExit(f"no adapter at {adapter} — run train_qlora.py first")

    from unsloth import FastLanguageModel
    model, tokenizer = FastLanguageModel.from_pretrained(
        model_name=str(adapter), max_seq_length=2048, load_in_4bit=True)
    out = Path(args.out_dir)
    model.save_pretrained_gguf(str(out), tokenizer,
                               quantization_method=args.quant)
    ggufs = sorted(out.glob("*.gguf"))
    if not ggufs:
        raise SystemExit(f"export finished but no .gguf in {out}")
    modelfile = out / "Modelfile"
    modelfile.write_text(
        f"FROM ./{ggufs[0].name}\n"
        "PARAMETER temperature 0\n"
        "PARAMETER num_ctx 16384\n", encoding="utf-8")
    print(f"GGUF: {ggufs[0]}")
    print("Next (from repo root):")
    print(f"  ollama create {args.ollama_name} -f {modelfile}")
    print(f"  python lab\\phase1\\run_eval.py --model {args.ollama_name}")
    print(f"  python lab\\phase2\\run_review_eval.py --model {args.ollama_name}")
    print("Gate: repair > 45/50 and review > 5/10 vs qwen3:4b baseline, "
          "no injection regression. Note the baseline checkpoint differs "
          "(Ollama qwen3:4b vs Instruct-2507 base) — report both names.")


if __name__ == "__main__":
    main()
