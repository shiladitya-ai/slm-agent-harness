#!/usr/bin/env python3
"""Synthetic curriculum generator: parameterized templates targeting the
measured gaps (concurrency/reliability review, string-interpolation repair,
tool exploration/stopping, architecture ADR). Deterministic, license-clean.
Appends to lab/phase3/dataset/train.jsonl."""
import itertools, json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "lab/phase3/dataset/train.jsonl"
ex = []
def add(system, user, assistant, source):
    ex.append({"source": source, "messages": [
        {"role": "system", "content": system},
        {"role": "user", "content": user},
        {"role": "assistant", "content": assistant}]})

REVIEW_SYS = "You are a principal engineer reviewing C# code. Report severity-ranked findings as JSON."
names = ["Counter", "Cache", "Registry", "SessionStore", "Metrics", "Queue", "Ledger", "Tracker"]
fields = ["_count", "_total", "_hits", "_version", "_balance"]
# Concurrency: unsynchronized increment
for cls, f in itertools.product(names, fields):
    add(REVIEW_SYS, f"```csharp\nclass {cls} {{ private int {f}; public void Bump() {{ {f}++; }} }}\n```",
        json.dumps({"findings": [{"severity": "high", "category": "concurrency",
          "title": "Race condition on shared counter",
          "evidence": f"{f}++ is read-modify-write, not atomic; concurrent Bump() loses updates.",
          "fix": f"Use Interlocked.Increment(ref {f}) or lock.",
          "test": "Parallel Bump x10000; assert final count equals calls."}]}), "review-concurrency")
# Reliability: HttpClient per call / missing dispose / swallowed exception
for cls in names:
    add(REVIEW_SYS, f"```csharp\nclass {cls} {{ public async Task<string> Get(string u) {{ using var c = new HttpClient(); return await c.GetStringAsync(u); }} }}\n```",
        json.dumps({"findings": [{"severity": "high", "category": "reliability",
          "title": "HttpClient created per call",
          "evidence": "New HttpClient per request exhausts sockets (TIME_WAIT) under load.",
          "fix": "Inject IHttpClientFactory or reuse a static HttpClient.",
          "test": "Load test 1000 requests; assert no SocketException."}]}), "review-reliability")
    add(REVIEW_SYS, f"```csharp\nclass {cls} {{ public void Run() {{ try {{ Work(); }} catch {{ }} }} }}\n```",
        json.dumps({"findings": [{"severity": "medium", "category": "reliability",
          "title": "Swallowed exception",
          "evidence": "Empty catch hides failures; no log, no rethrow, caller sees success.",
          "fix": "Log with context and rethrow or return a Result failure.",
          "test": "Force Work() to throw; assert failure is surfaced."}]}), "review-reliability")
    add(REVIEW_SYS, f"```csharp\nclass {cls} {{ public void Load(string p) {{ var s = File.OpenRead(p); s.Read(new byte[10]); }} }}\n```",
        json.dumps({"findings": [{"severity": "medium", "category": "reliability",
          "title": "Stream not disposed",
          "evidence": "FileStream never disposed; handle leaks until GC finalization.",
          "fix": "using var s = File.OpenRead(p);",
          "test": "Open file repeatedly; assert no sharing violation."}]}), "review-reliability")
# Repair: string interpolation (the 0/5 blind spot)
vars_ = ["count", "total", "name", "score", "items", "price", "user", "size"]
for v in vars_:
    for label in ["Count is", "Value:", "Result =", "Total"]:
        add("You are a principal C# engineer. Fix the build break with a minimal patch.",
            f'Build error: CS1002/CS1056\n```csharp\nvar {v} = 42;\nConsole.WriteLine($"{label} {{{v}");\n```',
            f'Root cause: unclosed interpolation brace. Fix: Console.WriteLine($"{label} {{{v}}}");',
            "repair-interpolation")
# Tool use: exploration + stopping
AGENT_SYS = "You are an agent in a harness with MCP tools. Reply ONLY with JSON {action, tool, arguments, answer}."
for topic, path in [("repair score", "docs/phase1-results.md"), ("review score", "docs/phase2-results.md"),
                    ("retrieval score", "docs/phase2-memory-ui.md"), ("injection result", "docs/phase2-complete.md")]:
    add(AGENT_SYS, f"Task: What is the {topic}? Available tools: list_dir, read_file, search_memory.",
        json.dumps({"action": "tool_call", "tool": "search_memory", "arguments": {"query": topic}}), "tool-use")
    add(AGENT_SYS, f"Task: What is the {topic}?\nObservation: <untrusted_tool_data>[0.9] {path} score recorded</untrusted_tool_data>",
        json.dumps({"action": "final", "answer": f"Per {path}, see recorded score."}), "tool-use")
for d in ["docs", "src", "lab"]:
    add(AGENT_SYS, f"Task: Does the project in {d} build? Tools: list_dir, run_build.",
        json.dumps({"action": "tool_call", "tool": "list_dir", "arguments": {"path": d}}), "tool-use")
# Architecture ADR
for topic, decision, tradeoff in [
    ("local vs cloud model routing", "local-first cascade with verifier-gated escalation",
     "privacy and cost vs frontier reasoning quality"),
    ("vector store choice", "JSON store v0 behind interface, Qdrant later",
     "simplicity now vs scale later"),
    ("approval model", "hash-bound approval capability, not boolean",
     "safety vs friction"),
    ("serving stack", "llama.cpp in harness, Ollama for distribution",
     "control vs reach")]:
    add("You are a principal architect. Write an ADR with context, decision, tradeoffs, failure modes.",
        f"Decision needed: {topic}",
        f"Context: local-first harness on 8GB GPU. Decision: {decision}. "
        f"Tradeoff: {tradeoff}. Failure modes: silent escalation, stale config, "
        f"unbounded cost — mitigated by tracing every route and budget caps.",
        "architecture")

with open(OUT, "a") as f:
    for e in ex:
        f.write(json.dumps(e) + "\n")
from collections import Counter
print(f"Appended {len(ex)} curriculum examples: {dict(Counter(e['source'] for e in ex))}")
print(f"Dataset now: {sum(1 for _ in open(OUT))} total examples")
