#!/usr/bin/env python3
"""Phase 0 baseline benchmark for SpindleHarness.

Measures a local model served by Ollama or any OpenAI-compatible server
(llama.cpp server): time-to-first-token, tokens/sec, peak VRAM (via
nvidia-smi when available), and tool-call JSON validity.

Stdlib only. Examples:
  python benchmark.py --provider ollama --model qwen3:4b --context 8192
  python benchmark.py --provider ollama --model qwen3:4b --context 16384
  python benchmark.py --provider openai --base-url http://localhost:8080 --model qwen3-4b
"""
import argparse, json, re, statistics, subprocess, sys, time, urllib.request
from datetime import datetime, timezone
from pathlib import Path

PROMPTS = {
    "code_repair": (
        "This C# code fails to build. Give the root cause in one line, then the minimal fixed code.\n"
        "```csharp\nusing System;\nclass Program { static void Main() { int total = \"42\"; "
        "Console.WriteLine(total + 1); } }\n```"
    ),
    "code_review": (
        "Review this C# method like a principal engineer. List findings by severity "
        "(critical/high/medium/low) with a fix and a test for each.\n"
        "```csharp\npublic async Task<string> GetAsync(string url) {\n"
        "  var client = new HttpClient();\n  return await client.GetStringAsync(url);\n}\n```"
    ),
    "tool_json": (
        'Reply with ONLY a JSON object, no markdown, matching exactly: '
        '{"tool": "run_build", "arguments": {"project": "<path>", "configuration": "Release"}} '
        'where <path> is "src/Harness/Harness.csproj".'
    ),
    "architecture": (
        "Draft a short ADR: should a local agent harness store run state in SQLite or Postgres? "
        "Include context, decision, alternatives, and consequences."
    ),
}

def vram_used_mib():
    try:
        out = subprocess.run(
            ["nvidia-smi", "--query-gpu=memory.used", "--format=csv,noheader,nounits"],
            capture_output=True, text=True, timeout=10)
        return int(out.stdout.strip().splitlines()[0])
    except Exception:
        return None

TOOL_SCHEMA = {
    "type": "object",
    "properties": {
        "tool": {"type": "string", "enum": ["run_build"]},
        "arguments": {"type": "object",
                      "properties": {"project": {"type": "string"},
                                     "configuration": {"type": "string"}},
                      "required": ["project", "configuration"]},
    },
    "required": ["tool", "arguments"],
}

def stream_ollama(base_url, model, prompt, context, think=False, max_tokens=1024, schema=None):
    body = json.dumps({
        "model": model, "stream": True, "think": think,
        "messages": [{"role": "user", "content": prompt}],
        "options": {"num_ctx": context, "temperature": 0.2, "num_predict": max_tokens},
    }).encode()
    if schema:
        payload = json.loads(body); payload["format"] = schema; body = json.dumps(payload).encode()
    req = urllib.request.Request(base_url.rstrip("/") + "/api/chat", data=body,
                                 headers={"Content-Type": "application/json"})
    start = time.perf_counter(); ttft = None; text = ""; eval_count = None; eval_ns = None
    with urllib.request.urlopen(req, timeout=600) as resp:
        for line in resp:
            if not line.strip():
                continue
            chunk = json.loads(line)
            piece = chunk.get("message", {}).get("content", "")
            if piece and ttft is None:
                ttft = time.perf_counter() - start
            text += piece
            if chunk.get("done"):
                eval_count = chunk.get("eval_count"); eval_ns = chunk.get("eval_duration")
    total = time.perf_counter() - start
    tps = (eval_count / (eval_ns / 1e9)) if eval_count and eval_ns else None
    return text, ttft, total, tps, eval_count

def stream_openai(base_url, model, prompt, context, think=False, max_tokens=1024, schema=None):
    if not think:
        prompt = prompt + " /no_think"
    body = json.dumps({
        "model": model, "stream": True, "think": think, "temperature": 0.2,
        "messages": [{"role": "user", "content": prompt}],
    }).encode()
    req = urllib.request.Request(base_url.rstrip("/") + "/v1/chat/completions", data=body,
                                 headers={"Content-Type": "application/json"})
    start = time.perf_counter(); ttft = None; text = ""; chunks = 0
    with urllib.request.urlopen(req, timeout=600) as resp:
        for raw in resp:
            line = raw.decode("utf-8", "ignore").strip()
            if not line.startswith("data:") or line == "data: [DONE]":
                continue
            delta = json.loads(line[5:])["choices"][0].get("delta", {})
            piece = delta.get("content") or ""
            if piece and ttft is None:
                ttft = time.perf_counter() - start
            if piece:
                chunks += 1
            text += piece
    total = time.perf_counter() - start
    gen = total - (ttft or 0)
    tps = chunks / gen if gen > 0 and chunks else None  # chunk≈token approximation
    return text, ttft, total, tps, chunks

