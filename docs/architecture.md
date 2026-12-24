# Local SLM Agent Harness — Architecture Blueprint

Owner: Shiladitya Srivastava · Hardware: NVIDIA RTX 5060, 8GB VRAM · Draft: 2026-12-23

## Vision

Publish two artifacts together:
1. **My SLM** — a fine-tuned 3–4B open-weight model (Qwen3-4B-Instruct base, Apache 2.0), published as merged safetensors + GGUF (Q4_K_M / Q8_0) on Hugging Face and Ollama.
2. **My agent harness** — a local-first agent runtime + interface built around that model, where the harness (deterministic software) compensates for the small model's limits (probabilistic reasoning).

Design principle: **the model proposes, the harness disposes.** Every consequential action passes schema validation, a permission gate, a sandbox, and a verifier before it counts as done.

## Why this fits 8GB

- Only inference needs the GPU. The harness, UI, memory, tools, sandbox, and observability run on CPU/RAM.
- 4B at Q4_K_M ≈ 2.5GB weights, leaving room for an 8K–16K KV cache. An 8B Q4 model is a stretch goal, not the default.
- One active model call at a time: multi-agent roles are serialized through a queue, or implemented as LoRA adapters / role prompts on the same base.
- Embeddings run on CPU (small model) so they never compete with the SLM for VRAM.

## Component map (exhaustive target)

### 1. Interface
- Web UI (React) + CLI sharing one API
- Screens: Chat/Task, Plan & timeline, Tool calls, Approvals inbox, Memory/Knowledge, Models, Evals, Traces, Settings/Permissions
- Streaming tokens, stop/pause/resume, diff view for file edits, approval cards for consequential actions

### 2. Agent runtime / orchestrator
- Agent loop: assemble context → call model → parse action → permission gate → sandboxed execution → observation → repeat until stop condition or budget
- Patterns: ReAct, plan-and-execute, router, supervisor/worker, verifier/critic
- Checkpointing and resumable runs; step, token, time, and tool-call budgets

### 3. Model gateway
- One abstraction over providers (`IChatClient` in .NET): my SLM via Ollama/llama.cpp (OpenAI-compatible), optional cloud fallback for hard steps
- Structured output enforced by JSON Schema / grammar-constrained decoding, then validated again in code — schema guarantees shape, not truth
- Retry with repair prompt on invalid tool calls; temperature/policy per role

### 4. Context engineering
- Versioned system prompts and role prompts
- Context budget manager: what enters the prompt, truncation, summarization/compaction, pinned facts
- Repo/project memory files (AGENTS.md-style) loaded deterministically

### 5. Memory & knowledge
- Working memory (current run state), episodic memory (past runs), semantic memory (facts/preferences), procedural memory (skills/playbooks)
- Local RAG: ingestion, chunking, CPU embeddings, hybrid vector + BM25 search, reranking, citations
- Store: SQLite for state, Qdrant or pgvector for vectors

### 6. Tools & MCP
- MCP client: discover and call tools from any MCP server; also publish my own MCP server
- Built-in tools: files, shell (sandboxed), code search/edit, build/test, browser, HTTP, calendar/tasks
- Tool registry with JSON Schemas, risk tiers (read / write / consequential), timeouts, idempotency keys

### 7. Execution boundary / sandbox
- Docker/WSL sandbox for shell and code; filesystem allowlists; network policy per task
- Deterministic verifiers: build, tests, linters, schema checks — a PR/task never grades itself

### 8. Guardrails & governance
- Permission gate: allowlist, ask-first, or deny per tool and risk tier; human-in-the-loop approvals bound to the exact action
- Prompt-injection defenses on tool results, PII/secret redaction, audit log of every decision

### 9. Observability
- OpenTelemetry traces for every model call, tool call, and decision; local Langfuse or equivalent
- Metrics: latency, tokens/sec, tool success rate, retries, task completion, VRAM headroom

