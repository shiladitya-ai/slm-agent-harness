# Setup Wizard — Day 0 (Phase 4a0)

Status: spec + registries landed 2026-12-27. The wizard UI itself is
Phase 4a0 implementation work; this document is the checklist it must
implement, and the manual path a fresh clone follows today.

Design source: `docs/ui-end-to-end-design.md` §2.2 (setup vs change),
§4.0/§4.7/§4.12 (providers), §6.1 (Brain registry), §10 build order.

**Gate for Phase 4a0:** fresh clone → setup complete → baseline eval
recorded. Setup is resumable; each step is verified before the next
unlocks. When setup completes, the wizard retires to Settings and
every later change goes through change management (§2.2 Day 2):
config-as-code diff, eval-before-promote, hash-bound approval,
shadow → canary → full rollout, rollback as a new version. The UI
edits config and produces a diff; it never silently mutates behavior.

Registries this wizard reads/writes:

- `config/provider-registry.json` — provider catalog by category
  (repository / CI-CD / work items / model providers / sandbox / MCP)
  with capabilities, auth env-var names, roles, data terms, status.
- `config/model-registry.json` — Brain registry: local base,
  training base, fine-tuned adapter slot, cloud teacher, embeddings,
  with measured gate scores and version pins.
- `config/project-profile.schema.json` — schema for the project
  profile written to `.spindle/config.json` in the target repo.
- Validate anytime, zero dependencies:

```powershell
python lab\validate_config.py
```

Expected: `PASS` lines for both registries, the schema, and every
provider/model reference in the schema example. Any `FAIL` names the
file, entry, and problem; fix config, never the validator, to go green.

## Step 1 — Connect providers

Pick one provider per category. Local defaults are pre-selected, so a
fresh clone is useful with zero cloud: Local Git + local verifier +
local tickets + local model + local jail + built-in MCP.

- **Verifies:** for each chosen external provider, auth env var is set
  (name only in config, value never stored), connection test passes
  (auth + capability probe + one harmless read), capability flags
  recorded on the Connect card.
- **Expected output:** provider card shows connected, account/org,
  capabilities in plain words ("Draft PRs ✓ · Status checks ✓ ·
  Webhooks HMAC ✓"), health, token expiry where applicable.
- **If it fails:** card shows the fixing action (set env var, widen
  scope, re-auth). A failed external provider never blocks the local
  default path; setup continues local-only and the provider stays
  planned/disconnected with reason shown.
- Model providers additionally show data terms, pinning state
  (OpenRouter: `data_collection=deny` mandatory), roles allowed, and
  monthly spend cap. Teacher role is enabled only when license +
  provider terms + pinning all allow distillation; closed direct
  providers (OpenAI/Anthropic/Google) are inference/judge/shadow
  only, never teacher for the published SLM.

## Step 2 — Select repos/projects

- **Verifies:** repo reachable, target branch exists, intake query
  (WIQL / labels / local queue) returns a sane count, reviewer
  mapping (CODEOWNERS or manual) resolves.
- **Expected output:** project profile draft with repo, branch,
  intake query, reviewers; multiple projects each get their own
  profile, policy, and budgets.
- **If it fails:** empty intake is a warning with the query shown for
  editing, not a hard stop; unreachable repo is a hard stop with the
  provider error verbatim.

## Step 3 — Readiness scan

- **Verifies:** readiness station per repo — build/test commands
  discoverable, test suite runnable in sandbox, lint/format present,
  branch protection readable (or explicitly "unknown — verify
  manually", never assumed safe).
- **Expected output:** readiness report with gaps listed and fix
  tickets offered, not hidden.
- **If it fails:** gaps become tickets or explicit accepted-risk
  notes in the profile; stations whose gate cannot be measured on
  this repo stay candidate in Step 6.

## Step 4 — Policy & autonomy

- **Verifies:** risk-tier floors, review matrix defaults, budget
  caps (tokens / cost / sandbox), data-class routing rules set.
- **Defaults are safe:** draft-PR only, blocking review at PR,
  secret-class data local-only, poll-only hook ingress. These are
  the locked decisions of 2026-12-27; changing them later is a
  change-management event with dual approval for autonomy increases.
- **Expected output:** policy section of the profile, diff-visible.
- **If it fails:** invalid budget/policy values are rejected by
  schema validation with the field named.

## Step 5 — Model setup

- **Verifies:** local SLM present (Ollama `qwen3:4b` and/or
  llama.cpp GGUF), embedding model present (`nomic-embed-text`),
  VRAM check at 16K context (Phase 0 measured 4966 MiB, ~76–89
  tok/s on RTX 5060 Laptop 8GB), cloud providers enabled per role
  (teacher / inference / judge / shadow) with spend caps.
- **Expected output:** Brain registry entries confirmed against
  reality; base vs fine-tuned adapter version explicit. Until the
  Phase 3 gate passes, the adapter slot stays `planned` and the
  measured baseline (`qwen3:4b`, repair 45/50, review 5/10) is the
  routing default.
- **If it fails:** missing local model shows the exact pull command;
  VRAM shortfall suggests smaller context/quantization with the
  measured numbers, not a guess. Checkpoint caveat is shown: the
  Phase 3 training base (Qwen3-4B-Instruct-2507) differs from the
  Ollama baseline checkpoint, so gate deltas need re-baselining
  before a tuning win is claimed.

## Step 6 — Station enablement

- **Verifies:** each enabled station has a measurable gate on this
  repo (golden tasks / seeded defects / verifier present) and an
  autonomy level no higher than its earned ladder level.
- **Expected output:** station list with enabled/candidate status and
  reason; today that is build-break repair (45/50) and code review
  (5/10) enabled, the rest candidate.
- **If it fails:** station stays candidate with the missing gate
  named; enabling without a gate is not an option the wizard offers.

## Step 7 — Baseline eval

- **Verifies:** golden suites run once on this machine/repo and
  scores recorded with model, adapter, quantization, prompt-pack,
  and config versions pinned.
- **Expected output:** baseline record (repair /50, review /10,
  retrieval, injection where applicable) stored with the profile.
  No baseline, no autonomy promotion later — promotion compares
  against this record.
- **If it fails:** failing suite output is shown verbatim with the
  station it blocks; setup can complete local-only with that station
  disabled, baseline marked partial with reason.

## Step 8 — Go-live checklist

- **Verifies:** summary diff of all config written to `.spindle/`
  in the repo validates against `config/project-profile.schema.json`
  (`python lab\validate_config.py --require-profile` green — it validates the written profile against the schema, not just the registries), first demo ticket runs
  end to end (intake → station → verification → draft PR or local
  equivalent → approval), audit log shows actor + surface.
- **Expected output:** setup marked complete with date, config
  version, baseline scores; wizard retires to Settings.
- **If it fails:** demo-ticket failure keeps setup open at the exact
  step that failed, with trace link; nothing is marked complete on
  a partial pass.

## After setup — change management pointer

Setup happens once. Everything after — provider swap, model or
adapter promotion, routing change, station enablement, autonomy
increase, budget change — is a Day-2 change: versioned config diff,
eval-before-promote against the Step 7 baseline, hash-bound approval
(dual for autonomy increases), shadow → canary → full rollout,
rollback as a new version. In-flight tickets pin the config version
they started with. See design §2.2 and §2.5 (compatibility).

## What remains for the 4a0 gate

These files are the foundations. The gate itself — fresh clone →
setup complete → baseline eval recorded — is proven by running this
checklist on the target Windows machine (Ollama models, VRAM check,
baseline suites) and recording the result. Until that run exists,
4a0 is "foundations landed", not "gate passed".
