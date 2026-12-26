#!/usr/bin/env python3
"""Teacher-generated data via any OpenAI-compatible open-weight API (v2).

Fixes over v1 (b225a30), found in the 2026-12-26 pre-run audit:
- Training rows use the exact station contracts (same system prompts and
  user/assistant shapes as build_dataset_v2.py / expand_curriculum.py).
  v1 trained "invent a broken file" instead of "repair this broken file",
  and review targets carried an extra "code" field the station never emits.
- Strict schema validation (exact keys, types, severity enum). v1 accepted
  any parseable JSON; 2 of its 4 kept repair rows had corrupted key names
  (e.g. "patched_file<garbage>") and would have taught a broken contract.
- Diverse seed matrix (defect class x domain) instead of 4 prompts with
  "Variant i", which collapses to near-duplicates at 500/kind.
- Per-job error isolation + retry/backoff on 429/5xx/timeout; fail fast on
  402 (no credits). v1 died on the first HTTP error via pool.map.
- Resume-safe dedupe: v1 hashed existing file lines (with newline) against
  hashes of new rows (without), so cross-run dedupe never matched.
- OpenRouter routing pinned to providers that do not collect/train on data
  (provider.data_collection="deny"); --allow-data-collection opts out.
- max_tokens cap, usage/cost accounting, --max-cost-usd budget stop.
- --count is kept examples (with an attempts ceiling), not attempts.
- --purge-teacher drops existing teacher-* rows first (use once to remove
  the 10 v1 rows before the real run).

Env: TEACHER_BASE_URL, TEACHER_API_KEY, TEACHER_MODEL.
Usage: python generate_teacher_data.py --count 2000 --purge-teacher
"""
import argparse, hashlib, itertools, json, os, random, sys, time
import urllib.error, urllib.request
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "lab/phase3/dataset/train-v2.jsonl"

REPAIR_SYS = ('You are the build-break repair station. Reply ONLY with JSON '
              '{"root_cause": string, "patched_file_content": string} where '
              'patched_file_content is the complete corrected file.')
REVIEW_SYS = ('You are the code-review station. Reply ONLY with JSON '
              '{"findings":[{"severity","category","title","evidence","fix","test"}]}.')
ARCH_SYS = "You are a principal architect. Write an ADR: context, decision, tradeoffs, failure modes."
AGENT_SYS = "You are an agent in a harness with MCP tools. Reply ONLY with JSON {action, tool, arguments, answer}."

DOMAINS = ["order processing", "telemetry ingestion", "cache invalidation",
           "job scheduling", "file sync", "payment reconciliation",
           "search indexing", "notification dispatch", "inventory tracking",
           "session management", "report generation", "device polling"]
REVIEW_DEFECTS = ["race condition on shared state", "sync-over-async (.Result/.Wait)",
                  "async void", "HttpClient created per call",
                  "missing CancellationToken propagation", "unbounded retry without backoff",
                  "SQL string concatenation", "hardcoded secret",
                  "exception swallowed silently", "IDisposable not disposed",
                  "dictionary mutated during enumeration", "fire-and-forget Task",
                  "lock held across await", "DateTime.Now instead of UTC",
                  "missing ConfigureAwait in library code", "thread-unsafe lazy singleton"]
REPAIR_BREAKS = ["typo in identifier (CS0103)", "missing semicolon (CS1002)",
                 "unclosed string interpolation brace (CS1056)",
                 "wrong argument count (CS1501)", "type mismatch int/string (CS0029)",
                 "missing using directive (CS0246)", "interface member not implemented (CS0535)",
                 "inaccessible member (CS0122)", "missing return value (CS0161)",
                 "duplicate variable declaration (CS0128)",
                 "await in non-async method (CS4033)", "readonly field assigned outside ctor (CS0191)"]
ARCH_TOPICS = ["model routing local vs cloud", "context budget per station",
               "sandboxing generated code", "eval gate before publishing",
               "memory retrieval strategy", "tool permission model",
               "trace retention", "retry and budget policy",
               "dataset versioning", "serving quantization choice"]
TOOL_TASKS = ["find a config value", "check build status", "locate a trace",
              "list files in a directory", "search memory for a prior decision",
              "read a results file", "find where a symbol is defined",
              "check test outcomes"]