def json_valid(text):
    cleaned = re.sub(r"^```(?:json)?|```$", "", text.strip(), flags=re.M).strip()
    try:
        obj = json.loads(cleaned)
        return obj.get("tool") == "run_build" and "arguments" in obj
    except Exception:
        return False

def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--provider", choices=["ollama", "openai"], default="ollama")
    ap.add_argument("--base-url", default=None, help="default: ollama http://localhost:11434, openai http://localhost:8080")
    ap.add_argument("--model", default="qwen3:4b")
    ap.add_argument("--context", type=int, default=8192)
    ap.add_argument("--runs", type=int, default=3)
    ap.add_argument("--out-dir", default=str(Path(__file__).parent / "results"))
    ap.add_argument("--max-tokens", type=int, default=1024, help="output token cap per call (harness budget)")
    ap.add_argument("--think", action="store_true", help="enable model thinking (default: off, harness baseline)")
    ap.add_argument("--dry-run", action="store_true", help="print prompts and exit (no server needed)")
    args = ap.parse_args()
    if args.dry_run:
        for name, prompt in PROMPTS.items():
            print(f"--- {name} ---\n{prompt}\n")
        return
    base_url = args.base_url or ("http://localhost:11434" if args.provider == "ollama" else "http://localhost:8080")
    stream = stream_ollama if args.provider == "ollama" else stream_openai
    results = []
    for name, prompt in PROMPTS.items():
        for run in range(1, args.runs + 1):
            before = vram_used_mib()
            text, ttft, total, tps, tokens = stream(base_url, args.model, prompt, args.context, think=args.think, max_tokens=args.max_tokens, schema=TOOL_SCHEMA if name == 'tool_json' else None)
            after = vram_used_mib()
            row = {"prompt": name, "run": run, "ttft_s": round(ttft, 3) if ttft else None,
                   "total_s": round(total, 3), "tokens_per_sec": round(tps, 2) if tps else None,
                   "output_tokens": tokens, "vram_before_mib": before, "vram_after_mib": after,
                   "json_valid": json_valid(text) if name == "tool_json" else None,
                   "response_chars": len(text), "response_sample": text[:400]}
            results.append(row)
            print(row)
    def med(key, prompt=None):
        vals = [r[key] for r in results if r[key] is not None and (prompt is None or r["prompt"] == prompt)]
        return round(statistics.median(vals), 3) if vals else None
    tool_rows = [r for r in results if r["prompt"] == "tool_json"]
    summary = {
        "timestamp_utc": datetime.now(timezone.utc).isoformat(),
        "provider": args.provider, "base_url": base_url, "model": args.model,
        "context": args.context, "runs_per_prompt": args.runs, "think": args.think,
        "median_ttft_s": med("ttft_s"), "median_tokens_per_sec": med("tokens_per_sec"),
        "peak_vram_mib": max([r["vram_after_mib"] for r in results if r["vram_after_mib"]] or [None]),
        "tool_json_validity": f"{sum(1 for r in tool_rows if r['json_valid'])}/{len(tool_rows)}",
        "results": results,
    }
    out_dir = Path(args.out_dir); out_dir.mkdir(parents=True, exist_ok=True)
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    safe_model = re.sub(r"[^A-Za-z0-9_.-]", "-", args.model)
    path = out_dir / f"baseline-{args.provider}-{safe_model}-ctx{args.context}-{'think' if args.think else 'nothink'}-{stamp}.json"
    path.write_text(json.dumps(summary, indent=2))
    print(f"\nSummary: median TTFT {summary['median_ttft_s']}s · median {summary['median_tokens_per_sec']} tok/s · "
          f"peak VRAM {summary['peak_vram_mib']} MiB · tool JSON {summary['tool_json_validity']}")
    print(f"Wrote {path}")

if __name__ == "__main__":
    main()
