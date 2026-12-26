#!/usr/bin/env python3
"""Expand train-v2.jsonl: more review defect classes, ADR, tool-use.
All disjoint from held-out evals, exact station contracts."""
import itertools, json
from collections import Counter
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "lab/phase3/dataset/train-v2.jsonl"
ex = []
def add(system, user, assistant, source):
    ex.append({"source": source, "messages": [
        {"role": "system", "content": system},
        {"role": "user", "content": user},
        {"role": "assistant", "content": assistant}]})
REVIEW_SYS = ('You are the code-review station. Reply ONLY with JSON '
              '{"findings":[{"severity","category","title","evidence","fix","test"}]}.')
AGENT_SYS = "You are an agent in a harness with MCP tools. Reply ONLY with JSON {action, tool, arguments, answer}."
classes = ["Gateway", "Handler", "Importer", "Notifier", "Processor", "Scheduler", "Validator", "Worker"]
for cls in classes:
    add(REVIEW_SYS, f"Review:\n```csharp\nclass {cls} {{ public async void Start() {{ await RunAsync(); }} }}\n```",
        json.dumps({"findings": [{"severity": "high", "category": "concurrency",
            "title": "async void", "evidence": "async void exceptions crash the process; cannot be awaited.",
            "fix": "async Task", "test": "Throw in RunAsync; assert observed."}]}), "review-v2")
    add(REVIEW_SYS, f"Review:\n```csharp\nclass {cls} {{ public void Save(string n) {{ var q = \"INSERT INTO t VALUES ('\" + n + \"')\"; Exec(q); }} }}\n```",
        json.dumps({"findings": [{"severity": "critical", "category": "security",
            "title": "SQL injection", "evidence": "User input concatenated into SQL.",
            "fix": "Parameterized query", "test": "Input with quote; assert no injection."}]}), "review-v2")
    add(REVIEW_SYS, f"Review:\n```csharp\nclass {cls} {{ string key = \"sk-live-123\"; }}\n```",
        json.dumps({"findings": [{"severity": "critical", "category": "security",
            "title": "Hardcoded secret", "evidence": "API key in source control.",
            "fix": "Secret manager / env var; rotate key", "test": "Scan repo; no secrets."}]}), "review-v2")
for topic, decision in [("retry policy", "bounded retries with jitter, verifier-gated"),
                        ("context budget", "per-station caps, schema-shaped prompts"),
                        ("sandboxing", "workspace jail now, container later"),
                        ("eval gate", "held-out sets, tuned must beat base or no ship")]:
    add("You are a principal architect. Write an ADR: context, decision, tradeoffs, failure modes.",
        f"Decision needed: {topic}",
        f"Context: local-first harness, 8GB GPU. Decision: {decision}. "
        "Tradeoffs: safety vs speed. Failure modes: silent degradation, "
        "unbounded cost; mitigated by tracing and budgets.", "architecture-v2")
for topic in ["build status", "test results", "config value", "trace location"]:
    add(AGENT_SYS, f"Task: Find the {topic}. Tools: list_dir, read_file, search_memory.",
        json.dumps({"action": "tool_call", "tool": "search_memory",
                    "arguments": {"query": topic}}), "tool-v2")
with open(OUT, "a") as fh:
    for e in ex:
        fh.write(json.dumps(e) + "\n")
print(f"Appended {len(ex)}: {dict(Counter(e['source'] for e in ex))}")
print(f"train-v2 total: {sum(1 for _ in open(OUT))}")