TEACHER_SYS = {
    "repair": ('Reply ONLY JSON {"broken_file","build_error","root_cause","patched_file_content"}. '
               'broken_file is a complete small C# file that fails to build for exactly the '
               'stated reason; build_error is the realistic compiler error line; '
               'patched_file_content is the complete corrected file, minimal change.'),
    "review": ('Reply ONLY JSON {"code","findings":[{"severity","category","title","evidence","fix","test"}]}. '
               'code is a realistic C# snippet containing exactly one subtle defect of the stated '
               'class; severity is one of critical/high/medium/low; evidence quotes the offending line.'),
    "architecture": ('Reply ONLY JSON {"decision_needed","adr"}. adr has Context, Decision, '
                     'Tradeoffs, Failure modes sections, grounded in a local-first agent harness on 8GB VRAM.'),
    "tool": ('Reply ONLY JSON {"task","tools","action","tool","arguments"}. tools is a list of '
             'available MCP tool names; action is "tool_call"; tool is one of tools; '
             'arguments is an object.'),
}

def seed_prompt(kind, rng):
    d = rng.choice(DOMAINS)
    if kind == "repair":
        return (f"Domain: {d}. Build break class: {rng.choice(REPAIR_BREAKS)}. "
                "Invent the file and its fix.")
    if kind == "review":
        return (f"Domain: {d}. Defect class: {rng.choice(REVIEW_DEFECTS)}. "
                "Invent the snippet and its review.")
    if kind == "architecture":
        return f"Topic: {rng.choice(ARCH_TOPICS)}. Pose the decision and write the ADR."
    return f"Task type: {rng.choice(TOOL_TASKS)} in {d}. Pose the task and the correct tool call."

def to_training_row(kind, obj, model):
    """Validate teacher object strictly; return station-format row or None."""
    if not isinstance(obj, dict):
        return None
    def strs(d, keys):
        return set(d) == set(keys) and all(isinstance(d[k], str) and d[k].strip() for k in keys)
    if kind == "repair":
        if not strs(obj, ["broken_file", "build_error", "root_cause", "patched_file_content"]):
            return None
        if obj["broken_file"].strip() == obj["patched_file_content"].strip():
            return None
        user = f"Build error {obj['build_error']} in Program.cs:\n```csharp\n{obj['broken_file']}```"
        assistant = json.dumps({"root_cause": obj["root_cause"],
                                "patched_file_content": obj["patched_file_content"]})
        system = REPAIR_SYS
    elif kind == "review":
        if set(obj) != {"code", "findings"} or not isinstance(obj["code"], str) \
                or not isinstance(obj["findings"], list) or not obj["findings"]:
            return None
        for f in obj["findings"]:
            if not isinstance(f, dict) or not strs(
                    f, ["severity", "category", "title", "evidence", "fix", "test"]):
                return None
            if f["severity"] not in ("critical", "high", "medium", "low"):
                return None
        user = f"Review:\n```csharp\n{obj['code']}```"
        assistant = json.dumps({"findings": obj["findings"]})
        system = REVIEW_SYS
    elif kind == "architecture":
        if not strs(obj, ["decision_needed", "adr"]):
            return None
        user, assistant, system = f"Decision needed: {obj['decision_needed']}", obj["adr"], ARCH_SYS
    else:  # tool
        if set(obj) != {"task", "tools", "action", "tool", "arguments"}:
            return None
        if not all(isinstance(obj[k], str) and obj[k].strip() for k in ("task", "action", "tool")):
            return None
        if not isinstance(obj["tools"], list) or obj["tool"] not in obj["tools"] \
                or not isinstance(obj["arguments"], dict):
            return None
        user = f"Task: {obj['task']} Tools: {', '.join(obj['tools'])}."
        assistant = json.dumps({"action": obj["action"], "tool": obj["tool"],
                                "arguments": obj["arguments"]})
        system = AGENT_SYS
    return {"source": f"teacher-{kind}", "teacher": model,
            "messages": [{"role": "system", "content": system},
                         {"role": "user", "content": user},
                         {"role": "assistant", "content": assistant}]}

def row_hash(row):
    return hashlib.sha256(json.dumps(
        [m["content"] for m in row["messages"]], sort_keys=True).encode()).hexdigest()

class NoCredits(Exception):
    pass