### 10. Evals
- Golden task suite (start: 50–100 tasks in the chosen niche), trajectory scoring, tool-call validity
- Regression gate: a new model/adapter/prompt ships only if it beats the previous version on the suite
- Base-vs-tuned and harness-on-vs-off comparisons, published with the model card

### 11. Training flywheel
- Consented trace collection → failure labeling → SFT/DPO dataset → QLoRA retrain (Unsloth, Python) → eval gate → publish new GGUF version
- This loop is the moat: the harness generates the data that makes my SLM better at my niche

### 12. Packaging & distribution
- Docker Compose one-command local stack; Ollama Modelfile; Hugging Face model + GGUF repos
- Config profiles: fully offline, local + cloud fallback, developer mode

## Recommended stack

| Layer | Choice | Why |
|---|---|---|
| Harness | C#/.NET, Microsoft Agent Framework + Microsoft.Extensions.AI | His strength; 1.0 since Apr 2026, MCP/A2A, checkpointing, HITL, Ollama connector |
| Model serving | Ollama (simple) or llama.cpp server (grammar control) | OpenAI-compatible, GGUF, tool calling |
| UI | React + TypeScript | Fast iteration, streaming, diff/trace views |
| State / vectors | SQLite + Qdrant | Local-first, zero-admin |
| Training | Python + Unsloth (QLoRA) | Best 8GB fine-tuning path; separate from harness |
| Observability | OpenTelemetry + Langfuse (local) | Traces without cloud dependency |

Alternative: Python + LangGraph if ecosystem speed matters more than .NET depth. Recommendation: .NET harness — it differentiates the project and matches his Principal narrative.

## Phased roadmap (do not build exhaustive v1)

- **Phase 0 — Model proof (days):** fine-tune Qwen3-4B on a narrow niche dataset, export GGUF, run in Ollama, measure vs base on 50 golden tasks.
- **Phase 1 — MVP harness (1–2 weeks of evenings):** chat UI, agent loop, model gateway, 5–8 tools (files, shell sandbox, code search, build/test), approvals, traces, eval runner.
- **Phase 2 — Memory + MCP (next):** RAG, episodic/semantic memory, MCP client + own MCP server, context compaction.
- **Phase 3 — Exhaustive:** multi-agent roles, scheduler/triggers, guardrail policies, eval dashboard, training flywheel automation, packaging/publishing.

## Honest limits

- A 4B SLM will not match frontier models on open-ended long-horizon planning. The harness narrows the task, constrains outputs, verifies deterministically, and retries — that is how reliability is earned at this size.
- Concurrency is 1 model call at a time on 8GB; parallel agents queue.
- Long context is expensive in KV cache; design for 8K–16K working context with retrieval and compaction, not 128K dumps.
- Never train on employer-internal code or data; publish only with a license-clean base and dataset.

## Review notes (2026-12-23)

### Solid as drafted
- Model/harness split: deterministic harness compensates for probabilistic 4B model
- 8GB fit: only inference on GPU; serialized model calls; CPU embeddings
- Eval regression gate + training flywheel as the differentiation loop
- .NET harness recommendation matches owner's depth and Principal narrative

### Gaps to close before building
- No niche/domain chosen yet — dataset, tools, and golden tasks all depend on it
- No API contracts or data model (run, step, tool call, approval, trace schemas)
- No measured VRAM/latency budget (tokens/sec, KV cache at 8K/16K, time-to-first-token targets)
- Serving choice undecided: Ollama (simple) vs llama.cpp server (grammar/template control)
- Cloud fallback policy undecided: fully-local purity vs local-first with escalation
- Windows friction unaddressed: WSL2 + Docker sandbox, GPU passthrough, file paths
- Security threat model is sketched, not specified (injection via tool results, secret handling, network egress)
- Dataset licensing/provenance plan missing; synthetic-data source terms must be checked
- Multi-agent is in the exhaustive target but should stay out until single-agent evals pass

