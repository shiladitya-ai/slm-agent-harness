#!/usr/bin/env python3
"""Teacher-generated data via any OpenAI-compatible open-weight API.
Env: TEACHER_BASE_URL, TEACHER_API_KEY, TEACHER_MODEL.
Validates station JSON, dedupes, appends to train-v2.jsonl with provenance.
Usage: python generate_teacher_data.py --count 2000"""
import argparse, hashlib, json, os, urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "lab/phase3/dataset/train-v2.jsonl"
SEEDS = [
    ("review", "Invent a realistic C# snippet with one subtle concurrency or reliability defect, then review it."),
    ("repair", "Invent a C# file with one build break, then give root cause and complete corrected file."),
    ("architecture", "Pose a local-first agent-harness architecture decision and write the ADR."),
    ("tool", "Pose an agent task requiring one MCP tool call, then the correct JSON action."),
]
SYS = {"review": 'Reply ONLY JSON {"findings":[{"severity","category","title","evidence","fix","test"}]} plus a "code" field with the snippet.',
       "repair": 'Reply ONLY JSON {"broken_file","root_cause","patched_file_content"}.',
       "architecture": "Reply with ADR text: context, decision, tradeoffs, failure modes.",
       "tool": 'Reply ONLY JSON {"task","action","tool","arguments"}.'}

def call(kind, i):
    body = {"model": os.environ["TEACHER_MODEL"], "temperature": 0.8,
            "messages": [{"role": "system", "content": SYS[kind]},
                         {"role": "user", "content": SEEDS[[s[0] for s in SEEDS].index(kind)][1] + f" Variant {i}."}]}
    req = urllib.request.Request(os.environ["TEACHER_BASE_URL"].rstrip("/") + "/chat/completions",
        data=json.dumps(body).encode(),
        headers={"Authorization": "Bearer " + os.environ["TEACHER_API_KEY"],
                 "Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return kind, json.loads(r.read())["choices"][0]["message"]["content"]

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--count", type=int, default=2000)
    args = ap.parse_args()
    seen = set()
    if OUT.exists():
        for line in open(OUT):
            seen.add(hashlib.sha256(line.encode()).hexdigest())
    jobs = [(SEEDS[i % len(SEEDS)][0], i) for i in range(args.count)]
    kept = 0
    with ThreadPoolExecutor(max_workers=16) as pool, open(OUT, "a") as fh:
        for kind, text in pool.map(lambda j: call(*j), jobs):
            if kind in ("review", "repair", "tool"):
                try: json.loads(text)
                except Exception: continue
            row = {"source": f"teacher-{kind}",
                   "teacher": os.environ.get("TEACHER_MODEL", ""),
                   "messages": [{"role": "system", "content": SYS[kind]},
                                {"role": "user", "content": SEEDS[[s[0] for s in SEEDS].index(kind)][1]},
                                {"role": "assistant", "content": text}]}
            h = hashlib.sha256(json.dumps(row).encode()).hexdigest()
            if h in seen: continue
            seen.add(h); fh.write(json.dumps(row) + "\n"); kept += 1
    print(f"kept {kept} teacher examples; train-v2 total {sum(1 for _ in open(OUT))}")

if __name__ == "__main__":
    main()
