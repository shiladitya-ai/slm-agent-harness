namespace SpindleHarness.Core;

/// One catalog entry per software-factory station (locked design §3/§3.1).
/// A station without a measurable gate cannot run autonomously.
public sealed record StationDefinition(
    string Id, string Name, string Group, string Purpose,
    string InputContract, string OutputContract, string DeterministicVerifier,
    string EntryCriteria, string ExitCriteria, string EvalSuite, string Gate,
    string Autonomy, string ReviewPolicy, string RoutingDefault,
    string Status, string? MeasuredScore);

public static class StationCatalog
{
    /// Process gates in the ticket plan that are not catalog stations.
    public static readonly string[] ProcessGates = ["verify", "approve", "ship", "learn"];

    public static readonly IReadOnlyList<StationDefinition> All =
    [
        new("triage","Triage","Intake","Classify, dedupe, route work",
            "Work item fields + repo context","{class,priority,duplicate_of,route,confidence}",
            "Schema; duplicate check vs open tickets","Work item exists with title/body",
            "Class+route assigned, duplicates linked","20-item golden set lab/phase4 (100-item set is the gate)",
            ">=90% agreement with human labels","Suggest","Reject/close human-filed items: human",
            "Local SLM; rule fallback labelled","Built (Phase 4g)",
            "Self-test + golden eval (gate on user machine)"),
        new("readiness","Codebase Readiness","Intake","Score repo agent-readiness, severity-sorted gaps",
            "Repo path (read-only)","{score,categories[],gaps[] severity-sorted with fixes}",
            "Deterministic probes: AGENTS.md, tests, CI, lint, evals, docs",
            "Path exists","Score + gaps with evidence; no writes to repo",
            "Synthetic bare/equipped repo fixtures + determinism",
            "Self-test green; score separates bare vs equipped fixtures",
            "Act-with-audit (read-only)","None (read-only)","None — deterministic, no model call",
            "Built (Phase 4b)","Self-test fixtures (gate on user machine)"),
        new("spec","Spec / ADR","Intake","Acceptance checks + architecture decision record",
            "Ticket + triage packet + readiness gaps","Spec markdown + ADR + {acceptance_checks[]} machine-readable",
            "Schema; sections/coverage/options/risks; invented paths labelled","Ticket triaged, readiness known",
            "Checks cover goal; risks named; plan approved at exact spec hash","15-item golden set lab/phase4 (structure/coverage/executable)",
            ">=80% checks executable; zero spec-less implementations","Draft",
            "Plan approval: human, hash-bound (never skipped non-trivial/high-risk)",
            "Local SLM draft; rule template fallback labelled","Built (Phase 4h)",
            "Self-test + golden eval (gate on user machine)"),
        new("implement","Implement","Build","Code from approved spec in an isolated sandbox",
            "Approved spec (hash verified) + acceptance checks + repo snapshot","Patch (diff) + {summary,files_touched,check evidence}",
            "Path jail + sandbox dotnet build/test; repair loop <=3","Approved spec hash, next=implement",
            "Build green in sandbox, diff in jailed scope, working tree untouched",
            "10-item golden set lab/phase4 (build-green first-pass vs after-repair)",
            "Checks pass; diff within declared scope",
            "Draft (draft-PR-only ceiling)","PR approval hash-bound: human",
            "Local SLM; no-model scaffold labelled, never completes","Built (Phase 4i)",
            "Self-test + golden eval (gate on user machine)"),
        new("build-break-repair","Build-Break Repair","Build","Fix compiler errors",
            "Broken file + compiler diagnostics","{\"root_cause\",\"patched_file_content\"} complete file",
            "dotnet build; identifier-preservation guard","Build fails with diagnostics",
            "Build green, identifiers preserved","50 held-out golden tasks",
            ">=45/50; string-interpolation >=3/5","Act-with-approval",
            "Auto in sandbox; PR gate downstream","Local SLM (spindle-slm-4b)",
            "Built","50/50 tuned (baseline 45/50); interpolation 5/5"),
        new("test-generation","Test Generation","Build","Tests from acceptance checks",
            "Implement patch + spec checks (Manual)","Test patch (scaffold + *Checks.cs) + check evidence",
            "Self-checks compile/run green in sandbox; mutation-sanity operator flip; tautology guard",
            "Implement Completed, patch hash verified in fresh sandbox",
            "Mapped checks Pass on green tests, negative/boundary per check, mutation named",
            "10-item golden set lab/phase4 (checks-pass first-pass vs after-repair)",
            "Kill >=70% seeded mutants (set after pilot)","Draft","PR gate: human",
            "Local SLM; station scaffold, no-model never completes","Built (Phase 4j)",
            "Self-test + golden eval (gate on user machine)"),
        new("dependency-upgrade","Dependency Upgrade","Build","Safe version bumps",
            "Package + target version","Patch + {changelog_risks[],breaking_changes[]}",
            "Build + full tests + CVE delta","Target version exists","Green build/tests, CVE delta known",
            "Upgrade history set",">=95% patch/minor green without human edit","Draft",
            "PR gate; major bumps human-plan first","Local","Candidate",null),
        new("lint-debt","Lint Debt","Build","Mechanical cleanup in bulk",
            "Lint report","Patch, formatting-only where claimed",
            "Linter clean + diff classifier proves no semantic change","Lint report exists",
            "Linter clean, zero semantic diff","Sampled audit set",
            "Zero semantic diffs in sampled audit","Act-with-audit (bulk auto-PR)",
            "Sampled human review","Deterministic fixers first, model last","Candidate",null),
        new("code-review","Code Review","Assurance","Find defects pre-merge",
            "Diff + surrounding context","{\"findings\":[{severity,category,title,evidence,fix,test}]}",
            "Schema; seeded-defect eval","Diff exists","Findings evidence-backed, schema-valid",
            "10 seeded-defect tasks",">=7/10 incl. >=1 concurrency","Suggest (advisory)",
            "Blocking only for security class by policy","Local SLM; cloud second opinion on security",
            "Built","9/10 tuned (baseline 5/10); concurrency 2/2"),
        new("security","Security / CVE","Assurance","Vulnerable dependency + secret findings",
            "Dependency graph + diff","Findings in review contract shape",
            "Scanner output is the verifier; secret scan deterministic","Diff/deps exist",
            "Zero known-critical; secrets none","Seeded vuln/secret set + injection eval",
            "Zero known-critical shipped; injection 2/2","Suggest",
            "Human before auto-fix PR merges; never skipped high/critical",
            "Local; cloud explains, never decides","Built (injection defense)","Injection 2/2 resisted"),
        new("flaky-test","Flaky Test","Assurance","Deflake CI",
            "Failing test + history","{root_cause,quarantine_or_fix,evidence}",
            "Re-run N times in sandbox; flake rate before/after","Flake history exists",
            "Root cause evidenced; rate measured","Flake history set",
            "Treated flake rate <1% over 50 runs","Suggest","Quarantine needs human yes",
            "Local","Candidate",null),
        new("docs","Docs","Ship","Keep docs true to code",
            "Code change + doc set","Doc patch",
            "Link check, snippet compile, stale-reference grep; retrieval grounding 10/10",
            "Code change merged/proposed","Zero broken links, stale mentions 0",
            "Link/stale-reference checks + retrieval eval","Zero broken links; retrieval top-5 10/10",
            "Draft","PR gate (low-risk class)","Local-first","Candidate (memory/RAG built)",
            "Retrieval 10/10 top-5"),
        new("release-notes","Release Notes","Ship","Notes from merged work",
            "Merged PRs + linked work items","Notes markdown grouped by type",
            "Every entry links a PR/work item; no orphan claims","Merged work exists",
            "100% entries traceable","Traceability check","100% entries traceable",
            "Draft","Human publish","Local draft, cloud polish optional","Candidate",null),
        new("incident-postmortem","Incident / Postmortem","Ship","Timeline + action items",
            "Pipeline runs, traces, alerts","Postmortem draft + {action_items[]}",
            "Timeline entries cite run/trace IDs","Incident data exists",
            "Actions filed as work items","Trace-citation check",
            "Action items filed within 1 day","Draft","Human owns final",
            "Cloud-first allowed (synthesis)","Candidate",null),
    ];

    public static StationDefinition? Find(string id) =>
        All.FirstOrDefault(s => s.Id == id);

    public static bool IsKnownPlanId(string id) =>
        Find(id) is not null || ProcessGates.Contains(id);

    /// Ticket plan validation: every plan id is a catalog station or process gate.
    public static List<string> ValidatePlan(IEnumerable<string> planIds) =>
        planIds.Where(id => !IsKnownPlanId(id))
               .Select(id => $"unknown station id in ticket plan: {id}").ToList();
}
