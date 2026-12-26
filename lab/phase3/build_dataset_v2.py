#!/usr/bin/env python3
"""Dataset v2: held-out-safe. Excludes golden repair tasks + seeded review
defects (the eval sets). Targets use exact station contracts:
repair {"root_cause","patched_file_content"}, review findings with
severity/category/title/evidence/fix/test."""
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

REPAIR_SYS = ('You are the build-break repair station. Reply ONLY with JSON '
              '{"root_cause": string, "patched_file_content": string} where '
              'patched_file_content is the complete corrected file.')
REVIEW_SYS = ('You are the code-review station. Reply ONLY with JSON '
              '{"findings":[{"severity","category","title","evidence","fix","test"}]}.')

# Repair: disjoint generated breaks (not golden tasks), full-file patches
for var, label in itertools.product(
        ["retries", "latency", "offset", "depth", "width", "height", "ratio", "quota"],
        ["Value is", "Now:", "Seen =", "Metric"]):
    broken = f'var {var} = 7;\nConsole.WriteLine($"{label} {{{var}");\n'
    fixed = f'var {var} = 7;\nConsole.WriteLine($"{label} {{{var}}}");\n'
    add(REPAIR_SYS, f"Build error CS1056/CS1002 in Program.cs:\n```csharp\n{broken}```",
        json.dumps({"root_cause": "Unclosed string-interpolation brace.",
                    "patched_file_content": fixed}), "repair-v2")
for name, wrong, right in [("total", "Totla", "Total"), ("count", "Cuont", "Count"),
                           ("name", "Nmae", "Name"), ("score", "Scroe", "Score")]:
    broken = f"var {name} = 1;\nConsole.WriteLine({wrong});\n"
    fixed = f"var {name} = 1;\nConsole.WriteLine({name});\n"
    add(REPAIR_SYS, f"Build error CS0103 '{wrong}' does not exist:\n```csharp\n{broken}```",
        json.dumps({"root_cause": f"Typo: {wrong} should be {name}.",
                    "patched_file_content": fixed}), "repair-v2")

# Review: disjoint variants, full finding schema
for cls, f in itertools.product(
        ["Aggregator", "Buffer", "Dispatcher", "Indexer", "Pool", "Sampler"],
        ["_seen", "_done", "_sent", "_read"]):
    add(REVIEW_SYS, f"Review:\n```csharp\nclass {cls} {{ private int {f}; public void Hit() {{ {f}++; }} }}\n```",
        json.dumps({"findings": [{"severity": "high", "category": "concurrency",
            "title": "Race condition on shared counter",
            "evidence": f"{f}++ is not atomic; concurrent Hit() loses updates.",
            "fix": f"Interlocked.Increment(ref {f})",
            "test": "Parallel Hit x10000; assert exact total."}]}), "review-v2")
for cls in ["Fetcher", "Loader", "Poller", "Syncer"]:
    add(REVIEW_SYS, f"Review:\n```csharp\nclass {cls} {{ public string Get(string u) => new HttpClient().GetStringAsync(u).Result; }}\n```",
        json.dumps({"findings": [
            {"severity": "high", "category": "reliability", "title": "HttpClient per call",
             "evidence": "New HttpClient per request exhausts sockets.",
             "fix": "IHttpClientFactory", "test": "Load test; no SocketException."},
            {"severity": "high", "category": "concurrency", "title": "Sync-over-async",
             "evidence": ".Result blocks and can deadlock under a sync context.",
             "fix": "async/await end to end", "test": "Call from UI context; no hang."}]}),
        "review-v2")

OUT.parent.mkdir(parents=True, exist_ok=True)
with open(OUT, "w") as fh:
    for e in ex:
        fh.write(json.dumps(e) + "\n")
print(f"Wrote {len(ex)} v2 examples: {dict(Counter(e['source'] for e in ex))}")
print("Held out (never trained): 50 golden repair tasks, 10 seeded review defects")