### Open decisions (in order)
1. Niche/domain for the SLM + harness
2. Harness stack: .NET Agent Framework (recommended) vs Python LangGraph
3. Serving: Ollama vs llama.cpp server
4. Local-only vs local-first with cloud fallback
5. Interface scope for MVP: web UI first, CLI first, or both thin
6. Publish audience: personal portfolio, open-source community, or product seed

## Synthesis with Copilot's plan + owner's GitHub (2026-12-23)

Owner's GitHub: https://github.com/shiladitya-ai/ — `ai-software-factory` is a published
vendor-neutral reference architecture/paper. This harness should be positioned as its
**local implementation companion**, not a generic chatbot/agent OS:
- Paper tenets become harness requirements: agents propose / deterministic systems decide,
  small stations with narrow contracts, validation before autonomy, every failure teaches,
  token optimizer + model-call reducer, standard interfaces (git, CI, MCP, AGENTS.md, OTel).
- First station should be a bounded, verifiable workload from the paper: build-break repair
  (then flaky-test repair, dependency/CVE upgrades, lint debt), starting with C#/.NET repos.

Adopted from Copilot's plan:
- Explicit agent state machine (CREATED/RUNNING/WAITING_FOR_TOOL/WAITING_FOR_APPROVAL/
  VERIFYING/COMPLETED/FAILED/CANCELLED) and BudgetManager
- Acceptance test per phase; P0–P3 priorities; read-only tools first
- Language/project plugins (detect project, build/test/analyze commands) — later, not v1
- Model independence: harness works with other local models; SLM works outside harness
- Definition-of-done checklist; baseline evals before any fine-tuning

Corrected / rejected from Copilot's plan:
- Identity premise wrong: owner is a Principal SWE at Microsoft (C#/.NET, Semantic Kernel,
  MCP, agentic platforms), not a Java/Spring Boot senior developer — no Java-first stack
- Stack flip-flop (Java → Python) unresolved; .NET Agent Framework remains the recommendation
- Qwen2.5-Coder-3B is dated; Qwen3-4B-Instruct is the stronger tool-calling base at 8GB
- 4,000-example multilingual dataset dilutes a 4B model; narrow niche first, expand on evidence
- MCP as P3/later contradicts owner's expertise and paper; MCP is a core interface from Phase 2
- 12-week timeline assumes full-time pace; re-plan in evening-sized milestones with acceptance tests

Revised sequencing (merging both plans):
- Phase 0: baseline only — run base Qwen3-4B, measure latency/VRAM/tool-call validity on
  50 golden tasks. No fine-tuning yet.
- Phase 1: MVP harness (state machine, gateway, read-only tools, approvals, traces, evals)
- Phase 2: memory/RAG + MCP + first software-factory station (build-break repair, C#/.NET)
- Phase 3: fine-tune SLM on harness traces/failures, eval gate, publish GGUF + harness
- Phase 4: exhaustive target — plugins, multi-agent roles, scheduler, flywheel automation

Still unknown: system RAM (16/32/64GB) and OS/WSL2 setup — needed for exact configs.

## Decision log

### Decision 1 — Niche: software-factory agent first (locked 2026-12-23)
Owner declined sequencing a C#/.NET + MCP tool-calling wedge first. The project is the
local implementation companion to his published `ai-software-factory` architecture, from day one.
Risk controls so a 4B SLM can succeed at this scope:
- One station first: build-break repair on C#/.NET repos (deterministic verifier:
  `dotnet build` + `dotnet test` green, diff within allowed paths, policy files untouched)
- Then, in order: flaky-test repair, dependency/CVE upgrades, lint/analyzer debt
- One repo type, one language, single agent — no multi-agent until evals pass
- Read-only tools first; patches only behind hash-bound human approval
- Policy loaded from a trusted versioned location outside the agent's writable workspace;
  verification re-run fresh in a clean sandbox from the tracked tree only
