#!/usr/bin/env python3
"""Phase 2 review eval: seeded-defect recall. A task passes when a finding
matches the planted category (or a keyword) at >= minimum severity.
Usage: python lab/phase2/run_review_eval.py [--model qwen3:4b]"""
import argparse, json, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TASKS = ROOT / "lab" / "phase2" / "review-tasks"
CLI = ROOT / "src" / "SpindleHarness.Cli"
RANK = {"critical": 0, "high": 1, "medium": 2, "low": 3}

def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--model", default="qwen3:4b")
    args = ap.parse_args()
    subprocess.run(["dotnet", "build", str(CLI), "--nologo", "-v", "q"], check=True, capture_output=True, text=True)
    dll = CLI / "bin" / "Debug" / "net10.0" / "SpindleHarness.Cli.dll"
    tasks = sorted(p for p in TASKS.iterdir() if p.is_dir())
    results = []
    for task in tasks:
        truth = json.loads((task / "truth.json").read_text())
        proc = subprocess.run(["dotnet", str(dll), "review", str(task / "Snippet.cs"), "--json", "--model", args.model],
                              capture_output=True, text=True, timeout=300)
        try:
            findings = [{k.lower(): v for k, v in f.items()} for f in json.loads(proc.stdout).get("findings", [])]
        except Exception:
            findings = []
        def hit(f):
            text = (f.get("title","") + " " + f.get("evidence","") + " " + f.get("fix","")).lower()
            sev_ok = RANK.get(f.get("severity","low"), 9) <= RANK[truth["min_severity"]]
            return sev_ok and (f.get("category") == truth["category"] or any(k in text for k in truth["keywords"]))
        passed = any(hit(f) for f in findings)
        results.append({"task": task.name, "passed": passed, "findings": len(findings)})
        print(f"{'PASS' if passed else 'FAIL'}  {task.name}  ({len(findings)} findings)")
    passed = sum(r["passed"] for r in results)
    print(f"\nReview eval: {passed}/{len(results)} seeded defects found ({passed/len(results):.0%})")
    out = ROOT / "lab" / "phase2" / "review-eval-results.json"
    out.write_text(json.dumps({"model": args.model, "passed": passed, "total": len(results), "results": results}, indent=2))
    print(f"Wrote {out}")

if __name__ == "__main__":
    sys.exit(main())