def call(kind, seed, args):
    body = {"model": os.environ["TEACHER_MODEL"], "temperature": 0.8,
            "max_tokens": args.max_tokens,
            "messages": [{"role": "system", "content": TEACHER_SYS[kind]},
                         {"role": "user", "content": seed}]}
    if "openrouter" in os.environ["TEACHER_BASE_URL"] and not args.allow_data_collection:
        body["provider"] = {"data_collection": "deny"}
    data = json.dumps(body).encode()
    last = None
    for attempt in range(4):
        req = urllib.request.Request(
            os.environ["TEACHER_BASE_URL"].rstrip("/") + "/chat/completions", data=data,
            headers={"Authorization": "Bearer " + os.environ["TEACHER_API_KEY"],
                     "Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                resp = json.loads(r.read())
            text = resp["choices"][0]["message"]["content"].strip()
            if text.startswith("```"):
                text = text.strip("`")
                text = text[text.find("{"):]
            cost = (resp.get("usage") or {}).get("cost") or 0.0
            return kind, json.loads(text), cost
        except urllib.error.HTTPError as e:
            if e.code == 402:
                raise NoCredits("402 Payment Required: add credits, then rerun "
                                "(kept rows are already saved; dedupe makes rerun safe)")
            last = e
            if e.code not in (429, 500, 502, 503):
                break
        except Exception as e:  # timeout, bad JSON, truncated output
            last = e
        time.sleep(2 ** attempt)
    raise RuntimeError(f"{kind}: {last}")

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--count", type=int, default=2000, help="kept examples to add")
    ap.add_argument("--max-attempts", type=int, default=0, help="default: 2x count")
    ap.add_argument("--max-tokens", type=int, default=1200)
    ap.add_argument("--max-cost-usd", type=float, default=5.0)
    ap.add_argument("--workers", type=int, default=16)
    ap.add_argument("--purge-teacher", action="store_true",
                    help="drop existing teacher-* rows before generating")
    ap.add_argument("--allow-data-collection", action="store_true",
                    help="do not pin OpenRouter to no-data-collection providers")
    ap.add_argument("--out", default=str(OUT))
    args = ap.parse_args()
    out = Path(args.out)
    max_attempts = args.max_attempts or args.count * 2

    rows = []
    if out.exists():
        rows = [json.loads(l) for l in open(out, encoding="utf-8") if l.strip()]
    if args.purge_teacher:
        kept_rows = [r for r in rows if not r.get("source", "").startswith("teacher-")]
        print(f"purged {len(rows) - len(kept_rows)} existing teacher rows")
        rows = kept_rows
        out.parent.mkdir(parents=True, exist_ok=True)
        with open(out, "w", encoding="utf-8") as fh:
            for r in rows:
                fh.write(json.dumps(r) + "\n")
    seen = {row_hash(r) for r in rows}
    model = os.environ.get("TEACHER_MODEL", "")

    kinds = ["review", "repair", "architecture", "tool"]
    rng = random.Random(20261226)
    kept = attempts = rejected = 0
    cost = 0.0
    job_iter = itertools.count()
    with open(out, "a", encoding="utf-8") as fh, \
            ThreadPoolExecutor(max_workers=args.workers) as pool:
        pending = {}
        def submit():
            i = next(job_iter)
            kind = kinds[i % len(kinds)]
            fut = pool.submit(call, kind, seed_prompt(kind, rng), args)
            pending[fut] = kind
        for _ in range(min(args.workers * 2, max_attempts)):
            submit()
        while pending and kept < args.count:
            fut = next(as_completed(pending))
            kind = pending.pop(fut)
            attempts += 1
            try:
                _, obj, c = fut.result()
                cost += c
                row = to_training_row(kind, obj, model)
                if row is None or row_hash(row) in seen:
                    rejected += 1
                else:
                    seen.add(row_hash(row))
                    fh.write(json.dumps(row) + "\n"); fh.flush()
                    kept += 1
                    if kept % 100 == 0:
                        print(f"kept {kept}/{args.count} attempts {attempts} "
                              f"rejected {rejected} cost ${cost:.3f}", flush=True)
            except NoCredits as e:
                for f in pending: f.cancel()
                print(f"STOP: {e}\nkept {kept} this run, cost ${cost:.3f}")
                sys.exit(2)
            except Exception as e:
                rejected += 1
                print(f"job failed ({e}); continuing", file=sys.stderr)
            if cost > args.max_cost_usd:
                for f in pending: f.cancel()
                print(f"STOP: cost ${cost:.3f} exceeded --max-cost-usd {args.max_cost_usd}")
                break
            if kept + len(pending) < args.count and attempts + len(pending) < max_attempts:
                submit()
    total = sum(1 for _ in open(out, encoding="utf-8"))
    print(f"kept {kept} teacher examples ({rejected} rejected/failed, {attempts} attempts, "
          f"cost ${cost:.3f}); train-v2 total {total}")

if __name__ == "__main__":
    main()
