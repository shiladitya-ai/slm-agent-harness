#!/usr/bin/env python3
"""Phase 3 dataset builder v0: convert harness evidence into SFT examples.
Sources: golden repair tasks (broken -> fixed), seeded review tasks
(snippet -> findings), agent traces (task -> tool calls -> answer).
Output: lab/phase3/dataset/train.jsonl  {messages:[system,user,assistant]}
License-clean only: synthetic tasks + own traces. No internal code."""
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "lab/phase3/dataset"; OUT.mkdir(parents=True, exist_ok=True)
examples = []

def add(system, user, assistant, source):
    examples.append({"source": source, "messages": [
        {"role": "system", "content": system},
        {"role": "user", "content": user},
        {"role": "assistant", "content": assistant}]})

# Repair: golden tasks
for task in sorted((ROOT / "lab/phase0/golden-tasks").glob("task-*")):
    meta = json.loads((task / "task.json").read_text())
    broken = (task / "Program.cs").read_text()
    add("You are a principal C# engineer. Fix the build break with a minimal patch.",
        f"Build error category: {meta.get('category')}\n```csharp\n{broken}\n```",
        f"Root cause: {meta.get('expected_fix','')}", "repair")

# Review: seeded defects
for task in sorted((ROOT / "lab/phase2/review-tasks").glob("review-*")):
    truth = json.loads((task / "truth.json").read_text())
    snippet = (task / "Snippet.cs").read_text()
    add("You are a principal engineer reviewing C# code. Report severity-ranked findings.",
        f"```csharp\n{snippet}\n```",
        json.dumps({"findings": [{"severity": truth["min_severity"],
            "category": truth["category"], "title": truth["task"].split("-",2)[-1].replace("-"," ")}]}), "review")

# Agent traces
for trace in sorted((ROOT / ".spindle").glob("agent-trace-*.jsonl")) if (ROOT/".spindle").exists() else []:
    events = [json.loads(l) for l in trace.read_text().splitlines() if l.strip()]
    started = next((e for e in events if e["kind"] == "agent_started"), None)
    finished = next((e for e in events if e["kind"] == "agent_finished"), None)
    if started and finished:
        add("You are an agent in a harness with MCP tools.",
            started["data"]["task"], finished["data"].get("answer", ""), "agent-trace")

with open(OUT / "train.jsonl", "w") as f:
    for e in examples:
        f.write(json.dumps(e) + "\n")
from collections import Counter
print(f"Wrote {len(examples)} examples: {dict(Counter(e['source'] for e in examples))}")
print("Next: expand synthetic curriculum (review/architecture/tool-use), then Unsloth QLoRA.")
