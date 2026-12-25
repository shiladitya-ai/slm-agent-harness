#!/usr/bin/env python3
"""QLoRA fine-tune Qwen3-4B on the harness dataset (Unsloth, 8GB-safe).
Smoke run first: --max-steps 20 proves the pipeline; full run after
dataset expansion. Adapter -> lab/phase3/out/adapter."""
import argparse, json
from pathlib import Path

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--max-steps", type=int, default=20)
    ap.add_argument("--epochs", type=float, default=3.0)
    ap.add_argument("--base", default="unsloth/Qwen3-4B-Instruct-2507-bnb-4bit")
    args = ap.parse_args()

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

    rows = [json.loads(l) for l in open(Path(__file__).parent / "dataset/train.jsonl")]
    texts = [tokenizer.apply_chat_template(r["messages"], tokenize=False) for r in rows]
    ds = Dataset.from_dict({"text": texts})
    print(f"dataset: {len(ds)} examples")

    trainer = SFTTrainer(model=model, tokenizer=tokenizer, train_dataset=ds,
        args=SFTConfig(per_device_train_batch_size=2, gradient_accumulation_steps=4,
            warmup_steps=5, max_steps=args.max_steps, num_train_epochs=args.epochs,
            learning_rate=2e-4, logging_steps=5, optim="adamw_8bit",
            weight_decay=0.01, lr_scheduler_type="linear", seed=3407,
            output_dir=str(Path(__file__).parent / "out"), report_to="none"))
    trainer.train()
    out = Path(__file__).parent / "out/adapter"
    model.save_pretrained(str(out)); tokenizer.save_pretrained(str(out))
    print(f"adapter saved to {out}")

if __name__ == "__main__":
    main()