- Golden tasks: synthetic broken C# repos with known fixes; base-vs-tuned and
  harness-on-vs-off measured before any publish claim
- MCP remains a core interface (tools exposed/consumed via MCP), it is just not the niche

Next decisions: stack (.NET Agent Framework recommended vs Python LangGraph),
serving (Ollama vs llama.cpp), local-only vs local-first, MVP interface, publish audience.
System RAM: 32GB (confirmed 2026-12-23) — comfortable for Docker/WSL sandbox, Qdrant,
local observability, CPU model merging/GGUF conversion, and build/test workloads.
Still needed: OS/WSL2 setup confirmation.

### Decision 2 — Stack: hybrid C# core + Python lab + React UI (locked 2026-12-23)
Do not choose one language; assign each where it is strongest long-term:
- **C#/.NET — harness core (the product):** agent runtime/state machine, model gateway
  (Microsoft.Extensions.AI `IChatClient`), Microsoft Agent Framework, MCP client/server,
  policy/approval engine, sandbox orchestration, API. Reasons: typed contracts, DI,
  compiled performance, Entra/enterprise patterns, owner's Principal depth, first-class
  .NET agent framework with MCP/A2A/checkpointing/HITL. C# scripting is now real:
  .NET 10 file-based apps (`dotnet run app.cs`, `#:package` directives, Native AOT publish).
- **Python — ML/data sidecar (the lab):** dataset generation/curation, Unsloth QLoRA
  training, GGUF conversion, eval harness, embeddings/RAG experiments, glue scripting.
  Reasons: ML ecosystem gravity (PyTorch, HF, Unsloth) is Python and will stay so.
- **TypeScript/React — interface:** streaming UI, diff/trace/approval views.
- **Contracts between them (language-neutral, per the paper):** OpenAI-compatible HTTP
  for model calls, MCP for tools, JSON Schema for structured outputs, OpenTelemetry for
  traces, git/files for artifacts. Either side can be replaced without rewriting the other.
- AI code generation outlook: both languages are first-class targets for coding models;
  C# benefits from strong typing (compiler as verifier — ideal for a software factory),
  Python from ecosystem breadth. The harness treats target-repo language via plugins.

### SLM vision — principal technical expert (owner, 2026-12-23)
Fine-tune the SLM to behave like a principal technical expert for coding, architecture,
and code reviews, with functional/technical domain depth. Honest framing: a 4B model
cannot hold principal-level knowledge; it can learn principal-level *process* — review
rubrics, severity-ranked findings, tradeoff/ADR structure, threat modeling, verification
planning, knowing when to ask/escalate. Knowledge comes from RAG + tools; judgement
scaffolding comes from fine-tuning; correctness comes from deterministic verifiers.
Training curriculum categories:
1. Code review: defect/security/perf/concurrency findings with severity + fix + test
2. Architecture: ADR drafting/critique, tradeoff analysis, failure-mode enumeration
3. Build-break repair: error → root cause → minimal patch → verification (station 1)
4. Tool use: valid MCP tool calls, error recovery, approval respect, injection resistance
5. Functional/technical: requirements → design → acceptance criteria traceability

### Phase flow with prerequisites, dependencies, and gates
- **Phase 0 — Baseline & measurement**
  Prereq: NVIDIA driver + CUDA 12.8+, Ollama or llama.cpp, .NET SDK, Python 3.11–3.13, git.
  Depends on: nothing. Deliver: base Qwen3-4B running locally; 50 synthetic C# build-break
  golden tasks; measured tokens/sec, TTFT, peak VRAM at 8K/16K, tool-JSON validity.
  Gate: numbers recorded; serving choice (Ollama vs llama.cpp) decided on evidence.
- **Phase 1 — MVP harness (single station)**
  Prereq: Phase 0 gate. Depends on: model gateway contract, tool schemas, policy format.
  Deliver: C# agent runtime (state machine, budgets), read-only tools + patch-with-approval,
  sandbox build/test verifier, CLI + thin web UI, traces, eval runner.
  Gate: agent fixes ≥ agreed % of golden build-breaks with zero policy violations;
  every run replayable from trace.
