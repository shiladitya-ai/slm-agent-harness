# Phase 4 Candidates (noted 2026-12-27, after Phase 3 gate)

Source: Databricks software factory, QCon AI NY (InfoQ, Dec 23, 2026) — autonomy mandate, sandboxed limited-MCP agents, smart routing to cheaper models (~30% average saving, ~800-engineer A/B, no reported quality loss). Those three validate existing SpindleHarness bets (Policy + hash-bound Approval, workspace-jailed MCP, local/cloud router with SLM as cheap tier). Two gaps adopted as Phase 4 candidates:

## 1. Ticket work-orders (durable source of truth)
Today RunState/traces are evidence after the fact; there is no durable work-order a restarted session re-reads to recover intent. Candidate: a ticket/work-order record (goal, constraints, policy scope, acceptance checks, station plan, status) persisted before execution; stations claim/update it; a fresh session resumes from the ticket, not from chat context. Gate idea: kill a run mid-station, restart, station recovers exact next step from ticket alone.

## 2. Codebase-readiness station
Databricks names codebase readiness — lint, e2e tests, review evidence — not model quality as the bottleneck. Candidate: a read-only station that scores a repo's agent-readiness (build/test commands discoverable, lint/format configured, e2e coverage present, CODEOWNERS/review evidence, AGENTS.md present) and emits a severity-sorted gap list with fixes. Gate idea: readiness score predicts repair/review station success across seeded repos.

Sequence unchanged: Phase 3 gate first (teacher data -> train -> eval vs held-out 45/50 + 5/10). These are candidates, not commitments.
