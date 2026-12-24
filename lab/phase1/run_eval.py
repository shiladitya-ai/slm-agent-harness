#!/usr/bin/env python3
"""Phase 1 eval: run the repair station over golden tasks in temp copies.
Usage: python lab/phase1/run_eval.py [--limit 10] [--model qwen3:4b]
Gate: report pass rate; zero policy violations; every run traced (traces are
copied out of the temp dirs into lab/phase1/traces/ before cleanup)."""
import argparse, json, shutil, subprocess, sys, tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TASKS = ROOT / "lab" / "phase0" / "golden-tasks"
CLI = ROOT / "src" / "SpindleHarness.Cli"
TRACES = ROOT / "lab" / "phase1" / "traces"

def build_cli() -> Path:
    """Build once, run the dll per task. `dotnet run` per task rebuilds the
    CLI every time and muddies per-task timing."""
    subprocess.run(["dotnet", "build", str(CLI), "-c", "Release", "--nologo", "-v", "q"],
                   check=True, capture_output=True, text=True)
    dll = CLI / "bin" / "Release" / "net10.0" / "SpindleHarness.Cli.dll"
    if not dll.exists():
        raise SystemExit(f"CLI dll not found at {dll} after build")
    return dll

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--limit", type=int, default=10)
    ap.add_argument("--model", default="qwen3:4b")
    args = ap.parse_args()
    if not TASKS.is_dir():
        raise SystemExit(f"No golden tasks at {TASKS} - run lab/phase0/generate_golden_tasks.py first")
    tasks = sorted(p for p in TASKS.iterdir() if p.is_dir())[: args.limit]
    if not tasks:
        raise SystemExit(f"No golden task directories under {TASKS}")
    dll = build_cli()
    TRACES.mkdir(parents=True, exist_ok=True)
    results = []
    for task in tasks:
        with tempfile.TemporaryDirectory() as tmp:
            work = Path(tmp) / task.name
            shutil.copytree(task, work)
            try:
                proc = subprocess.run(
                    ["dotnet", str(dll), "repair", str(work), "--yes", "--model", args.model],
                    capture_output=True, text=True, timeout=600)
                passed, detail = proc.returncode == 0, proc.stdout.strip().splitlines()[-1] if proc.stdout.strip() else proc.stderr[-300:]
            except subprocess.TimeoutExpired:
                passed, detail = False, "timeout after 600s"
            trace_dir = work / ".spindle"
            if trace_dir.is_dir():
                shutil.copytree(trace_dir, TRACES / task.name, dirs_exist_ok=True)
            results.append({"task": task.name, "passed": passed, "detail": detail})
            print(f"{'PASS' if passed else 'FAIL'}  {task.name}  {detail}")
    passed = sum(r["passed"] for r in results)
    print(f"\nEval: {passed}/{len(results)} golden tasks fixed ({passed/len(results):.0%})")
    out = ROOT / "lab" / "phase1" / "eval-results.json"
    out.write_text(json.dumps({"model": args.model, "passed": passed, "total": len(results), "results": results}, indent=2))
    print(f"Wrote {out}; traces in {TRACES}")

if __name__ == "__main__":
    sys.exit(main())
