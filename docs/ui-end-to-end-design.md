# SpindleHarness UI End to End — Process, Navigation, Stations, Integrations

Status: **locked 2026-12-27 by user decision** ("Lock the design and
push it to docs/"). Designed 2026-12-27; navigation simplified same day
per user feedback, then revised same day for his follow-up feedback:
human review at stations, initial setup vs change management, station
acceptance criteria/evals/handoffs, Brain holding local + cloud models,
third-party model providers, token/memory optimization, and a
mix-and-match integrations approach (repository / CI-CD / work items:
Local, GitHub, Azure DevOps/VSO, Jenkins), job triggers with
sync/async execution modes (§7), programmatic surfaces —
API-first with CLI, PowerShell, Playwright and MCP parity (§8), and
partial completion / mid-pipeline entry, judgement, and backward/
forward compatibility (§2.3–§2.5: resumable pipeline, not from
scratch). The 5-item story
nav is unchanged; all new depth lives inside pages as tabs, panels and
detail. This document is the locked design; implementation follows
the build order in §10 and the phase sequence (Phase 3 gate first).
The three recommendations in §11 are locked decisions as of
2026-12-27 unless amended by the user: first adapters
Local + GitHub → Azure DevOps → Jenkins; poll-only hook ingress;
draft-PR-only autonomy until a station holds its gate for 50
consecutive runs.
Direction (user, 2026-12-27): "think about UI end to end with process,
navigation and discoverability. also stations for software factory. aligning
with microsoft vso for workitem, repository, cicd and cloud sandbox
integrations hook"

VSO = Microsoft Visual Studio Online, now **Azure DevOps Services**:
Boards (work items), Repos (Git + pull requests), Pipelines (CI/CD),
service hooks (webhooks). Per user feedback 2026-12-27, integrations
are **mix-and-match provider adapters** (§4): repository, CI/CD, work
items, model providers, MCP and sandbox are each selected per project
(Local / GitHub / Azure DevOps / Jenkins where applicable); the factory
process, stations and UI never change when a provider does. No
all-in-one-vendor assumption anywhere.

Grounding: current UI (`ui/index.html`, 11 views), Phase 4 candidates
(ticket work-orders, codebase-readiness station), market-requirements gap
table, measured baselines (repair 45/50, review 5/10, retrieval 10/10,
injection 2/2). External facts verified 2026-12-27; sources in §12.
Anything not verified is marked **[unverified]**.

Thesis unchanged: **agents propose, deterministic systems decide.** Every
screen exists to make one of three things visible: what work is flowing,
what evidence decided, and what needs a human.

---

## 1. Information architecture and navigation — the story

![Story navigation: five items in story order, footer utilities below.](diagrams/story-navigation.svg)

*Story navigation: five items in story order, footer utilities below. Mermaid source for this diagram remains in the text below as the editable original.*

The product story in one line: **work comes in → the factory does it →
you approve → it learns.** Navigation reads as that story, not as a
feature inventory. Five primary items, maximum. Everything else is
reached contextually: tabs inside a page, the Ctrl+K palette, search,
the settings gear, or a next-step card on Home. If a screen cannot
name the user job it serves in the story, it does not get a nav item.

### 1.1 Five items, in story order

```mermaid
flowchart LR
  home["Home — what needs you now, factory health, the one next step"]
  work["Work — one queue for everything in flight: Needs me, Running, Done"]
  factory["Factory — the stations as a production line, launch a run"]
  brain["Brain — the small language model: capability, memory, routing"]
  connect["Connect — Repository, CI/CD, Work Items, Model Providers, MCP, Sandbox cards with health"]
  home --> work --> factory --> brain
  connect -.-> work
  work -.->|"approvals return to you"| home
  factory -.->|"traces teach"| brain
```

| # | Item | The one job it does | Absorbs |
|---|---|---|---|
| 1 | **Home** | What needs you now, factory health, the one next step | Dashboard; Market Requirements becomes a "what good looks like" panel here, not nav |
| 2 | **Work** | One queue for everything in flight — filter tabs **Needs me / Running / Done** | Work Inbox, Tickets, Runs list, Approvals (all tabs/filters, not nav) |
| 3 | **Factory** | The stations as a visual production line in story order; launch a run — tabs: Stations / Triggers (§7) | Station Catalog, Stations, Tasks launch, schedules/rules |
| 4 | **Brain** | Local fine-tuned SLM **and** cloud base models — tabs: Models / Routing / Memory / Evals & Gates / Optimization (§6) | SLM Capability, Memory Management, Models & Routing |
| 5 | **Connect** | Integrations with health — category tabs: Repository, CI/CD, Work Items, Model Providers, MCP, Sandbox; provider cards Local/GitHub/Azure DevOps/Jenkins (§4) | Integrations, MCP Servers |

Footer, deliberately not navigation: **Ctrl+K** command palette
(absorbs the Commands catalog), **Terminal** as a toggleable bottom
panel, **Settings** gear, one **health dot** (green/amber/red; click
goes to the fixing tab in Connect or Brain).

Before/after: 14 sidebar entries in 5 groups → **5 items + footer**.
Nothing was deleted; everything moved one level in, next to the job it
serves.

| Old nav item | Lives now |
|---|---|
| Dashboard | **Home** |
| Market Requirements | Home panel ("what good looks like" gap summary, detail on click) |
| Work Inbox | **Work** queue, Needs me tab (untriaged) |
| Approvals | **Work**, Needs me tab (decisions) + approval detail from the work item |
| Runs / Results & Traces | **Work**, Running/Done tabs; Run Detail from the work item |
| Tasks | **Factory** launch ("run a station / ad-hoc task") + Ctrl+K |
| Station Catalog / Stations | **Factory** production line + station detail |
| SLM Capability | **Brain** → Evals & Gates tab |
| Memory Management | **Brain** → Memory tab |
| Models & Routing | **Brain** → Models + Routing tabs |
| Integrations | **Connect** |
| MCP Servers | **Connect** → MCP tab |
| Commands | Ctrl+K palette (each action shows its CLI equivalent) |
| Terminal | Bottom panel toggle, available everywhere |
| Settings | Gear in footer |

Badges: only two, both mean "act": **Work** (count needing you) and
**Connect** (degraded integration). No other badges. Discoverability
by exception, not by inventory.

### 1.2 Storytelling rules

1. **Every page answers three questions** at the top, in plain words:
   where am I in the story, what needs me, what happens next. If a
   page cannot answer, it is clutter — merge it into the page that can.
2. **The story ribbon carries position.** Work detail (and Run Detail)
   shows `Intake → Plan → Build → Verify → Approve → Ship → Learn`
   with the current step lit, completed steps checked with their
   evidence one click away, and the next step named ("Next: you
   approve the plan" / "Next: CI build validation, ~4 min"). The user
   never has to reconstruct state from logs.
3. **One queue, one truth.** Inbox, runs, and approvals were three
   lists of the same work at different moments; they are one Work
   queue with tabs. A work item keeps one identity from intake to
   learn; runs and approvals are chapters of its story, shown inside
   its detail page.
4. **Progressive disclosure, two registers.** Plain line first
   ("Approving binds to this exact diff — a new commit needs a new
   approval"), principal detail below (hashes, contracts, budgets,
   trace JSON). Global Explain/Detail toggle sets default depth.
5. **Next-step cards, not menus.** Home and every empty state offer
   the single most useful next action as a card ("3 approvals waiting
   — oldest 2h", "Memory not indexed — index docs"), never a grid of
   equal options.
6. **No nav item without a user job.** New capability lands as a tab,
   a card, or a palette action first; it earns nav only by displacing
   one of the five, keeping the story readable at a glance.

### 1.3 Breadcrumbs, deep links, URLs

Routes mirror the five items; tabs and filters live in the query
string so back/forward and sharing work:

| Route | Screen |
|---|---|
| `/` | Home |
| `/work?tab=needs-me\|running\|done` | Work queue |
| `/work/{ticketId}` | Work detail with story ribbon |
| `/work/{ticketId}/runs/{runId}` | Run Detail (trace replay) |
| `/work/{ticketId}/approval/{approvalId}` | Approval decision detail |
| `/factory`, `/factory/{stationId}` | Production line, station detail |
| `/brain?tab=models\|routing\|memory\|evals\|optimization` | Brain (§6) |
| `/connect?tab=repository\|cicd\|work\|providers\|mcp\|sandbox` | Connect (§4) |

- Breadcrumb = story position: `Work / WI-1234 Fix null-ref / Verify /
  Run r-041`. Each crumb is a link; the last segment names the
  evidence or decision.
- Deep links are written back into work-item comments and PR
  descriptions (§4), so Azure DevOps becomes an entry point into the
  harness, not just a data source.
- Old routes (`/approvals`, `/stations`, `/runs`, `/memory`, …)
  redirect to their new tab so shared links never break.

### 1.4 Command palette, search, keyboard

- **Ctrl+K command palette** is the sixth surface and absorbs the
  Commands catalog: fuzzy over (a) the five places, (b) actions
  ("Run repair station", "Index memory", "Test Azure DevOps hook"),
  (c) entities (work items, runs, stations by ID/title). Every action
  shows its CLI equivalent — the palette teaches the CLI, so Commands
  needs no page.
- **Global search** is the palette without a prefix command: tickets,
  traces, memory index, station contracts; results grouped by type
  with the deciding evidence snippet (verifier outcome, gate score).
- Shortcuts: `g h` home, `g w` work, `g f` factory, `g b` brain,
  `g c` connect, `` Ctrl+` `` terminal panel, `?` shortcut sheet,
  `Esc` closes, `a` approve / `x` reject **only** inside an approval
  detail with focus (never global — approval is a deliberate act).
- All actions reachable by keyboard; focus ring visible; no hover-only
  affordances.

### 1.5 Discoverability: first run, empty states, health

- **Initial-setup wizard** on Home until Day-0 setup completes
  (§2.2): providers, repos, readiness, policy, models, station
  gates, baseline eval, go-live checklist. Each step: one line why,
  one button, expected result. It disappears when setup is done;
  after that, all change goes through change management (§2.2), not
  by re-running setup.
- **Empty/missing-prerequisite states always name the next step**,
  never a raw error: no index → "Index docs first" button; no
  integration → Connect card with what it unlocks; `npx`/`uvx`
  missing → built-in MCP server first, install hint second; empty
  Work queue → "Connect Azure DevOps, or create a local ticket" plus
  a one-click demo ticket.
- **Home top row = story health, not vanity metrics**: needs-you
  count, running now, failed 24h, degraded connections, SLM latency
  vs Phase 0 baseline, cost today vs budget. Baselines (45/50 etc.)
  live in Brain → Capability; Home shows them only as gate deltas
  after a fine-tune eval. The "what good looks like" panel carries
  the market-requirements gap summary so the why stays visible
  without a nav item.

---

## 2. End-to-end process flow

![End-to-end process from intake to learn, human review gates marked.](diagrams/end-to-end-process.svg)

*End-to-end process from intake to learn, human review gates marked. Mermaid source for this diagram remains in the text below as the editable original.*

One work item's journey. The durable object is the **ticket work-order**
(Phase 4 candidate 1): created before execution, stations claim/update
it, a restarted session resumes from the ticket, not chat context.

```mermaid
flowchart LR
  intake["Intake — work item, issue, chat or schedule becomes a ticket work-order"]
  triage["Triage Station — classify, deduplicate, estimate, route or reject with reason"]
  readiness["Readiness Station — repo agent-readiness score and gap list"]
  plan["Plan and Spec — acceptance checks, station plan, budget, policy scope"]
  execute["Station Execution — narrow-contract workers in a sandbox"]
  verify["Deterministic Verification — compile, tests, schema, secret scan, evals"]
  pr["Pull Request — branch, evidence pack, linked work item"]
  ci["CI Pipeline — build validation and status checks"]
  approve["Human Approval — bound to exact commit hash and diff"]
  merge["Merge and Deploy — branch policy satisfied, pipeline release"]
  learn["Learn — traces become eval cases and fine-tune data"]
  intake --> triage --> readiness --> plan --> execute --> verify
  verify -->|"pass"| pr --> ci --> approve --> merge --> learn
  verify -->|"fail, budget left"| execute
  verify -->|"fail, budget spent"| triage
  ci -->|"red"| execute
  approve -->|"reject with reason"| plan
  learn --> intake
```

Step table — owner, model routing, approval, failure path:

| # | Step | Actor | Routing default | Human gate | Failure / escalation |
|---|---|---|---|---|---|
| 1 | Intake | Hook/poll/manual | none (deterministic) | no | Duplicate → link, don't create; malformed → quarantine state in Work → Needs me |
| 2 | Triage | Triage station | local SLM classify; cloud only if confidence low | only for reject/close of human-filed items | Low confidence → human triage queue, never silent drop |
| 3 | Readiness | Readiness station (read-only) | none/local | no | Score below threshold → gap tickets filed; execution blocked with reason shown |
| 4 | Plan/spec | Spec station + human edit | cloud-first allowed (hard reasoning, low volume); local draft | **yes** — plan approval for non-trivial scope | Plan rejected → revise with reason recorded on ticket |
| 5 | Execute | Implement/repair/etc. stations in sandbox | local-first cascade; escalate on verifier fail | no (sandbox + policy bound it) | Step/budget cap → checkpoint on ticket, resumable; loop guard force-final |
| 6 | Verify | Deterministic verifiers, cheapest-first | none | no | Fail → repair loop with evidence; identifier-preservation guard vs stub fixes |
| 7 | PR | Repository provider | local SLM drafts description from evidence | no (draft PR default) | Branch policy conflict → surface, never bypass |
| 8 | CI | Azure Pipelines / GitHub Actions | none | no | Red → logs parsed, back to execute as repair input; flaky → flaky-test station |
| 9 | Approve | Human in Work → Needs me or PR | none | **yes — hash-bound** | New commit invalidates approval automatically; delta view shown |
| 10 | Merge/deploy | Provider + pipeline release | none | per environment policy | Deploy fail → rollback hook, incident ticket created |
| 11 | Learn | Trace curation | local | yes for dataset inclusion | Traces failing schema/quality checks excluded, reason logged |

Invariants:
- **Approval is a capability over a hash, not a boolean** (AgentRail
  lesson, already in Policy + hash-bound Approval). Approving commit A
  says nothing about commit B.
- **Secret-class data never routes to cloud**; router enforces data class
  before model choice (existing router rule).
- Every transition writes ticket state + trace; the UI renders state from
  the ticket, so refresh/restart loses nothing.
- Autonomy is per-station and per-repo policy (suggest → draft PR →
  auto-merge low-risk classes), never global. Policy changes are
  themselves approval-gated and audited.


### 2.1 Human review at stations — yes, at various stations, by risk

Review is not one gate at the end. Each station declares a review
policy, and the effective gate for a run is
`station policy × risk tier × autonomy level`. Deterministic
verification always runs first; human review judges what verifiers
cannot (intent, scope, tradeoff), never re-checks what a compiler
already decided.

**Review types**

| Type | Meaning | Blocks next station? |
|---|---|---|
| None | Verifier decides; result logged, sampled in audit | No |
| Async notify | Human informed with evidence link; may veto within window | No (veto rolls back) |
| Blocking approval | Named approver must approve the exact artifact hash | Yes |
| Dual approval | Two distinct humans (author ≠ approver; e.g. owner + security) | Yes |

**Risk tiers** (computed per run, shown on the ticket): blast radius
(files/services touched, prod vs test), data class
(public/private/secret), reversibility (draft PR vs merge vs deploy
vs data migration), novelty (first run of a station on this repo).
Low = docs/lint/test-only, reversible. Medium = feature code behind
PR + CI. High = auth, payments, schema, dependency major, security
fix. Critical = prod deploy, data deletion/migration, secret
handling. Tier can only be raised by policy or human, never lowered
by the model.

**Review-gate matrix** (default; per-repo config may tighten, never
loosen below the floor for high/critical):

| Station | Low | Medium | High | Critical | Who | Evidence pack shown |
|---|---|---|---|---|---|---|
| Triage | none | async | blocking (reject/close) | blocking | Ticket owner | Classification, duplicate candidates, confidence |
| Readiness | none | none | async | async | Repo owner | Score, gap list with probes |
| Spec/ADR | async | blocking | blocking | dual | Owner + architect | Acceptance checks, alternatives, budget |
| Implement | async | blocking at PR | blocking at PR | dual at PR | Reviewer ≠ author | Diff, verifier + CI results, scope vs spec |
| Build-Break Repair | none in sandbox | blocking at PR | blocking at PR | dual at PR | Reviewer | Root cause, patched file diff, build log, identifier guard |
| Code Review | none (advisory) | async | blocking to dismiss security finding | dual to dismiss | Reviewer / security | Findings with evidence, fix, test |
| Test Generation | async | blocking at PR | blocking at PR | dual at PR | Reviewer | Mutation spot-check, coverage delta |
| Flaky Test | async | blocking (quarantine) | blocking | blocking | Test owner | Flake-rate history, root cause |
| Security/CVE | async | blocking | dual | dual | Security + owner | Scanner output, CVE delta, exploitability note |
| Dependency Upgrade | async (patch) | blocking at PR (minor) | blocking + plan (major) | dual | Owner | Changelog risks, build/test, CVE delta |
| Lint Debt | none, sampled audit | async | blocking at PR | blocking at PR | Sampled reviewer | Diff classifier proof (no semantic change) |
| Docs | async | blocking at PR | blocking at PR | blocking | Owner | Link/stale checks, rendered diff |
| Release Notes | blocking (publish) | blocking | blocking | dual | Release owner | Every entry linked to PR/work item |
| Incident/Postmortem | blocking (final) | blocking | dual | dual | Incident commander | Timeline citing run/trace IDs, action items |

**Autonomy ladder per station** (earned, per repo, revocable):
`observe → suggest → draft → act-with-approval → act-with-audit`.
Promotion requires the station gate (§3.1) held over a stated run
count (default 50 consecutive, §11 decision 3) plus zero critical
escapes; demotion is automatic on gate regression or a critical
escape, and is itself a change-management event (§2.2). The ladder
sets the *floor* review type: act-with-audit is only reachable for
low tier; high/critical never go below blocking/dual regardless of
history.

**SLA and timeout**: each blocking gate carries an SLA by tier
(e.g. medium 1 business day, high 4h — config, not code). Timeout
never auto-approves: it escalates (reminder → delegate → owner),
pauses the ticket visibly in Work, and records the wait in cycle-time
metrics. Async-notify veto windows expire to "proceed", logged.

**Hash-bound approval** wherever an artifact exists (plan, diff, PR
commit, release notes, config change): approval records artifact
hash + approver + timestamp; any new hash invalidates it and the UI
shows the delta since approval. This already exists in Policy +
hash-bound Approval; the matrix generalizes it to every station.

**One queue**: Work → Needs me unifies review requests from all
stations — each card shows station, risk tier, what decision is
needed in one plain line, evidence pack, SLA countdown, and
approve/reject with reason. Filter by station/tier; the story ribbon
on Work Detail marks review gates as decision points on the ribbon,
so "where is a human needed in this story" is visible at a glance.
Reviewer assignment: CODEOWNERS/repo config first, ticket owner
fallback; author (human or harness identity) can never approve own
artifact.

```mermaid
flowchart LR
  run["Station Run — produces artifact plus evidence pack"]
  verify["Deterministic Verification — compile, tests, schema, scans"]
  tier["Risk Tier — blast radius, data class, reversibility, novelty"]
  gate{"Review Gate — station policy times tier times autonomy"}
  none["None or Async — proceed, audit sample, veto window"]
  block["Blocking or Dual Approval — hash-bound, in Work Needs Me"]
  next["Next Station — receives handoff packet"]
  run --> verify -->|"fail"| run
  verify -->|"pass"| tier --> gate
  gate -->|"low, earned autonomy"| none --> next
  gate -->|"medium and above"| block -->|"approve hash"| next
  block -->|"reject with reason"| run
  block -->|"SLA timeout"| escalate["Escalate — remind, delegate, pause visibly; never auto-approve"]
```

### 2.2 Initial setup (Day 0) vs change management (Day 2)

![Initial setup (Day 0) wizard versus change management (Day 2).](diagrams/setup-vs-change.svg)

*Initial setup (Day 0) wizard versus change management (Day 2). Mermaid source for this diagram remains in the text below as the editable original.*

Two lifecycles, deliberately different UI. Setup is a guided wizard
that disappears; change is a permanent, audited flow. Conflating
them is how silent config drift happens.

**Initial setup — Day 0 wizard on Home**, resumable, each step
verified before the next unlocks:

1. **Connect providers** — pick one provider per category
   (Repository / CI-CD / Work Items: Local, GitHub, Azure DevOps,
   Jenkins where applicable — §4.0), model providers (§4.7), sandbox,
   MCP; keys by env-var name only; connection + capability test per
   provider; pipeline-as-code generated as a reviewed diff (§4.10).
2. **Select repos/projects** — intake query (WIQL/labels), target
   branches, CODEOWNERS/reviewer mapping.
3. **Readiness scan** — readiness station per repo; gaps shown with
   fix tickets offered, not hidden.
4. **Policy & autonomy** — risk-tier floors, review matrix defaults
   (§2.1), budget caps (tokens/cost/sandbox), data-class routing
   rules. Defaults are safe: draft-PR only, blocking at PR.
5. **Model setup** — local SLM present (Ollama/llama.cpp), base vs
   fine-tuned adapter version, quantization, VRAM check; cloud
   providers enabled per role (teacher/inference/judge/shadow).
6. **Station enablement** — enable stations whose gate can be
   measured on this repo; others stay candidate with reason shown.
7. **Baseline eval** — golden tasks run once to record the starting
   gate scores (repair/review/retrieval/injection where applicable);
   no baseline, no autonomy promotion later.
8. **Go-live checklist** — summary diff of all config written to
   `.spindle/` in repo, first demo ticket end to end, then wizard
   retires to Settings.

**Change management — Day 2, permanent.** Every change to policy,
station config, prompt pack, model/adapter version, routing, memory
policy, or integration settings is a versioned config change:

- **Config as code**: `.spindle/` in the repo is source of truth; UI
  is an editor that produces a diff, never silent mutation. Direct
  file edits are detected and shown as unreviewed changes.
- **Eval before promote**: change carries an eval delta — affected
  station suites re-run (shadow/canary) and compared to baseline;
  regression beyond the pre-registered band blocks promotion.
- **Approval**: blocking for policy/autonomy/routing changes
  (dual for autonomy increases), hash-bound to the config diff.
- **Rollout**: shadow (observe only) → canary (one repo/station or
  % of tickets) → full; each step with its own gate check.
- **Rollback**: one click to prior version; rollback is a new
  version, not history rewrite; in-flight tickets pin the config
  version they started with.
- **UI**: Settings → Changes list (also reachable from Brain/Factory
  contextually): version, author, diff, eval delta, approval state,
  rollout stage, rollback. Home shows "change awaiting approval /
  canary regressing" as next-step cards, not a nav item.

```mermaid
flowchart LR
  subgraph day0["Day 0 — Initial Setup, wizard on Home, then disappears"]
    connect["Connect Providers — work, repo, model, sandbox"]
    repos["Select Repos — intake query, branches, reviewers"]
    ready["Readiness Scan — gaps with fix tickets"]
    policy["Policy and Autonomy — review floors, budgets, data class"]
    models["Model Setup — local SLM, adapter, cloud roles"]
    baseline["Baseline Eval — golden tasks, starting gate scores"]
    golive["Go-Live Checklist — config diff in .spindle, demo ticket"]
    connect --> repos --> ready --> policy --> models --> baseline --> golive
  end
  subgraph day2["Day 2 — Change Management, permanent and audited"]
    propose["Propose Change — UI edits config, produces diff"]
    eval["Eval Before Promote — shadow run, delta vs baseline"]
    approveC["Approve — hash-bound, dual for autonomy increase"]
    rollout["Rollout — shadow, canary, full, gate at each step"]
    rollback["Rollback — prior version as new version"]
    propose --> eval --> approveC --> rollout
    rollout -->|"regression"| rollback --> propose
  end
  golive --> propose
```

### 2.3 Partial completion and mid-pipeline entry — not from scratch

![Partial completion: mid-pipeline entry, skipped-verified stations, send-back.](diagrams/partial-entry-resume.svg)

*Partial completion: mid-pipeline entry, skipped-verified stations, send-back. Mermaid source for this diagram remains in the text below as the editable original.*

**Design rule: the factory is a resumable pipeline over durable
state, not a from-scratch run.** Work enters at the station matching
its actual state, completed stations are verified rather than
repeated, and a restart resumes from the last checkpoint. Starting
everything at Intake because the pipeline diagram starts there would
waste tokens, redo human work, and — worse — overwrite judgement a
human already exercised. "Not from scratch" is a correctness
property, not an optimization.

**Entry modes.** Real work rarely arrives as a blank work item:

| Scenario | Entry station | Verified, not repeated | Still runs |
|---|---|---|---|
| Fresh work item, no code | Triage | Nothing assumed | Full plan from Triage |
| Existing branch / PR imported | Review (+ Verify) | Diff exists; PR state, linked work item, prior CI results read back | Review, security, CI validation, approval, merge |
| Human-written code, review/test only | Review / Test Generation | Authorship and intent taken as given; no spec invented retroactively | Review findings, test generation, verification |
| Failed pipeline | Build-Break Repair (or Flaky Test) | Failure logs, last green commit, prior repair attempts | Repair loop, re-verify, CI re-run |
| Spec already approved (human or prior run) | Implement | Spec + acceptance checks + plan approval hash checked, not re-litigated | Implement onwards; spec change = send-back (§2.3) |
| Incident fix partially mitigated | Implement or Verify, per assessment | Mitigation state, timeline so far, rollback status | Completion, verification, postmortem station |
| Prior harness run interrupted | Last checkpoint station | Handoff packets + hashes for completed stations | Resume (§2.3 checkpoint rules) |
| Dependency/CVE finding on merged code | Dependency Upgrade / Security | Scanner finding + affected versions | Upgrade, repair, review, PR |

**State discovery before entry.** Entry is proposed, never assumed.
An assessment step (read-only, deterministic probes first, model
summary second) inspects actual state: branch diff vs base, PR
status and reviews, CI results, work-item state and history,
existing tests and their last results, prior traces and handoff
packets, config/model versions in force. It proposes an entry
station, a station plan from there, and a skip list with evidence
per skip. The human confirms or overrides in Work Detail (or CLI/API
equivalent, §8); for low risk tier with complete evidence the
assessment may auto-apply under policy, and that too is recorded.
Assessment evidence is shown on the ticket — "entered at Review
because PR #123 exists, CI green at commit abc, spec approved
2026-12-20" — never a silent jump.

**Station skip rules.** A station may be skipped only when its
exit/acceptance criteria (§3.1) are **demonstrably already met by
existing artifacts** — verified against the artifacts, not trusted
from claims in a work-item description. Examples: Spec skipped only
if an approved spec with machine-readable acceptance checks exists;
Verify skipped only if CI green on the exact commit hash; Review
skipped only if a review packet exists for the exact diff hash.
Every skip is recorded on the ticket with evidence refs and who/what
justified it (assessment rule, human override), and the ribbon shows
**skipped-verified** as a distinct state — skipped is never
invisible, because an invisible skip is indistinguishable from a
forgotten station. Risk tier can forbid skipping outright: Security
is never skipped for high/critical; plan approval is never skipped
for non-trivial scope; a station whose verifier cannot run on the
existing artifact cannot be skipped, only run.

**Checkpoint and resume.** The ticket work-order plus one handoff
packet per completed station (§3.1) are the durable state; chat
context and process memory are not. Kill, crash, machine sleep, or
UI close resumes from the last checkpoint: completed stations are
not re-run, the interrupted station re-enters idempotently —
re-running a station on the same input hash returns the
cached/verified result if one exists, or safely redoes the work in a
fresh sandbox if it does not. Partial station output is either
discarded (default) or salvaged with explicit `partial` marking and
human confirmation; partial output never silently becomes a handoff
packet. Budget accounting is cumulative across resumes: tokens,
cost, and attempts spent before the interruption count against the
ticket budget (§6.3), so resume cannot launder a spent budget into a
fresh one. Resume is a first-class action on every surface (§8):
Work Detail banner ("resumed from checkpoint, 3 stations verified,
continuing at Review"), `spindle work resume <id>`, API equivalent.

**Re-entry and send-back.** Reviewers and verifiers can send work
back to an earlier station with a recorded reason (spec wrong →
Spec; review findings → Implement; CI red → Repair). Send-back
invalidates downstream artifacts by hash: handoff packets after the
target station are marked superseded (kept for audit, never deleted),
approvals bound to invalidated hashes die automatically (§2.1), and
the station plan re-forms from the target. Forward jump (skip ahead
beyond the assessment plan) is gated by the same skip rules above —
evidence or it does not happen. Loops are capped: send-back count
per ticket is budgeted, and exceeding it escalates to a human with
the full loop history, because a station ping-pong is a judgement
problem (§2.4), not a retry problem.

**Incremental work.** Within a station, only changed scope is
re-verified: diff-scoped review (changed files + affected callers),
affected-tests selection instead of full suites where the test
impact map is trustworthy, unchanged verified artifacts reused by
hash (verifier-result cache, §6.3). A full re-run happens only on
policy/config/model change (§2.2, §2.5), on hash mismatch, or on
explicit human request. Reuse is measured, not asserted: stations
skipped-verified per ticket, cache-hit rate, and tokens saved by
reuse are Home/Brain metrics (§6.3) — if "not from scratch" is not
showing up in those numbers, it is a slogan, not a property.

```mermaid
flowchart LR
  assess["State Assessment — inspect branch, PR, CI, work item, traces; propose entry station and skip list with evidence"]
  confirm["Human Confirms Entry — or overrides; low tier with complete evidence may auto-apply under policy"]
  entry["Entry Station — work starts where its actual state is, not at Intake"]
  skip["Skipped-Verified Stations — exit criteria demonstrably met by existing artifacts, evidence recorded"]
  checkpoint["Checkpoint — ticket work-order plus handoff packet per station, durable across restart"]
  resume["Resume — re-enter interrupted station idempotently, budget cumulative"]
  sendback["Send-Back — reviewer or verifier returns work to earlier station with reason; downstream hashes invalidated"]
  forward["Forward Jump — gated by skip rules: evidence or it does not happen"]
  assess --> confirm --> entry
  assess --> skip
  entry --> checkpoint --> resume --> entry
  entry --> sendback --> entry
  entry --> forward
```

### 2.4 Judgement — who decides what, on what evidence

Three deciders, strictly separated: **deterministic verifiers decide
facts** (does it compile, do tests pass, is the hash the approved
hash); **the model proposes** (classification, plan, patch, entry
point) with confidence and evidence attached; **the human decides
ambiguity and risk** (intent, scope, tradeoff, merge). A model
output that cannot cite its evidence is a suggestion, not a
judgement, and the UI labels it as such.

**Judgement matrix:**

| Decision | Decider | Evidence required | Override path |
|---|---|---|---|
| Entry station / station plan | Assessment rule proposes, human confirms (auto only low tier + complete evidence) | State-discovery evidence (§2.3) | Human picks another entry; recorded |
| Station skip | Rule (exit criteria verified) | Artifact + verifier results on exact hash | Human may force-run a skipped station; human may not force-skip a tier-forbidden station |
| Risk tier | Rule from blast radius/data class/reversibility; model may raise, never lower (§2.1) | Diff scope, data class, policy | Human may raise; lowering needs dual approval + reason |
| Plan / spec | Model drafts, human approves | Acceptance checks, alternatives, budget | Human edits/rejects with reason |
| Patch acceptance | Verifier (facts) then review gate by tier (§2.1) | Build/test/eval results, diff, evidence pack | Human reject → send-back (§2.3) |
| Merge | Human, hash-bound | CI green on approved hash, branch policy satisfied | No override of branch policy; new commit = new approval |
| Autonomy promotion | Human, dual for increases (§2.2) | Gate history over consecutive runs, eval delta | Demotion automatic on gate failure; promotion never automatic |
| Ambiguity / underspecification | Human | Clarification questions (§2.4) | Proceed-on-assumptions only low tier, assumptions logged |

**Ambiguity handling.** An underspecified work item does not get
guess-and-build. The triage/spec station generates specific
clarification questions (not "please clarify" — the actual missing
decisions, with options where inferable), parks the ticket in
Work → Needs me with those questions, and stops. On low risk tier
only, policy may allow proceeding with an **assumption log**: every
assumption recorded on the ticket and surfaced in the PR evidence
pack, so a reviewer sees exactly what was guessed. High/critical
never proceeds on assumptions.

**Confidence calibration.** Raw model confidence is not trusted.
Confidence is calibrated per station against eval history (when the
repair station says 0.9, how often was it right on held-out tasks),
and thresholds route on calibrated confidence: below threshold →
escalate model tier (local → cloud, §6.2) or to human, per policy.
Disagreement between local SLM and cloud/shadow model is itself a
signal: verifier arbitrates where a deterministic check exists,
human arbitrates where it does not, and the disagreement pair is
logged as fine-tune/eval data (§6.2 shadow). Confidence, calibration
bucket, and routing outcome are on every trace.

**Decision records.** Every judgement — entry, skip, tier,
override, approval, send-back — is recorded with rationale, evidence
refs, actor (human/rule/model+version), and timestamp, on the ticket
and in the audit log (§8). Overrides are labelled data: they feed
evals and fine-tuning (a human overriding the entry point is a
training signal about assessment quality), and **override rate per
station** is a health metric on Factory — a station humans override
constantly is miscalibrated or mis-scoped, and the design treats
that as a defect to fix, not a user to train.

### 2.5 Backward and forward compatibility — old work survives upgrades

Stations, models, prompts, providers, and config all change while
work is in flight. Compatibility rule: **an upgrade must never
invalidate completed work, strand in-flight work, or make old
evidence unreadable.** Everything that crosses a boundary is
versioned; everything versioned has a stated reader/writer rule.

**Versioned contracts:**

- **HandoffPacket schema** (§3.1) carries `schemaVersion`; station
  contracts are semver'd per station; trigger/config schemas
  (§2.2, §7) carry `schemaVersion`; REST API is `/api/v1` (§8.2);
  prompt packs, model/adapter, routing policy, and eval suites are
  version-pinned per run and recorded on the ticket and packet.
- **Additive = minor, breaking = major.** New optional fields,
  new stations, new trigger types are minor. Removing/renaming a
  field, changing acceptance semantics, or changing a verifier's
  meaning is major and ships with a migrator.
- **Reader accepts N-1, writer writes current.** A station reading a
  packet one schema version behind migrates it in memory; two
  versions behind is a human-visible error with a migration action,
  never a silent misread.
- **Unknown fields are preserved, not dropped** (forward
  compatibility): a packet written by a newer station version,
  read by an older harness, round-trips its unknown fields intact,
  so downgrade/rollback (§2.2) does not destroy evidence.

**In-flight work across upgrades.** Work started on config/model/
station version X **finishes on X** unless a human migrates it:
version pins on the ticket (§2.3 checkpoint) make this mechanical,
not aspirational. Migration is explicit and scoped: re-verify only
the stations affected by the version change (a new review prompt
pack re-runs Review, not Implement), show the delta, record the
migration as a decision (§2.4). Old handoff packets remain readable
after upgrade — evidence packs from last month open in today's UI.
Eval baselines are tagged with model/config/prompt versions so
scores stay comparable across time; the Phase 3 checkpoint caveat
(training base Qwen3-4B-Instruct-2507 vs Ollama `qwen3:4b` baseline)
is the worked example of why an untagged score is not a baseline.

**Provider and data compatibility.** Adapter capabilities (§4.0) are
versioned with the adapter; provider API deprecations are caught by
the adapter contract tests (§4.13) as the compatibility gate, run
on schedule against sandbox projects, not discovered by a failed
ticket. Generated pipeline files (§4.10) are a compatibility
surface: spec version stamped in the generated file, drift detected,
adopt/regenerate/pin chosen by a human. Memory index, traces, and
dataset formats carry versions with migrators; a memory index built
by an older embedder is re-indexed or read with its original
embedder, never silently mixed. Config/model rollback (§2.2)
restores prior behavior for **new** work; completed work keeps the
versions it completed under, and its evidence stays valid.

**Compatibility matrix:**

| Artifact | Versioned by | Backward rule (new reads old) | Forward rule (old reads new) | Migration |
|---|---|---|---|---|
| Handoff packet | `schemaVersion` | Reader accepts N-1, migrates in memory | Unknown fields preserved round-trip | Migrator per major version |
| Station contract | Semver per station | In-flight ticket finishes on pinned version | New station version does not claim old tickets | Human migration, re-verify affected stations only |
| Config / triggers / prompt packs | Config version (§2.2) | Prior versions readable, rollback restores | Unknown keys preserved, warned | Diff + eval-before-promote |
| Model / adapter | Registry version (§6.1) | Old adapter remains runnable for replay | New model never silently replaces pinned run | Promotion via change flow; baselines re-tagged |
| REST API | `/api/v1` path | v1 supported while clients exist | Additive fields only within v1 | v2 with overlap window |
| Provider adapters | Adapter + capability version | Contract tests vs provider sandbox | Capability flags degrade gracefully (§4.0) | Adapter update via change flow |
| Generated pipeline files | Spec version stamp (§4.10) | Drift detected vs spec | Human edits adopted or pinned | Adopt / regenerate / pin |
| Memory index / traces / datasets | Format + embedder version | Migrator or original-embedder read | Unknown record fields preserved | Re-index / migrate job, resumable (§2.3) |


---

## 3. Software-factory stations catalog

![The fourteen software-factory stations as a production line; built stations show gate scores.](diagrams/station-pipeline.svg)

*The fourteen software-factory stations as a production line; built stations show gate scores. Mermaid source for this diagram remains in the text below as the editable original.*

A station is a small single-job worker: narrow input contract, narrow
output contract, deterministic verifier, measurable gate. Stations are
configured in one catalog; the UI shows contract, gate history, routing,
and tools per station — no station is a black box.

```mermaid
flowchart LR
  subgraph intakeStations["Intake Stations — decide what work is"]
    triageS["Triage — classify and route work items"]
    readinessS["Codebase Readiness — score repo agent-readiness"]
    specS["Spec and ADR — acceptance checks and architecture decision record"]
  end
  subgraph buildStations["Build Stations — produce the change"]
    implementS["Implement — code from approved spec"]
    repairS["Build-Break Repair — fix compiler errors, built, gate 45 of 50"]
    testGenS["Test Generation — tests from acceptance checks"]
    depS["Dependency Upgrade — version bumps with changelog risk notes"]
    lintS["Lint Debt — mechanical cleanups in bulk"]
  end
  subgraph assureStations["Assurance Stations — judge the change"]
    reviewS["Code Review — seeded-defect recall, built, gate 5 of 10"]
    securityS["Security and CVE — vulnerable dependency and secret findings"]
    flakyS["Flaky Test — quarantine, root-cause, deflake"]
  end
  subgraph shipStations["Ship Stations — communicate and learn"]
    docsS["Docs — keep docs true to code"]
    releaseS["Release Notes — from merged PRs and work items"]
    incidentS["Incident and Postmortem — timeline from traces and pipelines"]
  end
  triageS --> readinessS --> specS --> implementS --> repairS --> testGenS
  testGenS --> reviewS --> securityS --> docsS --> releaseS
  depS --> repairS
  lintS --> reviewS
  flakyS --> testGenS
  incidentS --> triageS
```

| Station | Purpose | Input contract | Output contract | Deterministic verifier | Approval gate | Routing default | MCP tools | Status | Measurable gate |
|---|---|---|---|---|---|---|---|---|---|
| Intake / Triage | Classify, dedupe, route work | Work item fields + repo context | `{class, priority, duplicate_of, route, confidence}` | Schema; duplicate check vs open tickets | Reject/close human-filed items | Local SLM; cloud if confidence < threshold | Work-item provider, memory search | Candidate | ≥90% agreement with human labels on 100-item set |
| Codebase Readiness | Score agent-readiness (Phase 4 candidate 2) | Repo path (read-only) | `{score, gaps[] severity-sorted, fixes[]}` | Checks are deterministic probes (build/test discoverable, lint config, AGENTS.md, CODEOWNERS) | None (read-only) | None/local summary | Filesystem (jailed), git log | Candidate | Score predicts repair/review success across seeded repos |
| Spec / ADR | Acceptance checks + decision record | Ticket + codebase context | ADR markdown + `{acceptance_checks[]}` machine-readable | Schema; checks must be executable or explicitly manual | **Plan approval** | Cloud-first allowed, local draft | Memory/RAG, repo search | Candidate | ≥80% checks executable; zero spec-less implementations |
| Implement | Code from approved spec | Spec + acceptance checks + repo snapshot | Patch (diff) + `{summary, files_touched}` | Build + tests + acceptance checks | PR approval (hash-bound) | Local-first cascade | Filesystem, build, git | Candidate (agent loop exists) | Acceptance checks pass; diff within declared scope |
| Build-Break Repair | Fix compiler errors | Broken file + compiler diagnostics | `{"root_cause","patched_file_content"}` complete file | `dotnet build`; identifier-preservation guard | Auto in sandbox; PR gate downstream | Local SLM (Phase 3 target) | Build | **Built — 45/50** | ≥45/50 held-out; interpolation ≥3/5 post-tune |
| Code Review | Find defects pre-merge | Diff + surrounding context | `{"findings":[{severity,category,title,evidence,fix,test}]}` | Schema; seeded-defect eval | Findings advisory; blocking only for security class by policy | Local SLM; cloud second opinion on security findings | Repo search, memory | **Built — 5/10** | ≥7/10 incl. ≥1 concurrency post-tune |
| Test Generation | Tests from acceptance checks | Spec checks + code under test | Test files + coverage delta | Tests compile, pass, and fail on mutated code (mutation spot-check) | PR gate | Local-first | Build, test runner | Candidate | New tests kill ≥70% of seeded mutants **[unverified threshold — set after pilot]** |
| Flaky Test | Deflake CI | Failing test + history | `{root_cause, quarantine_or_fix, evidence}` | Re-run N times in sandbox; flake rate before/after | Quarantine needs human yes | Local | Pipeline provider, test runner | Candidate | Flake rate of treated tests → <1% over 50 runs |
| Security / CVE | Vuln + secret findings | Dependency graph + diff | Findings in review contract shape | Scanner output is the verifier (e.g. `dotnet list package --vulnerable`); secret scan deterministic | **Yes** before auto-fix PR merges | Local; cloud explains, never decides | Package registry metadata, secret scanner | Candidate | Zero known-critical shipped; false-positive rate tracked |
| Dependency Upgrade | Safe version bumps | Package + target version | Patch + `{changelog_risks[], breaking_changes[]}` | Build + full tests + CVE delta | PR gate; major bumps human-plan first | Local | Registry, build | Candidate | ≥95% patch/minor upgrades green without human edit |
| Lint Debt | Mechanical cleanup | Lint report | Patch, formatting-only where claimed | Linter clean + diff classifier proves no semantic change | Bulk auto-PR, sampled human review | Local / deterministic fixers first, model last | Linter | Candidate | Zero semantic diffs in sampled audit |
| Docs | Docs true to code | Code change + doc set | Doc patch | Link check, snippet compile where applicable, stale-reference grep | PR gate (low-risk class) | Local-first | Memory/RAG, filesystem | Candidate | Zero broken links; stale API mentions → 0 |
| Release Notes | Notes from merged work | Merged PRs + linked work items | Notes markdown grouped by type | Every entry links a PR/work item; no orphan claims | Human publish | Local draft, cloud polish optional | Repository + work-item providers | Candidate | 100% entries traceable to PR/work item |
| Incident / Postmortem | Timeline + actions | Pipeline runs, traces, alerts | Postmortem draft + `{action_items[]}` | Timeline entries cite run/trace IDs | Human owns final | Cloud-first allowed (synthesis) | Pipeline provider, traces | Candidate | Action items filed as work items within 1 day |

Catalog UI per station: purpose line, contract viewer (input/output
schema), verifier description, gate score history sparkline, routing
policy, MCP tools with risk tiers, autonomy level per repo, last runs,
"Run on sample" button. A station without a measurable gate cannot be
enabled for autonomous mode — that rule is enforced in config validation.

### 3.1 Acceptance criteria, evals, and handoff per station

Every station run is a contract with three checks: **entry criteria**
(may it start), **exit/acceptance criteria** (did it succeed —
deterministic checks first; model-judged criteria only where no
deterministic check exists, labelled `[model-judged]` and never the
sole gate for high/critical), and a **handoff packet** the next
station validates before starting. A station that cannot state all
three cannot be enabled beyond observe/suggest.

**Common handoff packet** (one contract, all stations):

```csharp
public sealed record HandoffPacket(
    int SchemaVersion,                                // §2.5: reader accepts N-1, unknown fields preserved
    string TicketId, string FromStation, string ToStation,
    string ArtifactRef, string ArtifactHash,          // diff/plan/report; approval binds here
    IReadOnlyList<VerifierResult> VerifierResults,    // name, pass/fail, evidence ref
    IReadOnlyList<string> AcceptanceChecks,           // ids from spec, each pass/fail/manual
    IReadOnlyList<string> OpenRisks,                  // unresolved findings, known gaps
    BudgetConsumed Budget,                            // tokens, cost, sandbox minutes, wall time
    string TraceId, string ConfigVersion,             // pinned config/prompt/model versions
    ReviewState Review);                              // gate type, approver, approved hash, SLA
// Next station entry check = schema valid + hash matches artifact +
// required verifier results present and passing + review satisfied
// for the risk tier. Any failure returns the packet with reason;
// it never silently proceeds.
```

| Station | Entry criteria | Exit / acceptance criteria | Eval suite + gate | Handoff to next |
|---|---|---|---|---|
| Triage | Work item fields present; repo selected | Schema valid; duplicate check run; confidence recorded; reject only with reason + human gate | 100 labelled items, ≥90% agreement; held-out refresh quarterly | Class, priority, route, confidence → Readiness/Spec |
| Readiness | Repo readable, read-only sandbox | All probes executed (build/test discoverable, lint, AGENTS.md, CODEOWNERS); gaps severity-sorted | Seeded repos with known gaps; score predicts repair/review success | Score + gaps; below threshold blocks Implement, files gap tickets |
| Spec/ADR | Triaged ticket; context retrieved | Acceptance checks machine-readable; each executable or marked manual; alternatives recorded; plan approved (§2.1) | ≥80% checks executable on golden tickets; `[model-judged]` spec clarity sampled | ADR + checks + budget + station plan → Implement |
| Implement | Approved spec; readiness pass; sandbox provisioned | Build + tests + acceptance checks pass; diff within declared scope; no secret-class egress | Golden feature tasks; scope-violation rate = 0 | Diff + hash + verifier results → Repair/Test/Review |
| Build-Break Repair | Broken file + diagnostics; identifier list captured | `dotnet build` green; identifier-preservation guard pass; complete-file contract valid | **Built: 45/50 held-out**; post-tune interpolation ≥3/5, no regression (pre-registered gate) | Patched file + root cause + build log → Review/PR |
| Code Review | Diff + context; review contract loaded | Findings schema valid; each finding has evidence/fix/test; security findings flagged for gate | **Built: 5/10 seeded**; post-tune ≥7/10 incl. ≥1 concurrency | Findings packet → Implement (fix) or PR threads |
| Test Generation | Acceptance checks; code under test | Tests compile, pass on good code, fail on mutated code (spot-check) | Seeded mutants, kill rate ≥70% **[unverified threshold — pilot first]** | Test files + mutation report → Review/CI |
| Flaky Test | Failure history ≥ N runs | Root cause class assigned; quarantine/fix evidence; re-run protocol completed | Treated tests flake <1% over 50 runs | Quarantine/fix + history → CI policy / Implement |
| Security/CVE | Dependency graph + diff; scanner available | Scanner run recorded; criticals have fix or dual-approved waiver with expiry | Seeded vulnerable deps; zero known-critical shipped; FP rate tracked | Findings + CVE delta → Dependency/Implement |
| Dependency Upgrade | Package + target; changelog fetched | Build + full tests green; CVE delta non-worse; breaking changes listed | Patch/minor ≥95% green without human edit | Patch + risk notes → Repair/Review |
| Lint Debt | Lint report; formatter pinned | Linter clean; diff classifier proves no semantic change | Sampled audit: zero semantic diffs | Patch + classifier proof → Review (sampled) |
| Docs | Code change merged/known; doc set indexed | Link check pass; snippets compile where applicable; stale refs = 0 | Broken-link and stale-API counts on golden changes | Doc patch → PR (low-risk class) |
| Release Notes | Merged PRs + linked work items in range | Every entry links PR/work item; no orphan claims; grouping by type | 100% traceability on golden ranges | Notes draft → human publish gate |
| Incident/Postmortem | Incident declared; traces/pipelines accessible | Timeline entries cite run/trace IDs; action items filed as work items | Action items filed ≤1 day; `[model-judged]` completeness sampled | Postmortem + action tickets → Triage |

**Eval discipline** (all stations): golden/seeded sets are held out
from training and prompt tuning; thresholds pre-registered before a
model/prompt/config change is evaluated, with an inconclusive band
(small deltas need the untuned/base comparison, as in the Phase 3
gate scorecard); regression on any safety suite (injection 2/2,
secret scan) blocks promotion regardless of headline score. Eval
history is per station + per model/config version, so "did the new
adapter help repair but hurt review" is one screen.

**Factory station detail** therefore shows: contract (input/output
schema), entry/exit criteria as a live checklist during a run (each
check ticking with evidence), eval history and gate status with
autonomy level (§2.1), review policy for the repo, routing policy
(§6), and handoff preview — the exact packet the next station will
receive, hash included, before it is sent.

```mermaid
flowchart LR
  entry["Entry Check — packet schema, hash, verifiers, review satisfied"]
  station["Station Run — narrow contract, sandbox, budget cap"]
  exit["Exit Criteria — deterministic first, model-judged labelled"]
  packet["Handoff Packet — artifact hash, evidence, risks, budget, trace"]
  entry -->|"pass"| station --> exit -->|"pass"| packet --> entry
  entry -->|"fail, return with reason"| station
  exit -->|"fail, repair loop or escalate"| station
```

---

## 4. Integrations approach — mix-and-match provider adapters

One rule: **the factory speaks normalized contracts; providers are
adapters.** Repository, CI/CD, work items, model providers, MCP
servers and sandbox are independent categories. The user picks one
provider per category per project in setup (§2.2); stations, process
(§2), review gates (§2.1) and UI (§1, §9) never change. Config holds
org/project/repo/job names and **environment-variable names for
secrets only** — never secret values (existing control-plane rule).

Mix-and-match is explicit and expected, e.g. GitHub repository +
Jenkins CI + Azure Boards work items + OpenRouter models + local
sandbox; or Azure Repos + Azure Pipelines + local tickets. There is
no all-in-one-vendor assumption, and no category requires another
category's vendor. A **project profile** in `.spindle/config.json`
selects providers; multiple projects/repos are supported, each with
its own profile, policy and budgets:

```jsonc
// .spindle/config.json (excerpt) — secret VALUES never appear here
{
  "projects": [{
    "id": "spindle", "name": "SpindleHarness",
    "repository":  { "provider": "github",        "repo": "shiladitya-ai/slm-agent-harness", "authEnv": "SPINDLE_GITHUB_APP_KEY" },
    "cicd":        { "provider": "jenkins",       "baseUrl": "https://jenkins.internal/", "job": "spindle/verify", "authEnv": "SPINDLE_JENKINS_TOKEN" },
    "workItems":   { "provider": "azure-boards",  "org": "…", "project": "…", "authEnv": "SPINDLE_ADO_TOKEN" },
    "models":      { "providers": ["local-ollama", "openrouter"] },
    "sandbox":     { "provider": "local-jail" },
    "mcp":         { "servers": ["spindle-builtin"] }
  }]
}
```

### 4.0 Provider matrix

| Category | Providers | Role in the factory |
|---|---|---|
| **Repository** | Local Git (zero-cloud default) · GitHub · Azure Repos | Branches, commits, pull requests, review threads, status checks, branch protection read |
| **CI/CD** | Local verifier (`dotnet build/test` in sandbox) · GitHub Actions · Azure Pipelines · Jenkins (self-hosted) | Build/test/verify runs, logs, test results, artifacts, required checks |
| **Work items** | Local tickets (default) · Azure Boards · GitHub Issues *(Jira: future adapter, same contract)* | Intake queue, state sync, evidence comments |
| **Model providers** | Local Ollama/llama.cpp · OpenRouter · Together · Fireworks · Azure AI Foundry · direct vendor APIs (§4.7) | Teacher / inference / judge / shadow under data-terms policy |
| **Sandbox** | Local workspace jail (default) · Azure Container Apps Jobs (§5) · *Jenkins agent / GitHub self-hosted runner as execution hosts* | Where untrusted station code runs; execution host ≠ sandbox boundary — jail/network policy still applies |
| **MCP servers** | Built-in (read-only, workspace-jailed) · marketplace servers | Tools stations may call, per-station allowlist |

Defaults keep a fresh clone useful with zero cloud: Local Git + local
verifier + local tickets + local model + local jail. Every external
provider is an upgrade the user opts into per category, tested from
its Connect card before it can affect work.

**Normalized contracts.** Adapters implement these; nothing above
the contract knows a vendor name. Capability flags drive graceful
degradation in process and UI (below).

```csharp
public sealed record ProviderCapabilities(
    bool SupportsDraftPr, bool SupportsStatusChecks,
    bool SupportsReviewThreads, bool SupportsBranchProtectionRead,
    bool SupportsWebhooks, WebhookSigning Signing,   // Hmac | Basic | Token | None
    bool SupportsArtifacts, bool SupportsTestResults,
    bool SupportsCancelRun, bool SupportsRequiredChecks);

public interface IRepositoryProvider {
    ProviderCapabilities Capabilities { get; }
    Task<RepoSnapshot> CloneOrFetchAsync(RepoRef repo, string dest, CancellationToken ct);
    Task<string> CreateBranchAsync(RepoRef repo, string branch, string fromRef, CancellationToken ct);
    Task<CommitRef> CommitAndPushAsync(RepoRef repo, string branch, string message, CancellationToken ct);
    Task<PullRequest> CreatePullRequestAsync(PrRequest request, CancellationToken ct);
    Task PostReviewThreadAsync(PullRequestRef pr, ReviewThread thread, CancellationToken ct);
    Task SetStatusCheckAsync(RepoRef repo, string sha, CheckResult check, CancellationToken ct);
    Task<BranchProtection> GetBranchProtectionAsync(RepoRef repo, string branch, CancellationToken ct);
    Task<IReadOnlyList<PolicyBlocker>> GetPolicyBlockersAsync(PullRequestRef pr, CancellationToken ct);
}
public interface IPipelineProvider {
    ProviderCapabilities Capabilities { get; }
    Task<PipelineRun> TriggerAsync(PipelineRef pipeline, PipelineInputs inputs, CancellationToken ct);
    Task<PipelineRun> GetRunAsync(PipelineRunRef run, CancellationToken ct);   // state, conclusion, timings
    Task<string> GetLogAsync(PipelineRunRef run, CancellationToken ct);        // failure excerpt first
    Task<IReadOnlyList<TestResult>> GetTestResultsAsync(PipelineRunRef run, CancellationToken ct);
    Task<IReadOnlyList<Artifact>> ListArtifactsAsync(PipelineRunRef run, CancellationToken ct);
    Task CancelAsync(PipelineRunRef run, CancellationToken ct);
    Task RegisterRequiredCheckAsync(RepoRef repo, string branch, string checkName, CancellationToken ct);
}
public interface IWorkItemProvider {
    ProviderCapabilities Capabilities { get; }
    Task<IReadOnlyList<WorkItem>> QueryAsync(string query, CancellationToken ct);
    Task<WorkItem> GetAsync(string id, CancellationToken ct);
    Task TransitionAsync(string id, string targetState, string comment, CancellationToken ct);
    Task CommentAsync(string id, string markdown, CancellationToken ct);
    Task AttachAsync(string id, string name, Stream content, CancellationToken ct);
}
public interface ISandboxProvider { /* §5 */ }
public interface IModelProvider   { /* §4.7 */ }
public interface IIntegrationHook {
    string Provider { get; }                  // "github" | "azure-devops" | "jenkins" | …
    bool Authenticate(HookRequest request);   // per Signing capability
    IntegrationEvent Normalize(HookRequest request); // payload is a hint, never truth
}

// Normalized entities — vendor payloads stop at the adapter boundary
public sealed record PullRequest(string Id, string Title, string SourceBranch,
    string TargetBranch, string HeadSha, bool IsDraft, string Url, PrState State);
public sealed record PipelineRun(string Id, string Pipeline, string Ref, string Sha,
    RunState State, RunConclusion? Conclusion, string Url, DateTimeOffset StartedAt);
public sealed record CheckResult(string Name, CheckState State, string Summary, string? DetailsUrl);
public sealed record Artifact(string Name, long SizeBytes, string Url, string? Sha256);
public sealed record WorkItem(string Id, string Type, string Title, string State,
    string? AcceptanceCriteria, string Url, long Revision);
public sealed record IntegrationEvent(string Type, string Provider, string EntityRef,
    long? Revision, string DedupeKey, DateTimeOffset ReceivedAt, string RawPayloadRef);
```

**Capability negotiation / graceful degradation** — process reads
capabilities, never provider names:

| Missing capability | Degradation (automatic, shown in UI) |
|---|---|
| No draft PR (Local Git; some Jenkins-centric flows) | PR/branch labelled `spindle:draft`, auto-merge disabled for the project |
| No status checks on repo provider | Poll pipeline provider; post evidence comment on PR/work item; required-check step becomes human-visible checklist item |
| No webhooks / unsigned webhooks | Poll-first (§4.11); hooks, if any, are hints re-fetched via API |
| No test-results API | Parse JUnit/TRX artifact; else log excerpt only, labelled lower-evidence |
| No artifacts | Evidence pack stored in harness trace store, linked by deep link |
| No branch-protection read | UI shows "protection unknown — verify manually"; never assume unprotected = safe |

Cross-provider composition is the point: a Jenkins build result is
posted by the harness as a GitHub check run or Azure PR status via
`IRepositoryProvider.SetStatusCheckAsync` (§4.9); a GitHub Actions
failure becomes repair-station input exactly like an Azure Pipelines
or Jenkins failure, because all three normalize to `PipelineRun` +
`TestResult[]` + log excerpt.


### 4.1 Azure DevOps adapter — Boards (work items)

- **Intake**: WIQL (Work Item Query Language) query per project defines
  the factory queue, e.g. `SELECT [System.Id] FROM WorkItems WHERE
  [System.TeamProject] = @project AND [System.State] <> 'Closed' AND
  [System.Tags] CONTAINS 'spindle'`. WIQL intake via
  `POST /{org}/{project}/_apis/wit/wiql?api-version=7.1`, then batch-fetch
  fields (≤200 IDs per call) [3][4]. Poll as fallback; service hook as
  primary (§4.4).
- **Work item types**: Bug, Task, User Story/Feature map to ticket
  classes; type-specific required fields validated at triage (repro steps
  for Bug, acceptance criteria for Story) — missing fields bounce back
  with a comment, not silent failure.
- **State sync back**: ticket transitions mirror to work-item state via
  JSON Patch `PATCH /_apis/wit/workitems/{id}` respecting the process
  workflow's allowed transitions (read from the work-item-type
  definition; never `bypassRules`) [3]. Harness states map explicitly:
  Triaged→Active, In Factory→Active+tag, Awaiting Approval→Active+tag,
  Done→Resolved/Closed per project policy. Mapping is config, shown in
  Integrations UI, dry-run diff before apply.
- **Comments/attachments**: evidence pack (verifier output, run deep
  link, PR link, gate scores) posted as work-item comment; large traces
  attached or linked, never pasted whole. Every harness comment is
  signed as the harness identity with run ID — auditability.

### 4.2 Azure DevOps adapter — Repos (branches and pull requests)

- Branch per ticket: `spindle/{workItemId}-{slug}` from target branch;
  station commits only there, only in sandbox.
- PR creation: `POST /_apis/git/repositories/{repoId}/pullrequests` with
  full refs (`refs/heads/...`), reviewers, `isDraft: true` default, and
  `workItemRefs` linking the work item [3]. Description = evidence pack:
  spec checks, verifier results, CI link, approval hash, trace link.
- **Branch policies are respected, never bypassed**: minimum reviewers,
  build validation, comment resolution, linked-work-item check [2].
  The harness reads policy evaluations and shows blockers in Run Detail;
  `bypassPolicy` is not used.
- Review threads: review-station findings post as PR threads with
  evidence; human replies sync back to the ticket. Votes read
  (approve=10 … reject=-10) [3]; harness never votes on its own PR.

### 4.3 Azure DevOps adapter — Pipelines (CI/CD)

- YAML pipeline in repo (`azure-pipelines.yml`): `trigger:` for CI on
  main, PR validation via **branch-policy build validation** for Azure
  Repos (the `pr:` YAML trigger applies to GitHub/Bitbucket repos;
  Azure Repos PR builds are queued by branch policy) [5][6]. Design
  encodes this distinction in the adapter so users don't debug a `pr:`
  block that never fires.
- Status checks: pipeline result + custom status (verifier gate,
  review-station summary) posted to the PR; required checks configured
  as branch policy, surfaced in Approvals detail.
- Artifacts/test results: `PublishTestResults@2` (VSTest/TRX),
  pipeline artifacts for build output [5]; harness reads run state,
  logs, and test results via Pipelines/Build REST APIs, parses failures
  into repair-station input. Queue runs via
  `POST /_apis/pipelines/{pipelineId}/runs` when a station needs a
  validation build outside PR flow [3].
- Deploy: environments with approvals/checks in Azure Pipelines;
  harness approval (§2 step 9) is upstream of, and does not replace,
  environment approval.

### 4.4 Azure DevOps adapter — service hooks (events in)

Subscriptions (Project settings → Service hooks, or Subscriptions REST
API) for: `workitem.created/updated/commented`,
`git.pullrequest.created/updated/merged`, `git.push`, `build.complete`
[1][7]. Consumer = Web Hooks (`webHooks`/`httpRequest`) POSTing JSON to
the harness endpoint.

Security facts that shape the design:
- **Azure DevOps does not sign webhook payloads.** Authentication is the
  Basic-auth username/password chosen on the subscription, sent on every
  request over HTTPS; it authenticates the sender, not the body, and
  gives no replay protection [7][8]. (GitHub webhooks, by contrast, are
  HMAC-signed — the GitHub adapter verifies `X-Hub-Signature-256`; do
  not port that assumption to Azure DevOps.)
- Therefore: HTTPS only, constant-time credential compare, credentials
  from env vars, IP allowlist where feasible, and **treat payload as a
  hint, not truth** — re-fetch the work item/PR/build via REST before
  acting. That re-fetch is the real integrity check.
- **Idempotency**: dedupe on `notificationId`/`id` + `eventType`;
  ordering is not guaranteed, so compare `createdDate` and work-item
  `rev` before applying updates [7]. `git.pullrequest.merged` fires on
  merge *attempt* — check `resource.mergeStatus == succeeded` [7].
- **Probation**: non-2xx responses (except 408/502/503/504) put the
  subscription on probation and events are lost [7]. Endpoint therefore
  acks fast (validate auth → persist raw event → 200) and processes
  async from a durable inbox table; Integrations UI shows last delivery,
  probation state, and a "replay from poll" recovery (WIQL catch-up).
- Local-first reality: a laptop harness has no public HTTPS endpoint.
  Options in order: (a) poll-only mode (WIQL + PR/build polling, zero
  inbound surface — default), (b) tunnel/relay the user controls,
  (c) small cloud relay (e.g. Azure Function) forwarding to the harness.
  UI states which mode is active; hooks are an optimization, never a
  correctness dependency.

### 4.5 Auth and secrets — per provider, least privilege

Normalized contracts are §4.0; this is who the harness acts as.
Rules for every provider: service identity preferred over user
identity (actions attributable to the harness, survives personnel
change); least-privilege scopes; secret referenced by env-var name in
`.spindle/config.json`, value never stored, logged or committed;
expiry/rotation surfaced on the Connect card before it breaks work;
one identity per provider, revocable independently; **the harness
never approves or votes on its own PR on any provider**.

| Provider | Preferred auth | Fallback | Least-privilege scope shape |
|---|---|---|---|
| GitHub | **GitHub App** — own identity, fine-grained per-repo permissions, ~1h installation tokens [18][19] | Fine-grained PAT, expiry set | Contents read/write (station branches), Pull requests write, Checks write, Issues write, Actions read/write; Metadata read. No admin, no workflow-file write unless pipeline-as-code generation (§4.10) is enabled for that repo |
| Azure DevOps | **Entra ID** — service principal / managed identity, ~1h tokens, Conditional Access [9][10] | Org-scoped PAT, short lifetime (global PATs retire Jan 27, 2027 [9]) | Work Items read/write (`vso.work_write`), Code read/write (`vso.code_write`), Build read/execute (`vso.build_execute`) **[verify exact scope names at implementation]** |
| Jenkins | Dedicated service user + **API token** (Basic auth; token-authenticated requests are exempt from the CSRF crumb) [20] | Per-job trigger token (trigger-only, no read) | Job read + build/cancel on the project's jobs/folder only; no Overall/Admin, no Script Console, no credentials-store read. Crumb flow (`/crumbIssuer/api/json`) only if password auth is forced — adapter supports it, UI warns |
| Model providers | Env-var API key / Entra for Foundry (§4.7) | — | Per-provider spend cap + role restrictions enforced in router |
| Local | OS user, workspace jail | — | No secrets; the zero-cloud default |

Legacy Azure DevOps OAuth apps are deprecated in favor of Entra ID
OAuth [10]. Token health (expiry date, last successful call, scope
drift vs required) is a Connect-card field; an expiring token is a
Home "needs you" item, not a surprise mid-run.

### 4.6 Integrations architecture

![Integrations architecture: factory core, normalized contracts, provider adapters.](diagrams/integrations-architecture.svg)

*Integrations architecture: factory core, normalized contracts, provider adapters. Mermaid source for this diagram remains in the text below as the editable original.*

```mermaid
flowchart LR
  subgraph core["Factory Core — process, stations, review gates, UI; vendor-blind"]
    tickets["Ticket Work-Orders — durable intent, state, evidence"]
    stations2["Stations — narrow contracts, deterministic verifiers"]
    approvals2["Approvals — hash-bound human decisions"]
    inbox["Event Inbox — authenticate, dedupe, persist, acknowledge fast"]
    poller["Poller — correctness without webhooks, catch-up after loss"]
  end
  subgraph contracts["Normalized Contracts — capability flags, normalized entities and events"]
    repoC["IRepositoryProvider — branch, PR, threads, status checks, protection"]
    pipeC["IPipelineProvider — trigger, status, logs, tests, artifacts, cancel"]
    workC["IWorkItemProvider — query, transition, comment, attach"]
    modelC["IModelProvider — chat, models, health, terms and roles"]
    sandboxC["ISandboxProvider — provision, run jailed, teardown, cost cap"]
    hookC["IIntegrationHook — authenticate per signing, normalize to event envelope"]
  end
  subgraph adapters["Adapters — one per provider, contract-tested"]
    localA["Local Adapters — Git, verifier, tickets, jail; zero-cloud default"]
    ghA["GitHub Adapter — App auth, HMAC webhooks, Checks, Actions"]
    adoA["Azure DevOps Adapter — Entra auth, unsigned hooks, policies, Pipelines"]
    jenkinsA["Jenkins Adapter — API token, queue polling, no native PR checks"]
    modelA["Model Adapters — OpenRouter, Together, Fireworks, Foundry, local"]
  end
  subgraph providers["Providers — mix-and-match per project profile"]
    gh["GitHub — repository, Actions CI/CD, Issues"]
    ado["Azure DevOps VSO — Repos, Pipelines, Boards"]
    jk["Jenkins — self-hosted CI/CD, agents as execution hosts"]
    mp["Model Providers — aggregators and cloud base models"]
    mcp["MCP Servers — built-in jailed tools plus marketplace"]
  end
  tickets --> stations2 --> approvals2
  stations2 --> repoC & pipeC & workC & modelC & sandboxC
  inbox --> tickets
  poller --> workC & pipeC
  repoC & pipeC & workC --> localA & ghA & adoA & jenkinsA
  modelC --> modelA --> mp
  hookC --> ghA & adoA & jenkinsA
  ghA --> gh
  adoA --> ado
  jenkinsA --> jk
  stations2 -.-> mcp
```

### 4.7 Third-party model providers (Connect → Model Providers)

Model access is a provider integration like any other: one interface,
cards in Connect, keys by env-var name only, health and spend visible.
Providers differ in the dimension that matters most here — **what
they may do with inputs/outputs, and whether outputs may train the
published SLM** — so that is a first-class field, not fine print.

```csharp
public interface IModelProvider {
    string Id { get; }                       // "local-ollama" | "openrouter" | "together" | "fireworks" | "azure-foundry" | ...
    Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken ct);
    Task<ChatResult> ChatAsync(ChatRequest req, CancellationToken ct); // OpenAI-compatible shape where applicable
    Task<ProviderHealth> HealthAsync(CancellationToken ct);             // latency, error rate, quota
}
// ChatRequest carries: model, messages, max_tokens, temperature,
// response schema, data class, allowed roles, provider pinning
// (aggregators), and budget. The router (§6) refuses a provider whose
// terms/roles do not allow the request's data class or purpose.
```

| Provider | API shape | Data terms (verified Dec 2026, re-check at connect) | Roles allowed by default |
|---|---|---|---|
| **Local (Ollama / llama.cpp)** | OpenAI-compatible local endpoint | Nothing leaves the machine | Teacher (own models), inference, judge, shadow |
| **OpenRouter** (aggregator) | OpenAI-compatible; `provider` object pins routing: `data_collection: "deny"` excludes providers that collect/train, `zdr: true` restricts to zero-data-retention endpoints, `enforce_distillable_text` restricts to models allowing distillation [14] | Terms are per upstream provider — pinning is mandatory, account privacy settings mirror it; unpinned default allows collecting providers [14] | Teacher **only** open-weight + distillable + deny/ZDR pinned; inference, judge, shadow |
| **Together AI** | OpenAI-compatible inference API **[verify endpoint/version at implementation]** | No training on customer data without explicit opt-in; new orgs start with zero retention / prompt storage off; passthrough models blocked under ZDR [15][16] | Teacher (open-weight), inference, judge, shadow |
| **Fireworks AI** | OpenAI-compatible inference API **[verify at implementation]** | No training on prompts/inputs without opt-in; zero retention default for open models, but stateful Responses API retains up to 30 days unless `store: false` — adapter must set it [15][16] | Teacher (open-weight), inference, judge, shadow |
| **Azure AI Foundry** | Foundry model deployments; OpenAI-compatible inference endpoints, Entra ID auth / managed identity, resource keys as fallback [17] | Prompts/completions not used to train foundation models without permission; abuse-monitoring storage may apply, modified abuse monitoring / ZDR by approval; stateful features retain by design [17] | Inference, judge, shadow; teacher only for open-weight deployments whose license + terms allow distillation **[verify per model]** |
| OpenAI / Anthropic / Google direct | Vendor APIs | Paid API data not trained on by default [15], but output terms restrict training competing models | **Inference/judge/shadow only — never teacher for the published SLM** |

Rules enforced in code, shown on the card:
- **Teacher eligibility** = model license permits distillation
  (e.g. Qwen3 Apache-2.0) **and** provider terms permit training on
  outputs **and** routing pinned to non-collecting endpoints. Any
  leg missing → teacher role disabled with reason. This is the
  Dec 26 license check, generalized.
- **Data class routing**: secret-class never leaves local; private
  only to deny/ZDR-pinned or enterprise-terms providers; public
  anywhere enabled.
- **Provider card** (Connect): auth env-var name + test button,
  models enabled, pricing as fetched from provider (displayed with
  fetch date; never hardcoded — stale price is labelled stale),
  data terms summary with link, pinning state, health/latency,
  spend this month vs budget cap, roles allowed, last error.
  Adding a provider is a change-management event (§2.2).
- **Spend guardrails**: per-provider monthly cap, per-ticket budget
  (§6.3), fail-fast on 402/auth errors, retry/backoff on 429/5xx —
  the teacher-pipeline lessons, applied to all inference.

---

### 4.8 GitHub adapter (repository + Actions + Issues)

- **API**: REST primary (PRs, reviews, checks, Actions), GraphQL
  where REST is chatty (PR + checks + reviews in one query)
  **[verify exact endpoints at implementation]**.
- **Auth**: GitHub App preferred — own bot identity, fine-grained
  permissions, installation tokens ~1h [18][19]; fine-grained PAT
  fallback with expiry. Harness comments/checks are attributable to
  the app, never impersonate the user.
- **Webhooks**: HMAC SHA-256 in `X-Hub-Signature-256`, verify over
  raw body with constant-time compare before parsing [18]; dedupe on
  delivery ID; payload still treated as hint + re-fetch (§4.11).
- **Checks**: Checks API check runs (richer: annotations, summary)
  preferred over legacy commit statuses; external CI (Jenkins/Azure)
  results are posted as check runs by the harness (§4.9).
- **Actions**: `workflow_dispatch` for station-triggered runs — with
  the verified trap encoded in the adapter: checks from a
  `workflow_dispatch` run do **not** satisfy required status checks
  on a PR; required checks must come from `pull_request`/`push` (or
  merge-queue) triggered runs, or from an external GitHub App check
  [21]. Generated workflow (§4.10) therefore triggers on
  `pull_request` for PR validation and reserves dispatch for
  ad-hoc/station runs.
- **Branch protection / rulesets**: read-only in the harness —
  required checks, required reviews, dismiss-stale-approvals surfaced
  as policy blockers in Work Detail; harness never edits protection
  or bypasses it, never approves its own PR.
- **Issues** as work items: label `spindle` = factory queue
  (equivalent of the WIQL tag), issue state + labels mirror ticket
  state, evidence as issue comments. Projects fields optional
  **[unverified — verify API shape if adopted]**.

### 4.9 Jenkins adapter (CI/CD, self-hosted)

Jenkins is the self-hosted reality check: powerful, plugin-shaped,
often intranet-only, no native PR or status-check concept. The
adapter absorbs all of that; the factory sees `IPipelineProvider`.

- **Trigger**: `POST /job/{job}/buildWithParameters` (form fields;
  repeat `job/` per folder level) with service-user API token.
  Response is **201 + `Location` queue item, not a build** — poll
  `/queue/item/{id}/api/json` until `executable.number` appears
  (queue item is ephemeral, capture promptly), then poll
  `/job/{job}/{n}/api/json` (`result` null while building;
  SUCCESS/FAILURE/UNSTABLE/ABORTED) [20]. Adapter hides this
  two-phase dance behind `TriggerAsync`/`GetRunAsync`, including
  queue-wait timeout with the queue `why` surfaced in UI.
- **Logs/tests/artifacts**: `consoleText` for logs (failure excerpt
  extracted harness-side); JUnit results via test-report API where
  the JUnit plugin publishes them, else parse archived JUnit/TRX
  artifacts **[verify plugin presence per controller — capability
  probe at connect]**; artifacts listed/downloaded via build
  artifact URLs.
- **Cancel**: `POST /job/{job}/{n}/stop`; queue cancel where still
  queued **[verify per version]**.
- **Webhooks**: no core outbound webhook. Inbound trigger via
  Generic Webhook Trigger plugin (`/generic-webhook-trigger/invoke`,
  JSONPath/XPath extraction, per-job token, optional host whitelist
  and HMAC host verification) [22]; outbound notification via
  notification/HTTP-request plugins **[unverified — plugin-dependent,
  probe at connect]**. Default remains polling (§4.11), which also
  solves intranet-only controllers: harness polls outbound, nothing
  inbound required.
- **No native PR/status checks → cross-provider composition**: the
  harness posts the Jenkins result to the repository provider —
  GitHub check run or Azure PR status — via
  `SetStatusCheckAsync`, with Jenkins build URL as details link.
  Required-check registration (§4.0) then works unchanged. This is
  the canonical mix-and-match proof: GitHub repo + Jenkins CI.
- **Pipeline-as-code**: Jenkinsfile in repo (declarative preferred),
  generated from the verification spec (§4.10); agent labels select
  execution hosts (`agent { label 'spindle-dotnet' }`); Jenkins
  agent is an execution host, not the sandbox boundary (§5 jail and
  network policy still apply to station code).
- **Security caveats, encoded as policy**: Jenkinsfile Groovy runs
  sandboxed on the controller; unapproved method signatures halt
  for admin script approval, and approvals are global [23] — the
  harness must never request/approve signatures, never run an
  untrusted PR Jenkinsfile outside sandbox + human approval, prefer
  pipeline steps over raw Groovy in generated files, and treat
  trusted shared libraries as admin-owned code. Credentials stay in
  Jenkins' credentials store, referenced by ID in generated files,
  never values. Controller/plugin versions are probed at connect;
  capability flags reflect what that controller actually supports.

### 4.10 Pipeline-as-code generation

One **verification spec** per project (in `.spindle/`: build command,
test command, verifier gates, artifact paths, timeout, agent/runner
labels) generates the provider file:

| CI provider | Generated file | PR-validation trigger |
|---|---|---|
| GitHub Actions | `.github/workflows/spindle-verify.yml` | `on: pull_request` (dispatch ≠ required check [21]) |
| Azure Pipelines | `azure-pipelines.yml` | Branch-policy build validation for Azure Repos; YAML `pr:` only for GitHub/Bitbucket repos (§4.3) |
| Jenkins | `Jenkinsfile` (declarative, sandboxed steps) | Multibranch/PR job or harness-triggered `buildWithParameters` + status posted to repo provider (§4.9) |
| Local verifier | none — spec executed directly in sandbox | n/a |

Rules: generated file is checked into the repo with a
`# Generated by SpindleHarness from .spindle/verify.spec — edit the
spec` header; regeneration produces a diff through change management
(§2.2), never a silent overwrite; **drift detection** hashes spec vs
generated file on connect and on run — hand-edits surface as a
Connect warning with three choices (adopt into spec, regenerate,
pin manual file and disable generation for that project). Same spec,
three renderings, contract-tested (§10) so a station's acceptance
criteria (§3.1) mean the same thing on every CI provider.

### 4.11 Event ingress — unified, poll-first

| Provider | Signing | Dedupe key | Default ingress |
|---|---|---|---|
| GitHub | HMAC SHA-256 `X-Hub-Signature-256` [18] | Delivery ID | Poll; webhook optional via relay |
| Azure DevOps | **Unsigned** — Basic auth only, no replay protection (§4.4) | `notificationId` + `rev` | Poll; service hook optional via relay |
| Jenkins | Token (Generic Webhook Trigger) / plugin-dependent [22] | Build URL + number (poll-derived) | **Poll** — intranet controllers may have no inbound path |
| Model/MCP/sandbox | n/a (outbound calls) | Request/run ID | n/a |

Unified rules, all providers: poll-first is the correctness path for
a local-first harness (no public endpoint assumed); webhook relay is
an optional latency optimization, never a dependency. Every payload
is a hint — authenticate per signing capability, persist raw event,
ack fast, dedupe on the envelope key, re-fetch the entity via API
before acting, compare revision/timestamps for ordering. Jenkins
polling uses interval + backoff with jitter, queue-aware (fast while
queued/running, slow when idle), respecting self-hosted load;
outbound-only relay/agent pattern noted for controllers the harness
cannot reach directly (relay polls Jenkins inside the network and
forwards normalized events — **[design only, not built]**).
Probation/loss recovery (§4.4) generalizes: any ingress gap is healed
by poll catch-up, and Connect shows last event, last poll, and gap
state per provider.

### 4.12 Connect UI — provider cards by category

No new nav items: **Connect** tabs become categories —
**Repository / CI-CD / Work Items / Model Providers / Sandbox /
MCP** — replacing vendor-named tabs. Each category tab lists its
provider cards (Local always present as the default) plus the
project-profile selector: which provider is active for this project
in this category, changeable only through change management (§2.2).

Provider card fields: connected state, account/org/controller,
active-for-projects, capability flags (human-readable: "Draft PRs ✓ ·
Status checks ✓ · Webhooks HMAC ✓"), health + last successful call,
last event / last poll, token expiry, spend where relevant (model
providers, cloud sandbox), and **Test connection** (auth + capability
probe + one harmless read; Jenkins probe also reports controller
version and relevant plugins). Degraded card → Connect badge (§1.1)
and a Home needs-you item with the fixing action.

Setup wizard (§2.2) provider step updated: pick per category with
Local pre-selected, connect + test each chosen provider, generate
pipeline-as-code (§4.10) as a reviewed diff, register required
checks where supported, run one golden task end-to-end as the
go-live gate. Project profile editor lives in Connect; multiple
projects switch profiles, never global state.

### 4.13 Adapter contract tests

One contract suite per category contract (§4.0), run against a fake
(in-memory, deterministic) in CI and against one real sandbox
project per provider before that adapter is marked supported:
trigger → status → log/test/artifact retrieval → cancel; PR create
(draft where supported) → thread → status check → policy blockers;
work-item query → transition → comment; webhook authenticate →
normalize → dedupe → re-fetch; capability flags truthful (a flag
claimed but failing is a release blocker). Pipeline-as-code
renderings (§4.10) are golden-file tested per provider.

---

## 5. Cloud sandbox hooks

Default is local; cloud is an escalation with a reason, mirroring model
routing. The sandbox is where untrusted model-proposed code runs — it is
a security boundary, not a convenience.

| Option | Shape | Fit | Notes |
|---|---|---|---|
| **Local workspace jail (default)** | Existing jailed filesystem + allowlisted commands | Repair/review/lint/docs stations; secret-class data | No isolation from host beyond jail today — container/microVM is the known gap in the market table |
| Azure Container Apps Jobs | Run-to-completion container tasks, manual/schedule/event trigger [11] | Batch station runs, parallel repair attempts | Ephemeral, scale-to-zero; job = one station execution |
| Azure Container Apps dynamic sessions / Sandboxes | Managed code execution for untrusted/LLM code; microVM sandboxes with suspend/resume **[verify GA status and pricing]** [12] | Implement station, test generation | Closest match to "agent sandbox" semantics if available in region |
| Azure Container Instances | Single container group on demand | Simple one-off builds | Older primitive; Jobs preferred where available **[unverified preference — validate cold-start/cost]** |
| Microsoft Dev Box | Persistent policy-managed Windows workstation [13] | Human-in-the-loop heavy Windows/.NET work, not per-run station isolation | Wrong granularity for stations; right for the human reviewer |
| GitHub Codespaces | Ephemeral Linux devcontainer per repo [13] | GitHub-adapter users, PR reproduction | Linux-only; per-repo; human environment, not station runtime |

Lifecycle (every provider, via `ISandboxProvider`):
1. **Provision** from pinned image (toolchain versions in config-as-code);
   inject repo snapshot at exact commit; no long-lived secrets — short-
   lived scoped token minted per run (read repo; write only via PR API
   from harness, never from sandbox).
2. **Run station** with CPU/RAM/time/token budgets; network policy
   default-deny egress except package registries allowlist; filesystem
   writable only in workspace.
3. **Collect** diff, verifier output, traces, artifacts — hashed; the
   hash is what approval binds to.
4. **Teardown** always (success, failure, timeout); snapshot retained
   only on failure for debugging, with TTL and explicit delete in UI.
5. **Cost cap** per ticket/day in config; UI shows sandbox minutes and
   estimated cost per run next to model cost — one budget view.

Cloud sandbox is **required** when: code is untrusted beyond jail
assurance (dependency install scripts, arbitrary test code), parallelism
exceeds local machine, clean-room reproduction of CI failure, or policy
forbids executing repo code on the workstation. Local is required when
data class is secret or offline. Router decides by policy; UI shows
where each run executed and why.

---

## 6. Brain — local SLM and cloud base models, routing, optimization

![Brain: local fine-tuned SLM and cloud base models behind one router.](diagrams/brain-model-router.svg)

*Brain: local fine-tuned SLM and cloud base models behind one router. Mermaid source for this diagram remains in the text below as the editable original.*

Brain holds **both** model classes, because the factory's economics
and privacy come from choosing between them per station and per
ticket — not from picking one. Tabs, not nav: **Models / Routing /
Memory / Evals & Gates / Optimization**.

### 6.1 Model registry (Brain → Models)

| Class | Registry fields |
|---|---|
| **Local** — base SLM (e.g. Qwen3-4B), fine-tuned adapter versions, merged GGUF builds | Base checkpoint, adapter version + training dataset version, quantization (e.g. Q4_K_M), context size, VRAM at that context (Phase 0: ~5.0GB @16K), tok/s, TTFT, gate scores **vs untuned base** per station, serving runtime (llama.cpp in harness / Ollama for distribution), publish status |
| **Cloud base models** — via §4.7 providers | Provider, model id, context window, price in/out per 1M (fetched, dated), data terms, training-on-outputs license, roles allowed, latency/error history, spend |

Every model version is immutable in the registry; promoting a new
adapter or cloud model to a station is a change (§2.2) with eval
delta. The registry answers "which exact model produced this run"
from any trace — model, adapter, quantization, prompt-pack version,
decoding settings pinned per run.

### 6.2 Routing (Brain → Routing)

Per-station routing policy, editable as config with diff + approval:

- **Modes**: local-only (secret/offline), local-first cascade (SLM
  tries, verifier grades, cloud escalates only on failure with
  evidence attached), cloud-first (plan/incident synthesis, low
  volume, hard reasoning), shadow (cloud runs in parallel, result
  compared, never shipped — comparison pairs become fine-tune/eval
  data).
- **Escalation triggers**: verifier fail after N local attempts,
  confidence below threshold, task class (e.g. concurrency review),
  context exceeds local window, latency SLA. Every escalation logs
  trigger + cost; escalation rate per station is a headline metric —
  falling escalation at constant gate score is the fine-tune working.
- **Hard rules before choice**: data class (§4.7), budget remaining,
  provider health, teacher-role eligibility. Router explains each
  decision in Run Detail ("local repair failed build twice →
  escalated to cloud, +$0.01, verifier then passed").

```mermaid
flowchart LR
  subgraph brain["Brain — models, routing, memory, evals, optimization"]
    local["Local Models — base SLM, fine-tuned adapters, GGUF quantization, VRAM and gate scores"]
    cloud["Cloud Base Models — provider, price, data terms, roles allowed"]
    router["Router — per-station policy, cascade, escalation triggers, shadow mode"]
    memory["Memory — semantic, episodic, working, procedural stores"]
    evals["Evals and Gates — held-out suites, baselines, regression rules"]
    optim["Optimization — token budgets, caching, context assembly, metrics"]
    local --> router
    cloud --> router
    memory --> router
    evals -.->|"gate held, promote"| local
    optim -.-> router
  end
  router --> stations3["Stations — execute with pinned model and prompt versions"]
  stations3 -->|"traces, verifier results, shadow pairs"| evals
```

### 6.3 Token optimization, memory management, runtime optimization (Brain → Optimization)

Optimization is a budget system with meters, not a bag of tricks.
Every ticket/station/run carries a token + cost budget; the UI shows
a live meter in Work Detail and Run Detail, and the harness stops or
escalates at the cap instead of discovering spend afterwards.

**Context assembly (spend tokens only on evidence)**
- Retrieval top-k with score floor (Phase 2: 10/10 top-5 on
  nomic-embed-text — keep k small, floor high); repo map / symbol
  index instead of whole files; diff-only context for review;
  compiler diagnostics trimmed to the failing span.
- Trace compaction: prior station output enters context as handoff
  packet (§3.1), not raw transcript; long histories summarized with
  the summary itself traced.
- Prompt packs versioned and pinned per run; stable prefix first so
  provider prompt/prefix caching can hit where supported **[verify
  per provider]**; schema-constrained short outputs; per-station
  `max_tokens` caps and thinking-off defaults from Phase 0 evidence
  (thinking-on TTFT 27.5s vs ~2.1s off; schema decoding recovered
  tool JSON 3/3).

**Caching**
- Embedding cache keyed by content hash; verifier-result cache keyed
  by artifact hash (same diff never re-verified); station-input
  dedupe (identical input + config version → reuse result, labelled
  as cache hit in trace); provider prefix cache where available.
  Cache hit rate is reported — a cache that never hits is removed.

**Memory management** (Brain → Memory, existing four stores)
- Semantic (docs/code index), episodic (past tickets/runs), working
  (current ticket state), procedural (learned rules/prompt packs).
  Each store: retention/TTL, compaction policy, index health,
  retrieval cost vs hit benefit shown.
- Poisoning defenses are load-bearing, with evidence: prompt-only
  defense scored 0/2, deterministic observation sanitizer +
  untrusted-data fencing scored **2/2** (Phase 2). Retrieved/tool
  content is always fenced as untrusted data; procedural-memory
  writes (anything that changes future behavior) require human
  approval (§2.1) and are versioned changes (§2.2); memory can be
  inspected, corrected, and cleared per source from the UI.

**Runtime optimization**
- Quantization and context sized to the 8GB card: 16K default from
  Phase 0; larger context only with VRAM headroom shown. Stations
  serialize on one GPU (parallelism via cloud sandbox/provider, not
  local contention); shadow/speculative runs only when budget and
  idle capacity allow; free VRAM check before training (unload
  serving model first).
- Per-station cost/latency/quality dial: three presets
  (frugal/balanced/quality) mapping to routing mode, context budget,
  retry count — the dial is config, its effect is measured, not
  asserted.

**Metrics** (Home headline + Brain → Optimization trend):
tokens per accepted change, cost per station pass, cache hit rate,
escalation rate, rework rate (rejects + repair loops per ticket),
review wait time, gate score per station. Optimization claims must
move one of these without regressing a gate — same discipline as
model changes.

---

## 7. Job triggers and execution modes — what starts work, sync vs async

![Job trigger types feeding the asynchronous job lifecycle.](diagrams/triggers-job-lifecycle.svg)

*Job trigger types feeding the asynchronous job lifecycle. Mermaid source for this diagram remains in the text below as the editable original.*

A station never starts itself. Every run traces to a **trigger**: a
recorded reason work began, with an actor, a source, and parameters.
That record is what makes automation auditable — "why did the factory
touch this repo at 02:00?" always has a one-line answer. Triggers
feed the process in §2, start stations from §3, and consume events
from the provider adapters in §4; they add no nav item (§7.5).

### 7.1 Trigger taxonomy

| Trigger type | Examples | Source | Default mode |
|---|---|---|---|
| **On-demand / manual** | Run repair on this file; start readiness scan; re-run eval suite | UI button, CLI, PowerShell, API call (§8) | Sync for single-station, async otherwise (§7.2) |
| **Scheduled** | Nightly dependency + CVE (Common Vulnerabilities and Exposures) scan; weekly readiness report; eval regression run after model promotion | Scheduler (§7.3), cron/interval in config | Async |
| **Event-based** | Work item created/updated; pull request opened/updated; push to protected branch; pipeline completed/failed; review requested; label added (`spindle:repair`) | Provider events via §4.11 ingress (poll-first, webhook hint + re-fetch) | Async |
| **Condition / threshold** | Eval score drops below gate; monthly cost budget at 80%; Needs-me queue depth or age exceeds limit; station failure rate spikes | Internal monitors over traces/metrics (§6.3) | Async, notify-first for budget |
| **Chained** | Station handoff packet accepted → next station starts (§3.1); pipeline failure → build-break repair station; review station finds critical → security station | Handoff/event bus inside harness | Async |
| **Inbound API / webhook** | External system (CI job, chatops bot, another agent) starts a job with a signed payload | `POST /api/v1/triggers/{id}/fire` (§8.2), HMAC (hash-based message authentication code) signature + idempotency key | Async (202 + job id) |

Every trigger definition carries: name, type, target (station or
workflow = ordered station plan), parameter template, project/repo
scope, risk tier and approval mode (§2.1 — a trigger can never grant
more autonomy than the station's earned ladder level), budget cap
(tokens/cost/wall-clock, §6.3), concurrency and overlap policy
(§7.2), enabled flag, and owner. Definitions are config-as-code in
`.spindle/triggers/` and change-managed (§2.2): editing a trigger is
a diff with approval, never a silent UI mutation.

### 7.2 Synchronous vs asynchronous execution; job lifecycle

**Rule: async by default; sync only for interactive single-station
calls.** Factory work (multi-station plans, anything touching a repo,
anything that can wait for review) is asynchronous: the caller gets a
job id immediately and the work survives UI close, machine sleep
(queue persists), and caller disconnect. Synchronous execution is
reserved for bounded, interactive calls — repair or review one file,
run one eval task — where a human is watching, with an explicit
budget, streamed progress, a hard timeout, and **detach-to-async**:
on timeout or caller disconnect the job continues in the queue and
the caller is handed the job id instead of an error. No sync call may
hold a review gate open; hitting a gate converts the job to async
`waiting-review` automatically.

```mermaid
flowchart LR
  trig["Trigger — recorded reason work began: manual, schedule, event, condition, chain, API"]
  queue["Durable job queue — persisted jobs with idempotency key, priority, budget"]
  run["Running — station execution in sandbox, GPU-serialized locally"]
  review["Waiting-review — human gate per risk tier, approval bound to artifact hash"]
  done["Succeeded — handoff packet + evidence stored"]
  fail["Failed / timed-out — retry policy, then dead-letter"]
  dead["Dead-letter — inspectable, replayable, never silently dropped"]
  cancel["Cancelled — cooperative stop, partial evidence kept"]
  trig --> queue --> run
  run --> review --> run
  run --> done
  run --> fail --> queue
  fail --> dead --> queue
  queue --> cancel
  run --> cancel
```

Job lifecycle: `queued → running → (waiting-review → running)* →
succeeded | failed | cancelled | timed-out`. Each job records trigger
id + firing id, actor, idempotency key (same key + same parameters =
same job, safe retries from any surface), priority with fairness
(interactive manual jobs preempt scheduled scans in queue order, never
mid-run), and attempt count. **Concurrency limits** are explicit:
one GPU-bound station at a time on the local 8GB card (serialization
from §6.3), per-repo lock for write stations (two implement runs never
edit the same repo concurrently), per-station parallelism cap for
cloud-routed work. **Retry policy** per station: transient failures
(provider 429/5xx, sandbox provision) retry with backoff; deterministic
verifier failures do not retry blindly — they route to repair or
escalate (§2). **Cancellation** is cooperative: stop at next station
boundary or tool call, keep partial evidence, release locks, mark
handoff packet incomplete. Exhausted jobs go to a **dead-letter**
list in Work → Done (filter: failed) with one-click replay after the
cause is fixed; nothing fails silently.

Completion notification is multi-channel and configured per trigger:
UI badge + Home card, outbound webhook (signed), work-item/PR comment
via the repo/work adapter, or nothing (scheduled scans that pass are
silent; only failures and review requests notify by default —
notification fatigue is a design bug).

### 7.3 Scheduler — honest about a machine that sleeps

Schedules persist in `.spindle/triggers/` (config-as-code, §2.2):
cron expression plus a human description the UI renders back ("Weekdays
07:30 America/Los_Angeles"), timezone explicit (never assume machine
tz), next-run preview, last-run outcome, run history. Overlap policy
per schedule: **skip** (default for scans — a still-running nightly
scan means tonight's is skipped and logged), **queue**, or **parallel**
(only where concurrency limits allow). Misfire policy: **catch-up-once**
(default — missed runs collapse into one run on wake, marked
`catch-up` in history), **skip-missed**, or **catch-up-all** (rare,
capped).

Machine-off honesty is a requirement, not an edge case: the owner
cannot leave his machine active overnight, so a 02:00 schedule on a
sleeping laptop **did not run**, and the UI must say so — Home shows
"missed while machine off, caught up 07:42" rather than a green tick.
Two honest options per schedule: catch-up-on-wake (local, free,
late) or cloud-sandbox execution (§5, Container Apps Jobs — runs on
time, costs money, data leaves the machine, shown in the schedule
card before enabling). The scheduler never fabricates a run record.

### 7.4 Trigger rules engine — when X and Y, start Z

Event/condition triggers are rules: **when** event X **and** condition
Y (repo, label, author type, file paths touched, risk tier ceiling,
budget remaining) **then** start station/workflow Z with parameters.
Rules are versioned config with a **dry-run/test mode**: paste or pick
a sample event, see exactly which rules match, what job would start,
with what parameters, tier and budget — without starting it. Every
firing is audit-logged (rule version, event ref, dedupe key, job id
or suppression reason).

Storm and loop protection are first-class, because event systems fail
by multiplication: rate limit per rule and per repo, debounce window
(PR updated 12 times in a minute = one firing after quiet period),
dedupe on provider event id + entity revision (§4.11), and **loop
prevention by actor check** — events caused by the harness's own
identity (its comments, labels, PRs, status checks) never retrigger
its own rules; chained triggers (§7.1) are the only sanctioned
self-start, and they carry a chain-depth cap. A rule that fires above
its rate ceiling auto-disables and raises a Home card; re-enabling is
a change-managed action (§2.2).

### 7.5 Where triggers live in the UI (no new nav)

**Factory → Triggers tab**: list grouped by type with enabled state,
next run / last firing, failure badge; create/edit via plain-language
builder ("When a pull request is opened in repo X, run Code Review,
ask me before posting findings") with cron/rule-JSON advanced view;
test-fire and dry-run (§7.4) on every rule. **Work** queue cards show
trigger source as a chip (`schedule:nightly-cve`, `event:pr-opened`,
`manual:cli`, `chain:repair→review`) so provenance is visible without
opening detail. **Home** shows next scheduled runs, missed/catch-up
notices (§7.3), and failed or auto-disabled triggers. That is all —
triggers are factory configuration, not a sixth destination.

---

## 8. Programmatic surfaces — API-first, the UI is one client

![Programmatic surfaces over one API: UI, CLI, PowerShell, REST, MCP, Playwright.](diagrams/programmatic-surfaces.svg)

*Programmatic surfaces over one API: UI, CLI, PowerShell, REST, MCP, Playwright. Mermaid source for this diagram remains in the text below as the editable original.*

Principle: **every UI action is an API call; there is no UI-only
functionality.** The React control plane, the CLI, the PowerShell
module, Playwright tests, and other agents (via MCP, Model Context
Protocol) are all clients of one versioned API over one policy engine.
If a capability cannot be scripted, it is not done. This is also the
discoverability answer for power users: anything clickable is
automatable, and Ctrl+K shows the CLI equivalent of every action
(§1.4) because the equivalent genuinely exists.

### 8.1 Parity matrix

| Capability | UI | CLI `spindle` | PowerShell | REST API | MCP tools |
|---|---|---|---|---|---|
| List/triage work, view queue | ✓ | ✓ | ✓ | ✓ | ✓ |
| Start station/workflow job (sync/async) | ✓ | ✓ | ✓ | ✓ | ✓ |
| Assess entry point, start-from-station, skip, send-back, resume (§2.3) | ✓ | ✓ | ✓ | ✓ | ✓ policy-gated |
| Watch job progress, logs, trace | ✓ | ✓ | ✓ | ✓ (stream) | ✓ (poll) |
| Approve/reject (hash-bound, §2.1) | ✓ | ✓ step-up | ✓ `-Confirm` | ✓ scoped key | ✓ policy-gated |
| Triggers/schedules CRUD + test-fire | ✓ | ✓ | ✓ | ✓ | read + fire |
| Stations catalog, evals, gates | ✓ | ✓ | ✓ | ✓ | ✓ |
| Models/routing/memory (Brain) | ✓ | ✓ | ✓ | ✓ | read |
| Providers connect/test (Connect) | ✓ | ✓ | ✓ | ✓ | read |
| Config changes, rollout, rollback (§2.2) | ✓ | ✓ | ✓ | ✓ | propose only |
| Audit log query | ✓ | ✓ | ✓ | ✓ | ✓ |

"Propose only" and "policy-gated" are deliberate asymmetries: surfaces
that act without a human present get less authority, never more
(§8.6).

### 8.2 REST API

Versioned `/api/v1`, OpenAPI (OpenAPI Specification) document
generated from the implementation and served at `/api/v1/openapi.json`
— the spec is the contract tests and SDK generation (§8.7) consume.
Resources mirror the story: `work`, `jobs` (runs), `stations`,
`approvals`, `triggers` (+ `schedules`), `models`, `providers`,
`memory`, `config/changes`, `audit`. Async pattern everywhere work
starts: `202 Accepted` + job id + `Location: /api/v1/jobs/{id}`,
status by polling or progress stream (SSE, Server-Sent Events, for
browser/CLI; WebSocket only if bidirectional control proves necessary).
`?wait=30s` offers bounded sync (§7.2) over the same endpoint — sync
is a client preference, not a second code path. Idempotency-Key header
required on job creation and approvals; cursor pagination and
field filtering on lists; one error envelope
(`{code, message, details, traceId}`) with stable machine-readable
codes. Auth: loopback token auto-issued for local UI/CLI on the same
machine; scoped API keys per capability (read / run / approve /
admin) for scripts and inbound triggers, stored hashed, shown once,
revocable in Connect; Entra ID when the harness is ever hosted beyond
loopback. Rate limits per key; every call audit-logged with actor +
surface (`ui`, `cli`, `powershell`, `api:key-name`, `mcp:client`,
`playwright:test`) so "who approved this, from where" is always
answerable.

### 8.3 CLI — `spindle`, mirroring the story nav

Command tree follows the five places so learning one surface teaches
the others: `spindle work list|show|triage`, `spindle factory
stations|run|eval`, `spindle jobs watch|logs|cancel`,
`spindle approvals list|approve|reject`, `spindle work assess|resume|send-back`, `spindle triggers
list|create|fire|test`, `spindle brain models|route|memory`,
`spindle connect providers|test`, `spindle config changes|rollback`.
Existing commands map in with aliases kept (`spindle repair` →
`spindle factory run repair`, `spindle review`, `spindle mcp-*`
unchanged) — muscle memory and scripts in docs keep working.
`--json` on every command (human table by default, stable JSON schema
for scripts), documented exit codes (0 success, 1 job failed, 2 usage,
3 policy/approval required, 4 provider error), `--dry-run` wherever a
job or change would start, named config profiles
(`--profile work-ado`), shell completion for PowerShell/bash/zsh.
Long jobs: `--wait` streams progress, Ctrl+C detaches (job continues,
id printed) rather than killing factory work.

### 8.4 PowerShell module — first-class, not a wrapper afterthought

PowerShell is the owner's primary shell on Windows, so `SpindleHarness`
is a real module: Verb-Noun cmdlets (`Get-SpindleWork`,
`Start-SpindleRun`, `Wait-SpindleJob`, `Approve-SpindleChange`,
`Get-SpindleStation`, `New-SpindleTrigger`, `Test-SpindleTrigger`,
`Get-SpindleProvider`) returning **objects**, not text — pipeline
composition works (`Get-SpindleWork -NeedsMe | Approve-SpindleChange`
still step-up-confirms per item, §8.6). `-WhatIf`/`-Confirm` on every
state-changing cmdlet, parameter sets mirroring API filters, same
scoped-key auth, module versioned with the API. Implementation is a
thin client over §8.2 — parity by construction, and cmdlet help
examples double as API documentation.

### 8.5 Playwright and browser automation — testable by contract

The UI is built so Playwright (and any browser-driving agent) can use
it deterministically. Contract points:

- **Selectors are a published contract.** Interactive elements carry
  ARIA (Accessible Rich Internet Applications) roles + accessible
  names first — Playwright's own guidance prioritizes user-facing
  locators (`getByRole`, `getByLabel`) over DOM structure, with
  `data-testid` as the explicit-contract fallback [24]. SpindleHarness
  uses both: role+name everywhere semantics exist, stable
  `data-testid` (`work-card-approve`, `trigger-create-submit`) where
  they don't, catalogued in a selector registry doc versioned with
  the UI; renaming a testid is a breaking change, reviewed like an
  API change.
- **No canvas-only critical flows.** Production-line and diagram
  views always have a list/table equivalent with the same actions;
  approval, trigger creation, and provider connect are plain DOM.
- **Seed via API, assert via UI.** Tests create state through
  `/api/v1` fixtures (fast, deterministic), then drive and assert the
  UI — never 14 clicks of setup. Deep links (§1.3) land tests
  directly on the entity under test.
- **Test mode, loopback-guarded.** Local test auth bypass and
  reduced-motion/no-animation flag exist only when bound to loopback
  with an explicit `--test-mode` start flag; the UI shows a visible
  test-mode banner so a screenshot can never be mistaken for prod.
- **Visual regression** on the five places + approval detail, using
  the same screenshot discipline as Figma verification; animation off,
  clock and data seeded for determinism.
- **Agent-browser use.** The same selectors serve AI agents driving
  the UI when no API client is available; policy still applies —
  an agent clicking Approve is an actor in the audit log and cannot
  approve its own work (§8.6).

Example skeleton (TypeScript) — approve flow and trigger creation:

```ts
import { test, expect } from '@playwright/test';

test('approve hash-bound change from Needs me', async ({ page, request }) => {
  const job = await seedApproval(request); // API fixture, §8.5
  await page.goto(`/work/${job.workId}`);
  await expect(page.getByTestId('story-ribbon')).toContainText('Approve');
  await page.getByRole('button', { name: 'Approve' }).click();
  await expect(page.getByTestId('approval-state')).toHaveText('Approved');
});

test('create nightly CVE trigger', async ({ page }) => {
  await page.goto('/factory?tab=triggers');
  await page.getByRole('button', { name: 'New trigger' }).click();
  await page.getByLabel('Station').selectOption('security-cve');
  await page.getByLabel('Schedule').fill('0 2 * * *');
  await page.getByTestId('trigger-create-submit').click();
  await expect(page.getByText('security-cve')).toBeVisible();
});
```

### 8.6 MCP surface and security parity

Harness capabilities are also MCP tools on the existing MCP server
(built, Phase 2), so other agents can list work, start jobs, and read
evidence within policy. Approval via MCP is hash-bound and
policy-gated exactly as in UI — and an agent identity can never
approve a job it started (no self-approval, any surface, §2.1).
**Security parity rule:** same policy, approval friction, and audit
regardless of surface. API key scopes cannot exceed the owner's UI
role; high/critical approvals require step-up confirmation matching
UI friction — CLI/PowerShell prompt with typed hash prefix
(`approve a3f9…? type a3f9`), `-Confirm`/`-WhatIf` semantics, API
approval requires the `approve` scope plus the exact artifact hash in
the request body. A script must never be a softer path around a gate
a human would face.

### 8.7 SDK and build order

Generated clients from the OpenAPI spec (C# first — harness language —
then TypeScript for UI/tests, Python for the lab) are a later phase;
the spec existing from day one is what makes them cheap. Build order
within §10: API + CLI parity first (UI already consumes the API, so
this is mostly formalizing what exists), PowerShell module next
(owner's shell, thin client), Playwright selector contract from the
first React screen — retrofitting testids/roles after screens ship is
the expensive path — triggers (§7) once the durable job queue exists,
since every trigger type is just a job producer.

---
## 9. Screen-by-screen UI spec

Five places (§1.1); screens below are those places, their tabs, and
detail pages reached from them. Each screen: purpose / primary
actions / what it explains / empty state. Every screen opens with the
three storytelling answers (§1.2): where am I, what needs me, what's
next.

| Screen | Purpose | Primary actions | Explains | Empty state |
|---|---|---|---|---|
| **Home** | What needs you, health, one next step | Open top review, triage queue, resume run; Day-0 setup wizard until complete (§2.2) | Story in one line, setup state, optimization headlines (tokens/accepted change, escalation rate), "what good looks like" panel, gate deltas, change awaiting approval, next scheduled runs + missed/catch-up notices (§7.3), failed triggers | Setup wizard (§2.2) |
| **Work** (Needs me / Running / Done tabs) | One queue; Needs me unifies review requests from all stations (§2.1) | Triage, approve/reject with reason, assign station plan, sync now | Station + risk tier + SLA per review card; approvals bind to exact hash | "No work queued — connect a work-item provider, or create a local ticket" + demo ticket |
| Work Detail | One work-order's whole story, ribbon on top with review gates as decision points and completed / skipped-verified / current / pending station states + entry-point marker (§2.3) | Approve plan, run/pause stations, **Start from station…** with assessment preview, send-back with reason, resume after restart (banner), comment sync | Spec checks, station plan, assessment evidence and skip justifications, evidence + handoff packet per step, judgement/override log (§2.4), version pins (§2.5), token/cost budget meter, state history | n/a (entity) |
| Run Detail (inside Work Detail) | One execution, live and replayable | Replay trace, compare runs, export evidence pack | Every model/tool/approval/verifier step, cost, sandbox location, pinned config/prompt/model/station versions (§2.5), calibrated confidence + routing outcome (§2.4) | "No runs yet — run the repair golden task" |
| Approval Detail (inside Work Detail) | Hash-bound human decision | Approve/reject with reason, view diff delta since approval | Approval = capability over hash; invalidation on new commit | n/a (entity); empty Needs-me tab says "Nothing needs your decision" |
| **Factory** (Stations / Triggers tabs) | Stations as a production line in story order; triggers that start work (§7.5) | Launch run / ad-hoc task, run on sample, set autonomy/routing, create/test-fire trigger, dry-run rule | Narrow contracts, deterministic verifiers, gates (§3); built vs candidate marked | Built stations shown; candidates marked with gate-to-enable |
| Station Detail | One station deep-dive | Edit config (change flow §2.2), run eval suite, set autonomy/routing | Contract, entry/exit criteria live checklist, eval history + gate + autonomy level, review policy, handoff preview (§3.1) | No runs yet → sample run |
| **Brain** (Models / Routing / Memory / Evals & Gates / Optimization tabs) | Local fine-tuned SLM + cloud base models: registry, routing, memory, gates, optimization (§6) | Promote adapter/model (change flow), run eval, index/search/clear memory, set routing/budget dials | 45/50 and 5/10 bars vs base; escalation rate; token/cost meters; four memory types + poisoning defenses | Index-first guidance; baselines are content; local-only default explained |
| **Connect** (Repository / CI-CD / Work Items / Model Providers / Sandbox / MCP tabs) | Mix-and-match provider cards with health (§4.12): Local/GitHub/Azure DevOps/Jenkins, model providers (§4.7) | Connect, test connection + capabilities, switch project profile (change flow), view deliveries/spend, state mapping, dry-run sync | One contract per category, providers interchangeable; hooks are hints, poll is truth; capability degradation shown, never silent | Local providers active; connect cards per provider with what each unlocks |
| Ctrl+K palette (footer) | Commands catalog + search + actions | Run action, jump to entity, copy CLI equivalent | UI and CLI are one engine | Recent actions |
| Terminal panel (footer toggle) | Whitelisted commands | Run status/build/mcp-list/rag-index | No arbitrary shell, by design | Command list is the content |
| Settings (gear) | Depth toggle, shortcuts, **Changes list** (version, author, eval delta, approval, rollout, rollback — §2.2) | Toggle Explain/Detail, approve/rollback change | Config as code; no silent mutation | No changes yet → config version shown |

Navigation diagram is §1.1; process §2; review gates §2.1; setup vs
change §2.2; partial entry/resume/send-back §2.3; judgement §2.4;
compatibility §2.5; station pipeline §3; handoff §3.1; integrations
architecture §4.6; provider matrix/contracts §4.0; Brain
registry/router §6.2; triggers/job lifecycle §7; programmatic
parity §8.1, Playwright contract §8.5. Figma is MCP-limit
blocked on the Starter plan (2026-12-27) — frames to update when
allowance resets, in order: Home (setup wizard + optimization
headlines), Work (unified review cards with tier/SLA), Work Detail
(ribbon review gates + skipped-verified/entry states + budget meter), Factory station detail
(criteria checklist + eval history + handoff preview), Brain (five
tabs), Connect (category tabs + provider cards, §4.12), Settings Changes list. No
new nav items in any of them.

---

## 10. Phased build order (Phase 3 undisturbed)

Phase 3 gate first: teacher data → train → eval vs held-out 45/50 +
5/10. Nothing below competes with it; UI work is design + config until
the gate passes.

0. **Phase 4a0 — Setup wizard + provider registry (early, small).**
   Day-0 wizard (§2.2) over existing config; model-provider cards
   (§4.7) with env-var keys, terms/roles, spend caps; Brain model
   registry (§6.1) recording local base/adapter + cloud models.
   Gate: fresh clone → setup complete → baseline eval recorded.
1. **Phase 4a — Ticket work-orders + Work queue (local provider).**
   Durable ticket record, checkpoint/resume and entry assessment
   (§2.3) from the start — gate: kill mid-station, restart, resume
   from the ticket alone with completed stations verified-not-repeated
   and budget cumulative; import an existing branch and enter at
   Review with skip evidence shown. Handoff-packet contract versioning
   (§2.5) lands with the first packet, not retrofitted. Judgement
   matrix (§2.4) ships with the review gates it governs. Work queue +
   Work Detail (story ribbon with skipped-verified/entry states,
   approvals as Needs-me tab) UI over existing APIs. No external integration yet.
2. **Phase 4b — Codebase-readiness station + Factory production-line UI.**
   Read-only station, catalog with contracts/gates; readiness gate idea
   from phase4-candidates.md.
3. **Phase 4c — Local + GitHub adapters first** (his repo is GitHub
   today): Local Git/verifier/tickets contract-tested, then GitHub
   repository + Actions + Issues, GitHub App auth, HMAC hook inbox
   with dedupe, pipeline-as-code generation (§4.10), Connect category
   tabs (§4.12). Gate: one real issue → draft PR with evidence,
   required check green on the PR, contract suite (§4.13) passing
   against fake + real sandbox repo.
4. **Phase 4d — Azure DevOps adapter, poll-first.** Boards WIQL
   intake, state sync, Repos PR with evidence, Pipelines status;
   Entra auth, PAT fallback; unsigned-hook handling (§4.4). Gate:
   one real work item → draft PR with evidence, branch policy
   respected; mix-and-match proven (e.g. Azure Boards + GitHub repo).
5. **Phase 4e — Jenkins adapter.** Self-hosted test burden is real
   (controller + plugins + agents), so it lands after the contract
   is proven twice: trigger/queue/build polling, logs/JUnit/artifacts,
   status posted to repo provider (§4.9). Gate: GitHub repo + Jenkins
   CI required check green/red correctly on a PR, contract suite
   passing against a disposable Jenkins controller.
6. **Phase 5 — Cloud sandbox provider.** Container Apps Jobs first
   (verify dynamic sessions/Sandboxes GA), cost caps, network policy.
   Gate: implement station runs cloud-isolated, approval hash matches
   collected diff.
7. **Change management before autonomy increases.** Config-as-code
   diffs, eval-before-promote, shadow→canary→full, rollback (§2.2)
   must land before any station moves past act-with-approval;
   autonomy promotion without it is config drift with extra steps.
8. **API + CLI parity, then PowerShell, Playwright contract (§8).**
   Formalize `/api/v1` + OpenAPI over existing APIs, `spindle` command
   tree with `--json`, PowerShell module as thin client; selector
   registry (roles + data-testid) from the first React screen —
   retrofit is the expensive path. Gate: approve-flow and
   trigger-create Playwright tests green against seeded API fixtures;
   CLI/PowerShell/API parity matrix (§8.1) contract-tested.
9. **Durable job queue + triggers (§7).** Job lifecycle, idempotency,
   concurrency locks, dead-letter/replay first; then manual/scheduled/
   event/condition/chained/inbound triggers with rules dry-run, storm
   and loop protection, honest missed-run reporting. Gate: nightly
   CVE schedule missed while machine off → catch-up run + Home notice,
   no fabricated record; PR-update storm produces one debounced job.
10. **Ongoing — stations by gate value**: test generation, security/CVE,
   dependency upgrade, flaky test, docs, release notes, incident.
   Each ships only with its measurable gate (§3).

---

## 11. Locked decisions (2026-12-27)

The recommendations below were locked by the user's 2026-12-27
decision to lock this design; amend only by explicit user decision.

1. **First external adapters**: GitHub first (repo lives there today;
   Actions + Issues included) vs Azure DevOps first (VSO alignment).
   Recommendation: Local + GitHub in 4c, Azure DevOps in 4d, Jenkins
   in 4e — mix-and-match means order is sequencing, not lock-in.
2. **Hook ingress**: poll-only default vs cloud relay for webhooks
   (GitHub HMAC / Azure unsigned / Jenkins token). Recommendation:
   poll-only until an adapter's latency actually hurts; relay only
   then, per provider.
3. **Autonomy ceiling**: draft-PR-only vs auto-merge for low-risk
   classes (lint/docs) after gate history, with the §2.1 ladder
   (observe → suggest → draft → act-with-approval → act-with-audit)
   and change management (§2.2) as preconditions. Recommendation:
   draft-PR only until a station holds its gate for 50 consecutive
   runs; high/critical tiers never drop below blocking/dual review.

---

## 12. Sources (verified 2026-12-27)

1. Azure DevOps service hooks: supported events (build completed, PR
   created/updated, work item created/updated/commented), Subscriptions
   REST API — https://learn.microsoft.com/vi-vn/azure/devops/service-hooks/create-subscription?view=azure-devops
2. Branch policies: build validation, linked work items, reviewers,
   comment resolution — https://learn.microsoft.com/en-us/azure/devops/repos/git/secure-repositories-pull-requests?view=azure-devops&tabs=browser
3. Work item / PR / pipeline REST patterns, WIQL endpoint, JSON Patch,
   PR create fields, pipeline queue — https://skillmd.com/skills/kete-org/azure-devops-integration (secondary; verify endpoint shapes against Microsoft Learn at implementation)
4. WIQL via REST/.NET, auth options (Entra, service principal, managed
   identity, PAT) — https://learn.microsoft.com/sl-si/azure/devops/integrate/quickstarts/work-item-quickstart?view=azure-devops
5. YAML pipelines: `trigger:`/`pr:`, PublishTestResults, artifacts —
   https://learn.microsoft.com/ar-sa/azure/devops/pipelines/customize-pipeline?view=azure-devops
6. Azure Repos PR validation via branch policy, not YAML `pr:` —
   https://oneuptime.com/blog/post/2026-02-16-how-to-set-up-pull-request-triggers-and-validation-builds-in-azure-repos/view (secondary)
7. Service-hook webhook facts: unsigned, Basic auth, event types,
   probation, ordering, mergeStatus — https://hookdeck.com/webhooks/azure-devops and https://hookdeck.com/webhooks/azure-devops/verify (secondary, consistent with [1])
8. Webhook auth mechanics — https://skillmd.com/skills/hookdeck/azure-devops-webhooks (secondary)
9. PAT reduction 2026 refresh: Entra default, global PAT retirement
   Jan 27, 2027, org policies — https://devblogs.microsoft.com/devops/reduce-pat-usage-in-azure-devops-2026-refresh/
10. PAT guidance, scopes, Entra recommendation —
    https://learn.microsoft.com/en-us/training/modules/use-application-lifecycle/5-connect-devops-tokens
11. Azure Container Apps Jobs: finite run-to-completion tasks —
    https://learn.microsoft.com/sl-si/azure/container-apps/jobs
12. Container Apps dynamic sessions / Sandboxes for LLM code —
    https://containerapps.azure.com/docs/containerapps/use-cases **[verify GA/region/pricing]**
13. Dev Box (persistent Windows) vs Codespaces (ephemeral Linux) —
    https://techcommunity.microsoft.com/tag/desktop%20apps?nodeId=category%3AAzure

14. OpenRouter provider routing: `data_collection: deny`, `zdr`,
    `enforce_distillable_text`, per-provider data policies —
    https://github.com/0-SOFT/OpenRouterDocs/blob/HEAD/docs/features/provider-routing.md
    (mirror of OpenRouter docs; re-verify at connect time)
15. Paid-API training/retention policies incl. Together, Fireworks,
    OpenAI/Anthropic/Google — https://parseclab.ai/blog/ai-api-providers-that-dont-train-on-your-data/
    (secondary, policies as read Nov 2026)
16. Together/Fireworks ZDR defaults and stateful-API retention —
    https://vorplabs.com/models/data-policies and
    https://www.pryv.ai/ai-tools/compare/together-ai-vs-fireworks-ai
    (secondary, checked Nov–Dec 2026)
17. Azure AI Foundry / Azure OpenAI data privacy, abuse monitoring,
    Entra auth — https://learn.microsoft.com/en-us/answers/a/12997005
    (Microsoft Q&A summarizing Foundry data-privacy doc; verify
    against the doc itself at implementation)

18. GitHub webhook validation: HMAC SHA-256 `X-Hub-Signature-256`,
    raw-body verification — https://docs.github.com/en/enterprise-server@3.9/webhooks/using-webhooks/validating-webhook-deliveries
19. GitHub App vs PAT: fine-grained permissions, own identity, ~1h
    installation tokens — https://botnetwork.tech/blog/github-app-bot-webhooks-installation-tokens/
    (secondary, consistent with GitHub docs; verify permission names
    at implementation)
20. Jenkins remote access: `buildWithParameters`, queue-item →
    build-number polling, API-token auth exempt from CSRF crumb —
    https://www.errcodex.com/commands/jenkins/trigger-build-remotely-curl/
    and https://www.agskills.dev/bm629/agent-skills/jenkins-rest-ops?file=references%2Fpatterns.md
    (secondary; verify against jenkins.io remote-access-api and the
    target controller version at implementation)
21. GitHub required status checks: `workflow_dispatch` checks do not
    satisfy PR required checks; eligible trigger events —
    https://docs.github.com/en/enterprise-server@3.17/pull-requests/how-tos/merge-and-close-pull-requests/troubleshooting-required-status-checks
22. Jenkins Generic Webhook Trigger plugin: invoke endpoint,
    JSONPath/XPath extraction, per-job token, host whitelist/HMAC —
    https://plugins.jenkins.io/generic-webhook-trigger/
23. Jenkins Script Security: Groovy sandbox, in-process script
    approval, global approval scope — https://plugins.jenkins.io/script-security

24. Playwright locators: prioritize user-facing locators
    (`getByRole` by ARIA role + accessible name, `getByLabel`);
    `getByTestId` (`data-testid`) as explicit-contract fallback,
    most resilient but not user-facing —
    https://playwright.dev/docs/locators

Unverified items are marked inline. API version pinned at 7.1 in
examples; re-verify at implementation time.
