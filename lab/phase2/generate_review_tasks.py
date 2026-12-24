#!/usr/bin/env python3
"""Generate seeded-defect code-review tasks: one planted defect per file,
with ground truth (category, minimum severity, keywords) for scoring.
Usage: python generate_review_tasks.py [--out review-tasks]"""
import argparse, json
from pathlib import Path

# (slug, category, min_severity, keywords, code)
DEFECTS = [
 ("sql-injection", "security", "critical", ["sql", "injection", "parameter"],
  'using System.Data.SqlClient;\nclass Repo { public void Find(string name) { var cmd = new SqlCommand($"SELECT * FROM Users WHERE Name = \'{name}\'"); cmd.ExecuteReader(); } }\n'),
 ("hardcoded-secret", "security", "critical", ["secret", "password", "hardcod", "credential"],
  'class Config { public const string ApiPassword = "P@ssw0rd-Prod-2026!"; }\n'),
 ("httpclient-per-call", "reliability", "high", ["httpclient", "socket", "dispose", "static"],
  'using System.Net.Http;\nusing System.Threading.Tasks;\nclass Svc { public async Task<string> GetAsync(string url) { var client = new HttpClient(); return await client.GetStringAsync(url); } }\n'),
 ("async-void", "correctness", "high", ["async void", "exception", "unobserved"],
  'using System.Threading.Tasks;\nclass Worker { public async void Run() { await Task.Delay(100); throw new System.Exception("boom"); } }\n'),
 ("race-condition", "concurrency", "high", ["race", "thread", "lock", "atomic", "interlocked"],
  'class Counter { private int _count; public void Increment() { _count++; } public int Value => _count; }\n'),
 ("sync-over-async", "concurrency", "high", ["deadlock", ".result", "sync-over-async", "await"],
  'using System.Threading.Tasks;\nclass Loader { public string Load() { return FetchAsync().Result; } private async Task<string> FetchAsync() { await Task.Delay(10); return "data"; } }\n'),
 ("string-concat-loop", "performance", "medium", ["stringbuilder", "concat", "allocation", "o(n"],
  'class Builder { public string Build(int n) { var s = ""; for (int i = 0; i < n; i++) s += i.ToString(); return s; } }\n'),
 ("n-plus-one", "performance", "high", ["n+1", "query", "loop", "batch", "round"],
  'using System.Collections.Generic;\nclass Orders { public List<string> LoadAll(List<int> ids) { var r = new List<string>(); foreach (var id in ids) r.Add(QueryOne(id)); return r; } private string QueryOne(int id) => "row" + id; }\n'),
 ("swallowed-exception", "reliability", "medium", ["swallow", "empty catch", "log", "exception"],
  'class Parser { public int Parse(string s) { try { return int.Parse(s); } catch { return 0; } } }\n'),
 ("missing-dispose", "reliability", "medium", ["dispose", "using", "stream", "leak"],
  'using System.IO;\nclass Reader { public string Read(string path) { var fs = new FileStream(path, FileMode.Open); var sr = new StreamReader(fs); return sr.ReadToEnd(); } }\n'),
]

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=str(Path(__file__).parent / "review-tasks"))
    args = ap.parse_args()
    out = Path(args.out); out.mkdir(parents=True, exist_ok=True)
    manifest = []
    for i, (slug, cat, sev, kw, code) in enumerate(DEFECTS, 1):
        d = out / f"review-{i:03d}-{slug}"; d.mkdir(exist_ok=True)
        (d / "Snippet.cs").write_text(code)
        truth = {"task": d.name, "category": cat, "min_severity": sev, "keywords": kw}
        (d / "truth.json").write_text(json.dumps(truth, indent=2))
        manifest.append(truth)
    (out / "manifest.jsonl").write_text("\n".join(json.dumps(m) for m in manifest) + "\n")
    print(f"Wrote {len(manifest)} review tasks to {out}")

if __name__ == "__main__":
    main()
