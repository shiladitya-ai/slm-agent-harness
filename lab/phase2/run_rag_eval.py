#!/usr/bin/env python3
"""Retrieval eval: 10 known questions, correct source must be in top-5.
Run after: spindle rag-index .   (needs nomic-embed-text pulled)"""
import json, subprocess, sys
from pathlib import Path

CASES = [
    ("what is the phase 1 repair score", "phase1-results"),
    ("code review seeded defects found", "phase2-results"),
    ("how does fine tuning QLoRA work", "finetuning-deep-dive"),
    ("phase 0 baseline tokens per second VRAM", "phase0-results"),
    ("MCP server tools read_file list_dir", "phase2-mcp"),
    ("agent loop loop guard force final", "phase2-agent-loop"),
    ("market requirements gap table sandbox", "market-requirements"),
    ("architecture model router control plane", "architecture"),
    ("review station severity rubric", "phase2-review-station"),
    ("memory RAG embeddings cosine search", "phase2-memory-ui"),
]

def main():
    cli = Path("src/SpindleHarness.Cli/bin/Debug/net10.0/SpindleHarness.Cli.dll")
    if not cli.exists():
        subprocess.run(["dotnet", "build", "src/SpindleHarness.Cli"], check=True)
    passed = 0
    for query, expect in CASES:
        proc = subprocess.run(["dotnet", str(cli), "rag-query", ".", query],
                              capture_output=True, text=True, timeout=300)
        ok = expect in proc.stdout
        passed += ok
        print(f"{'PASS' if ok else 'FAIL'}  {query}  (expect {expect})")
        if proc.returncode != 0:
            print("  error:", (proc.stdout + proc.stderr).strip()[:300])
    print(f"\nRetrieval eval: {passed}/{len(CASES)} in top-5 ({passed/len(CASES):.0%})")
    Path("lab/phase2/rag-eval-results.json").write_text(
        json.dumps({"passed": passed, "total": len(CASES)}, indent=2))

if __name__ == "__main__":
    main()
