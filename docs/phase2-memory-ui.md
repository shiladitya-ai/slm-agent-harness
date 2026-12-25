# Phase 2 — Memory/RAG + Interface v0 (slice 4)

## Memory/RAG

`MemoryStore`: Ollama embeddings (`nomic-embed-text`, CPU-friendly),
JSON-file vector store, cosine search over chunked `*.md`. Qdrant/SQLite
replace the store later behind the same interface.

```powershell
ollama pull nomic-embed-text
dotnet run --project src\SpindleHarness.Cli -- rag-index .
dotnet run --project src\SpindleHarness.Cli -- rag-query . "what is the phase 1 repair score"
```

## Interface UI

The React/TypeScript control plane is the destination; v0 is a thin
embedded dashboard served by the harness itself (HttpListener, no deps):

```powershell
dotnet run --project src\SpindleHarness.Cli -- ui .
# open http://localhost:5080/
```

Shows baselines, stations, recent traces; runs agent tasks via
`/api/agent`. The API shape is the contract the React UI will consume.

## Memory/RAG gate — PASSED 2026-12-24

- Indexed 52 chunks from workspace markdown (nomic-embed-text).
- Retrieval eval: **10/10 in top-5 (100%)** (`lab/phase2/run_rag_eval.py`).
- Agent loop with `search_memory` MCP tool answered the Phase 1 score
  question correctly with citation (45/50, 90%) in 3 steps — the same
  question it honestly failed before memory existed.
- Phase 2 status: review 5/10 measured, MCP verified, agent loop
  verified, memory/RAG verified. Remaining Phase 2 item:
  prompt-injection tests.