- **Phase 2 — Memory, MCP, review station**
  Prereq: Phase 1 gate. Depends on: SQLite/Qdrant, embedding model (CPU), MCP servers.
  Deliver: RAG over repo/docs, episodic/semantic memory, context compaction, MCP client +
  own MCP server, code-review station with severity rubric, approvals inbox UI.
  Gate: review station beats base model on seeded-defect suite; injection tests pass.
- **Phase 3 — My SLM: fine-tune, evaluate, publish**
  Prereq: Phase 1–2 traces + curated dataset (license-clean, synthetic + authored).
  Depends on: Unsloth QLoRA on RTX 5060 8GB, GGUF export, HF + Ollama accounts.
  Deliver: principal-expert SLM v1 (merged safetensors + GGUF Q4_K_M/Q8_0), model card
  with base-vs-tuned evals, harness defaulting to my model.
  Gate: tuned beats base on golden suites (repair + review + tool validity) or it does not ship.
- **Phase 4 — Exhaustive factory**
  Prereq: Phase 3 gate. Depends on: scheduler/triggers, language plugins, flywheel automation.
  Deliver: more stations (flaky-test, dependency/CVE, lint debt), multi-agent roles
  (serialized on one GPU), eval dashboard, trace→dataset→retrain flywheel, packaging
  (Docker Compose one-command), public launch with paper + harness + model as one story.
  Gate: a stranger can clone, run offline, and reproduce the published eval numbers.

## Architecture diagram (visual)

![SLM Agent Harness architecture and phase flow](diagrams/architecture-flow.png)

PNG and JPEG versions live in `diagrams/` (`architecture-flow.png`, `architecture-flow.jpg`)
for slides, README headers, and sharing outside GitHub. The Mermaid sources below are the
editable originals — update them first, then regenerate the image.

```mermaid
flowchart TB
    subgraph UI["Interface — TypeScript / React"]
        Chat["Chat / Task"]
        Timeline["Plan timeline + diff view"]
        Approvals["Approvals inbox"]
        ControlUI["Control Plane UI"]
        EvalsUI["Evals + Traces"]
    end

    subgraph CP["Control Plane — one place to configure everything"]
        Config["Config as code<br/>factory.yaml, versioned in git"]
        Registry["Component registry<br/>stations · tools · models · plugins"]
        Policy["Policy engine<br/>permissions · budgets · routing rules"]
        Flags["Feature flags + profiles<br/>offline / local-first / cloud"]
        Audit["Audit log of config changes"]
    end

    subgraph Core["Agent Harness Runtime — C# / .NET"]
        Runtime["State machine + budgets<br/>CREATED → RUNNING → VERIFYING → DONE"]
        Context["Context manager<br/>budget · compaction · pinned facts"]
        Router["Model Router<br/>local / cloud / cascade"]
        Gateway["Model Gateway<br/>IChatClient abstraction"]
        Tools["Tool registry + MCP client"]
        Sandbox["Sandbox executor<br/>Docker / WSL, allowlists"]
        Verifier["Deterministic verifier<br/>build · test · lint · schema"]
    end

    subgraph Models["Models"]
        LocalSLM["My Principal-Expert SLM<br/>Qwen3-4B fine-tune, GGUF<br/>llama.cpp (harness) + Ollama (distribution)"]
        LocalAlt["Other local models<br/>base / adapters"]
        Cloud["Cloud models (optional)<br/>Azure OpenAI / OpenAI / Anthropic"]
    end

    subgraph Data["Memory & Knowledge — CPU / 32GB RAM"]
        SQLite["SQLite<br/>runs · checkpoints · approvals"]
        Qdrant["Qdrant<br/>vectors + hybrid search"]
        Embed["CPU embeddings + reranker"]
    end

    subgraph Lab["ML Lab — Python sidecar"]
        Dataset["Dataset curation"]
        Train["Unsloth QLoRA training<br/>RTX 5060 8GB"]
        EvalLab["Eval harness<br/>golden tasks, regression gate"]
        Export["GGUF export + publish<br/>Hugging Face + Ollama"]
    end

    UI --> Core
    ControlUI --> CP
    CP -->|"desired state, hot reload"| Core
    Runtime --> Context --> Router --> Gateway
    Gateway --> LocalSLM
    Gateway --> LocalAlt
    Gateway -.->|"only if policy allows"| Cloud
    Runtime --> Tools --> Sandbox --> Verifier
    Verifier -->|"pass / fail evidence"| Runtime
    Core <--> Data
    Core -->|"traces + failures"| Lab
    Dataset --> Train --> Export --> LocalSLM
    EvalLab -->|"ship / no-ship gate"| Export
```

