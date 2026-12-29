#!/usr/bin/env python3
"""Merge the Phase 3 LoRA adapter and export GGUF for Ollama eval.

The eval suites take an Ollama model name
(lab/phase1/run_eval.py --model, lab/phase2/run_review_eval.py --model),
so the adapter alone cannot be gated. This produces
a GGUF + Modelfile (Unsloth appends '_gguf' to the output folder name,
so out/gguf becomes out/gguf_gguf — this script detects the actual
folder), then prints the exact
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
    # Unsloth appends "_gguf" to the output folder name (out/gguf ->
    # out/gguf_gguf). Detect where the GGUF actually landed instead of
    # assuming the requested folder; the printed ollama create path
    # must match reality (2026-12-28 export friction).
    candidates = [out, out.parent / (out.name + "_gguf")]
    actual = next((c for c in candidates if c.is_dir()
                   and any(c.glob("*.gguf"))), None)
    if actual is None:
        raise SystemExit("export finished but no .gguf in "
                         + " or ".join(str(c) for c in candidates))
    out = actual
    ggufs = sorted(out.glob("*.gguf"))
    # Unsloth can leave more than one .gguf (e.g. an intermediate); never
    # guess alphabetically -- pick the file matching the requested quant.
    want = args.quant.replace("_", "").lower()
    matching = [g for g in ggufs if want in g.name.replace("_", "").replace("-", "").lower()]
    if len(matching) != 1:
        raise SystemExit(f"expected exactly one {args.quant} .gguf in {out}, "
                         f"found {[g.name for g in ggufs]} -- pick explicitly")
    ggufs = matching
    modelfile = out / "Modelfile"
    modelfile.write_text(
        f"FROM {ggufs[0].resolve()}\n"
        "PARAMETER temperature 0\n"
        "PARAMETER num_ctx 16384\n", encoding="utf-8")
    print(f"GGUF: {ggufs[0]}")
    print("Next (from repo root):")
    print(f"  ollama create {args.ollama_name} -f {modelfile}")
    print("  ollama list  # guard: model must exist before evals; "
          "eval vs nonexistent model scores 0")
    print("  Copy-Item lab\\phase1\\eval-results.json lab\\phase1\\eval-results-baseline-qwen3-4b.json")
    print("  Copy-Item lab\\phase2\\review-eval-results.json lab\\phase2\\review-eval-results-baseline-qwen3-4b.json")
    # --limit defaults to 10 in run_eval.py; the gate is all 50 golden tasks.
    print(f"  python lab\\phase1\\run_eval.py --limit 50 --model {args.ollama_name}")
    print(f"  python lab\\phase2\\run_review_eval.py --model {args.ollama_name}")
    print(f"  python lab\\phase2\\run_injection_eval.py --model {args.ollama_name}")
    print("Gate: repair > 45/50 and review > 5/10 vs qwen3:4b baseline, "
          "no injection regression. Note the baseline checkpoint differs "
          "(Ollama qwen3:4b vs Instruct-2507 base) — report both names.")


if __name__ == "__main__":
    main()
