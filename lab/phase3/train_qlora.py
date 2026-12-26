#!/usr/bin/env python3
"""QLoRA fine-tune Qwen3-4B on the harness dataset (Unsloth, 8GB-safe).

Defaults target the real Phase 3 run: dataset/train-v2.jsonl (held-out
evals excluded), epochs govern length, adapter -> lab/phase3/out/adapter-v2.
Smoke run: --max-steps 20. Validate without GPU: --dry-run.
The legacy contaminated set (dataset/train.jsonl, 177 rows incl. the
50 golden + 10 seeded evals) is refused unless --allow-legacy is passed.
"""
import argparse, json, sys
from collections import Counter
from pathlib import Path

HERE = Path(__file__).parent
# Sources that only exist in the contaminated v1 set / eval suites.
CONTAMINATED_SOURCES = {"repair-golden", "review-seeded", "golden", "seeded"}


def load_rows(path: Path, allow_legacy: bool):
    if path.name == "train.jsonl" and not allow_legacy:
        sys.exit(f"REFUSED: {path} is the legacy contaminated set "
                 "(contains held-out evals). Use train-v2.jsonl, "
                 "or pass --allow-legacy for a plumbing smoke test only.")
    if not path.exists():
        sys.exit(f"dataset not found: {path}")
    rows = [json.loads(l) for l in path.open(encoding="utf-8") if l.strip()]
    bad = [r for r in rows if r.get("source") in CONTAMINATED_SOURCES]
    if bad and not allow_legacy:
        sys.exit(f"REFUSED: {len(bad)} rows carry eval-suite sources "
                 f"{sorted({r['source'] for r in bad})}; gate would be contaminated.")
    for i, r in enumerate(rows):
        msgs = r.get("messages")
        if not msgs or msgs[-1].get("role") != "assistant":
            sys.exit(f"row {i}: missing messages or final assistant turn")
    return rows


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dataset", default=str(HERE / "dataset/train-v2.jsonl"))
    ap.add_argument("--max-steps", type=int, default=-1,
                    help="-1 = epochs govern (full run); 20 = smoke test")
    ap.add_argument("--epochs", type=float, default=3.0)
    ap.add_argument("--base", default="unsloth/Qwen3-4B-Instruct-2507-bnb-4bit")
    ap.add_argument("--out", default=str(HERE / "out/adapter-v2"))
    ap.add_argument("--allow-legacy", action="store_true")
    ap.add_argument("--dry-run", action="store_true",
                    help="validate dataset + print run plan, no GPU/training")
    args = ap.parse_args()

    rows = load_rows(Path(args.dataset), args.allow_legacy)
    sources = Counter(r.get("source", "?") for r in rows)
    eff_batch = 2 * 4  # per_device x grad_accum, as in smoke run
    steps = args.max_steps if args.max_steps > 0 else int(
        -(-len(rows) * args.epochs // eff_batch))
    print(f"dataset: {args.dataset} ({len(rows)} examples)")
    print(f"sources: {dict(sorted(sources.items()))}")
    print(f"plan: epochs={args.epochs} effective_batch={eff_batch} "
          f"optimizer_steps~{steps} adapter->{args.out}")
    if args.dry_run:
        print("dry-run OK (no training started)")
        return

    from unsloth import FastLanguageModel
    from datasets import Dataset
    from trl import SFTTrainer, SFTConfig

    model, tokenizer = FastLanguageModel.from_pretrained(
        model_name=args.base, max_seq_length=2048, load_in_4bit=True)
    model = FastLanguageModel.get_peft_model(
        model, r=16, lora_alpha=32, lora_dropout=0.0,
        target_modules=["q_proj", "k_proj", "v_proj", "o_proj",
                        "gate_proj", "up_proj", "down_proj"],
        use_gradient_checkpointing="unsloth", random_state=3407)

    texts = [tokenizer.apply_chat_template(r["messages"], tokenize=False)
             for r in rows]
    ds = Dataset.from_dict({"text": texts})

    trainer = SFTTrainer(model=model, tokenizer=tokenizer, train_dataset=ds,
        args=SFTConfig(per_device_train_batch_size=2, gradient_accumulation_steps=4,
            warmup_steps=5, max_steps=args.max_steps, num_train_epochs=args.epochs,
            learning_rate=2e-4, logging_steps=10, optim="adamw_8bit",
            weight_decay=0.01, lr_scheduler_type="linear", seed=3407,
            output_dir=str(HERE / "out"), report_to="none"))
    trainer.train()
    out = Path(args.out)
    model.save_pretrained(str(out)); tokenizer.save_pretrained(str(out))
    print(f"adapter saved to {out}")


if __name__ == "__main__":
    main()