## Phase-by-phase flow (visual)

![Phase-by-phase flow with prerequisites, dependencies, and gates](diagrams/phase-flow.png)

```mermaid
flowchart LR
    P0["Phase 0<br/>Baseline & measurement<br/>50 golden tasks<br/>VRAM / latency / validity"]
    P1["Phase 1<br/>MVP harness<br/>build-break repair station<br/>approvals + verifier + traces"]
    P2["Phase 2<br/>Memory + MCP<br/>code-review station<br/>RAG + approvals UI"]
    P3["Phase 3<br/>My SLM<br/>fine-tune → eval gate<br/>publish GGUF"]
    P4["Phase 4<br/>Exhaustive factory<br/>more stations, plugins<br/>flywheel automation"]
    P0 -->|"gate: numbers recorded"| P1
    P1 -->|"gate: fixes golden tasks,<br/>zero policy violations"| P2
    P2 -->|"gate: beats base on<br/>seeded defects"| P3
    P3 -->|"gate: tuned beats base<br/>or no ship"| P4
```

Prerequisites and dependencies per phase are listed in
"Phase flow with prerequisites, dependencies, and gates" above. Rule: a phase starts
only when the previous gate passes with recorded evidence.

## Decision 3 — Dual serving (locked 2026-12-23)

- **llama.cpp server inside the harness:** grammar-constrained decoding, exact chat-template
  control, KV-cache/context tuning — reliability for tool calls and patches from a 4B model.
- **Ollama for distribution:** how users run the published SLM; easiest Phase 0 on-ramp.
- Both sit behind the model gateway's OpenAI-compatible contract; Phase 0 measures both
  on the RTX 5060 and the default is chosen on evidence.

## Model Router — local and cloud (yes, first-class)

![Model router local/cloud flow](diagrams/model-router-flow.png)

The router lives in the C# core, between context manager and model gateway. Every model
call is routed by policy, not hardcoded:

```mermaid
flowchart TD
    Req["Model call request<br/>task type · data class · budget"]
    Policy{"Routing policy<br/>(from Control Plane)"}
    Local["Local SLM<br/>llama.cpp / Ollama"]
    Cloud["Cloud model<br/>Azure OpenAI / OpenAI / Anthropic"]
    Verify{"Verifier / confidence<br/>check"}
    Done["Accept result"]
    Escalate["Escalate once<br/>with evidence attached"]
    Req --> Policy
    Policy -->|"local-only profile"| Local
    Policy -->|"cloud-allowed task"| Cloud
    Policy -->|"local-first cascade"| Local
    Local --> Verify
    Verify -->|"pass"| Done
    Verify -->|"fail + escalation allowed"| Escalate --> Cloud
    Cloud --> Done
```

Routing modes (configurable per station, per task type, per profile):
- **local-only** — nothing leaves the machine; default for private code, offline use
- **local-first cascade** — local SLM tries, deterministic verifier grades, cloud escalates
  only on failure with the failure evidence attached (cost + privacy win, quality safety net)
- **cloud-first** — hard architecture/design reasoning where a frontier model earns its cost
- **shadow / eval mode** — run local and cloud on the same task, compare, log; this is how
  routing rules and fine-tuning data get better over time

Router inputs: task type, station, data classification (public / private / secret),
context size, latency budget, cost budget, model health, past success rate per task type.
Router outputs are always traced: which model, why, cost, latency, verifier outcome.
Hard rules: secret-class data never routes to cloud; cloud use is opt-in per profile;
every escalation is visible in the UI and audit log. This is the paper's Model Call
Reducer (avoid, reuse, route, cascade, batch) implemented as a component.

## Control Plane — extensible components, configured in one place

![Control plane configuration flow and extensible component contracts](diagrams/control-plane-flow.png)

One control plane governs the whole harness. Nothing is configured by editing code or
scattering env vars; the Control Plane UI and `factory.yaml` (config as code, versioned
in git) are two views of the same desired state.

What it controls:
- **Models:** providers, endpoints, local/cloud routing rules, budgets, fallbacks
- **Stations:** enable/disable, order, per-station model + prompt pack + verifier
- **Tools & MCP servers:** registry, risk tiers, allowlists, timeouts, approval requirements
- **Policies:** permissions, data classification rules, network egress, sandbox limits
- **Prompts:** versioned prompt packs per role/station, pinned per run for reproducibility
- **Memory/RAG:** sources, chunking, embedding model, retention
- **Evals & gates:** golden suites, pass thresholds, ship/no-ship rules
- **Profiles:** offline, local-first, cloud-assisted, developer — one switch, whole system
- **Feature flags:** gradual enablement of new components with instant rollback

Extensibility contracts (plugins declare capabilities + required permissions in a manifest;
the control plane approves and configures them, the sandbox enforces them):
- `IStation` — a factory station (build-break repair, code review, CVE upgrade, ...)
- `ITool` / MCP server — tools with JSON Schema, risk tier, idempotency semantics
- `IVerifier` — deterministic checks (build, test, lint, schema, policy)
- `IModelProvider` — local or cloud model behind the gateway contract
- `IMemoryProvider` — state/vector/knowledge backends
- `ILanguagePlugin` — project detection, build/test/analyze commands per language
- `IPromptPack` — versioned prompts + rubrics for a role

Config lifecycle: edit in UI or YAML → schema validation → dry-run diff → apply with
audit entry → hot reload where safe, restart-required flagged where not → rollback to any
previous version. Secrets are referenced (env / credential store), never stored in config.

## GitHub placement

- Existing: `shiladitya-ai/ai-software-factory` — the reference architecture/paper (CC BY 4.0).
- New repo (implementation companion): harness + SLM training/eval code + this architecture
  doc under `docs/`. Repo renamed 2026-12-23: **`slm-agent-harness`**
  (github.com/shiladitya-ai/slm-agent-harness; originally `software-factory-harness` —
  software factory is the first station/vision, SLM harness is the identity).
- AKA / brand name locked 2026-12-23: **SpindleHarness** — the spindle is the precision
  rotating axis everything else turns around, as the harness is the axis stations, tools,
  and models rotate around. Naming pattern: "SLM Agent Harness (SpindleHarness)"
  in README and model cards; CLI shorthand `spindle`.
- The two repos cross-link: paper explains why, implementation proves it; published eval
  numbers in the implementation repo cite the paper's tenets.
- Model artifacts publish separately to Hugging Face + Ollama; the GitHub repo contains
  training/eval code and model cards, not multi-GB weights.

## Sources checked 2026-12-23

- Microsoft Agent Framework .NET: https://devblogs.microsoft.com/dotnet/microsoft-agent-framework-building-blocks-for-ai-part-3/
- .NET AI agent stack 2026: https://managed-code.com/blog-post/building-ai-agents-with-csharp-dotnet
- Agent harness anatomy: https://piazr.github.io/applied-ai/topics/agent-harnesses
