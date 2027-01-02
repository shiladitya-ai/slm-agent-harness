using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SpindleHarness.Core;

// Phase 4h — Spec / ADR station (catalog: acceptance checks + ADR).
// Model proposes, deterministic decides, human approves:
//   - the SLM drafts a spec schema-constrained (problem, goals/non-goals,
//     executable acceptance checks mapped to the ticket's checks, >=2 design
//     options with tradeoffs, chosen option + ADR rationale, risks,
//     rollout/rollback, blocking-only open questions, labelled assumptions);
//   - deterministic validation owns section presence, acceptance coverage,
//     options >= 2, risks present, and invented file paths (a path the
//     ticket/readiness never mentioned must be labelled an assumption);
//   - the draft lands at .spindle/specs/<ticket>-spec.md with a handoff
//     packet whose review gate is BLOCKING plan approval. The station
//     completes only when a human approves the exact spec hash
//     (--confirm <hash-prefix>, re-hashed from disk at approve time, so an
//     edited spec invalidates the approval). Send-back supersedes the
//     packet and returns the station to Pending.
// When the model is unavailable a rule-based template draft runs and is
// labelled fallback in evidence, never passed off as a model result.

public sealed class SpecCheck
{
    public string TicketCheckId { get; set; } = "";
    public string Check { get; set; } = "";
    public bool Executable { get; set; }
    public string Verification { get; set; } = "";
}

public sealed class SpecOption
{
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Tradeoffs { get; set; } = "";
}

public sealed class SpecRisk
{
    public string Risk { get; set; } = "";
    public string Mitigation { get; set; } = "";
}

public sealed class SpecDraft
{
    public string Problem { get; set; } = "";
    public List<string> Goals { get; set; } = new();
    public List<string> NonGoals { get; set; } = new();
    public List<SpecCheck> AcceptanceChecks { get; set; } = new();
    public List<SpecOption> Options { get; set; } = new();
    public string ChosenOption { get; set; } = "";
    public string DecisionRationale { get; set; } = "";
    public List<SpecRisk> Risks { get; set; } = new();
    public string Rollout { get; set; } = "";
    public string Rollback { get; set; } = "";
    public List<string> OpenQuestions { get; set; } = new();
    public List<string> Assumptions { get; set; } = new();
}

public sealed class SpecResult
{
    public string TicketId { get; set; } = "";
    public string Status { get; set; } = ""; // draft-awaiting-approval|approved|sent-back|already-approved
    public string SpecRef { get; set; } = "";
    public string SpecHash { get; set; } = "";
    public string ChosenOption { get; set; } = "";
    public int Options { get; set; }
    public int ChecksCovered { get; set; }
    public int ChecksTotal { get; set; }
    public double ExecutableRatio { get; set; }
    public List<string> OpenQuestions { get; set; } = new();
    public bool UsedFallback { get; set; }
    public string Model { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
    public List<string> ValidationErrors { get; set; } = new();
    public bool Applied { get; set; }
    public string? NextStation { get; set; }
    public string? HandoffPacketRef { get; set; }
    public string? Markdown { get; set; }
}

public static class SpecStation
{
    public static string SpecRefFor(string ticketId) =>
        $".spindle/specs/{ticketId}-spec.md";
    public static string PacketRefFor(string ticketId) =>
        $".spindle/handoffs/{ticketId}-spec.json";

    public static string HashOf(string content) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

    /// Canonical form for changed-files hashing: line endings are not
    /// content. Windows checkouts (CRLF raw-string fixtures), model JSON
    /// (LF or CRLF), and patch reconstruction (always LF + trailing
    /// newline) must hash identically, or test-generation refuses the
    /// exact implementation implement approved. BOM stripped; exactly
    /// one trailing newline for non-empty content.
    public static string NormalizeForHash(string content)
    {
        var text = content.TrimStart('\uFEFF')
            .Replace("\r\n", "\n").Replace("\r", "\n");
        return text.Length == 0 ? text : text.TrimEnd('\n') + "\n";
    }

    /// The one changed-files hash every station uses: sorted paths,
    /// forward slashes, canonical content. Implement writes it into the
    /// packet; test-generation recomputes it from the patch.
    public static string ChangedFilesHash(
        IReadOnlyDictionary<string, string> files) =>
        HashOf(string.Join("\n", files.Keys
            .Select(k => k.Replace('\\', '/'))
            .OrderBy(k => k, StringComparer.Ordinal)
            .Select(c => c + ":" + HashOf(NormalizeForHash(
                files.TryGetValue(c, out var v) ? v :
                files.First(kv => kv.Key.Replace('\\', '/') == c).Value)))));

    /// Pre-normalization packets hashed raw sandbox bytes. Accept a
    /// packet hash that matches only line-ending / trailing-newline
    /// variants of the same content, so existing tickets do not need a
    /// rerun; any real content difference still mismatches.
    public static bool ChangedFilesHashMatches(
        IReadOnlyDictionary<string, string> files, string packetHash,
        out bool legacyVariant)
    {
        legacyVariant = false;
        if (ChangedFilesHash(files) == packetHash) return true;
        var canonical = files.ToDictionary(kv => kv.Key,
            kv => NormalizeForHash(kv.Value));
        string RawHash(Func<string, string> variant) => HashOf(string.Join(
            "\n", canonical.Keys.OrderBy(k => k, StringComparer.Ordinal)
                .Select(c => c + ":" + HashOf(variant(canonical[c])))));
        foreach (var variant in new Func<string, string>[]
        {
            c => c.Replace("\n", "\r\n"),
            c => c.TrimEnd('\n'),
            c => c.TrimEnd('\n').Replace("\n", "\r\n"),
        })
        {
            if (RawHash(variant) == packetHash)
            {
                legacyVariant = true;
                return true;
            }
        }
        return false;
    }

    private static readonly Regex PathLike = new(
        @"(?<![\w.-])(?:[\w.-]+/)+[\w.-]+\.(?:cs|csproj|json|md|yml|yaml|py|ts|tsx|js|html)\b",
        RegexOptions.Compiled);

    /// Deterministic validation. Returns error list; empty = draft may be
    /// presented for plan approval. Coverage: every ticket acceptance check
    /// must be mapped by id or by substantive token overlap.
    public static List<string> Validate(SpecDraft draft, TicketWorkOrder ticket,
        string knownContext)
    {
        var errors = new List<string>();
        if (draft.Problem.Trim().Length < 20) errors.Add("problem section missing or too thin");
        if (draft.Goals.Count == 0) errors.Add("goals missing");
        if (draft.NonGoals.Count == 0) errors.Add("non-goals missing");
        if (draft.Options.Count < 2) errors.Add("design options < 2");
        if (draft.Options.Select(o => o.Name.Trim().ToLowerInvariant()).Distinct().Count()
                != draft.Options.Count)
            errors.Add("design options not distinct");
        if (draft.Options.Any(o => o.Summary.Trim().Length == 0 ||
                                   o.Tradeoffs.Trim().Length == 0))
            errors.Add("an option lacks summary or tradeoffs");
        if (!draft.Options.Any(o => string.Equals(o.Name.Trim(),
                draft.ChosenOption.Trim(), StringComparison.OrdinalIgnoreCase)))
            errors.Add("chosen option is not one of the options");
        if (draft.DecisionRationale.Trim().Length < 20)
            errors.Add("ADR decision rationale missing or too thin");
        if (draft.Risks.Count == 0 ||
            draft.Risks.Any(r => r.Risk.Trim().Length == 0 ||
                                 r.Mitigation.Trim().Length == 0))
            errors.Add("risks/mitigations missing");
        if (draft.Rollout.Trim().Length == 0) errors.Add("rollout missing");
        if (draft.Rollback.Trim().Length == 0) errors.Add("rollback missing");
        if (draft.AcceptanceChecks.Count == 0)
            errors.Add("acceptance checks missing");
        foreach (var check in ticket.AcceptanceChecks)
        {
            var covered = draft.AcceptanceChecks.Any(c =>
                string.Equals(c.TicketCheckId, check.Id,
                    StringComparison.OrdinalIgnoreCase) ||
                Overlap(c.Check + " " + c.Verification, check.Description) >= 0.5);
            if (!covered)
                errors.Add($"ticket acceptance check {check.Id} not covered: {check.Description}");
        }
        // Invented paths: a file path that appears nowhere in the ticket or
        // readiness context must be labelled an assumption, not stated as fact.
        var draftText = JsonSerializer.Serialize(draft);
        var assumptions = string.Join(" ", draft.Assumptions).ToLowerInvariant();
        foreach (Match m in PathLike.Matches(draftText))
        {
            var path = m.Value.ToLowerInvariant();
            if (!knownContext.ToLowerInvariant().Contains(path) &&
                !assumptions.Contains(path))
                errors.Add($"invented file path not labelled as assumption: {m.Value}");
        }
        return errors;
    }

    private static double Overlap(string a, string b)
    {
        var ta = TriageStation.Tokens(a); var tb = TriageStation.Tokens(b);
        if (tb.Count == 0) return 1;
        return (double)tb.Count(t => ta.Contains(t)) / tb.Count;
    }

    public static double ExecutableRatio(SpecDraft draft) =>
        draft.AcceptanceChecks.Count == 0 ? 0
        : (double)draft.AcceptanceChecks.Count(c => c.Executable)
          / draft.AcceptanceChecks.Count;

    /// Rule-based template draft. Labelled fallback: structure and coverage
    /// are guaranteed, design judgement is explicitly the human's to fill.
    public static SpecDraft TemplateDraft(TicketWorkOrder ticket,
        IReadOnlyList<string> readinessGaps)
    {
        var checks = ticket.AcceptanceChecks.Select(c => new SpecCheck
        {
            TicketCheckId = c.Id,
            Check = c.Description,
            Executable = IsExecutable(c.Description),
            Verification = IsExecutable(c.Description)
                ? "Automated test or deterministic verifier asserting: " + c.Description
                : "Manual verification (explicitly manual): " + c.Description,
        }).ToList();
        if (checks.Count == 0)
            checks.Add(new SpecCheck
            {
                TicketCheckId = "",
                Check = "Goal demonstrably met: " + ticket.Goal,
                Executable = false,
                Verification = "Manual verification (explicitly manual): no ticket checks to map",
            });
        return new SpecDraft
        {
            Problem = $"Work item requires: {ticket.Goal}. " +
                      (ticket.Constraints.Count > 0
                          ? "Constraints: " + string.Join("; ", ticket.Constraints) + "."
                          : "No constraints recorded on the ticket."),
            Goals = [ticket.Goal, "Every acceptance check verified before ship"],
            NonGoals = ["Scope beyond the ticket goal",
                        "Unrelated refactoring in the same change"],
            AcceptanceChecks = checks,
            Options =
            [
                new SpecOption
                {
                    Name = "Minimal contained change",
                    Summary = "Smallest change that satisfies the acceptance checks " +
                              "inside the existing structure.",
                    Tradeoffs = "Lowest blast radius and fastest to verify; may " +
                                "leave structural debt for a later ticket.",
                },
                new SpecOption
                {
                    Name = "Structural change",
                    Summary = "Reshape the surrounding design first, then implement " +
                              "the goal on the new structure.",
                    Tradeoffs = "Cleaner long-term shape; larger diff, more review " +
                                "surface, higher regression risk for this ticket.",
                },
            ],
            ChosenOption = "Minimal contained change",
            DecisionRationale = "Template fallback: contained change is the safe " +
                "default until a human or model draft argues otherwise with " +
                "evidence. Plan approval is the human decision point.",
            Risks =
            [
                new SpecRisk
                {
                    Risk = "Change breaks adjacent behaviour not covered by checks",
                    Mitigation = "Deterministic verifier + existing test suite " +
                                 "green before draft PR; review by risk tier",
                },
                .. readinessGaps.Take(2).Select(g => new SpecRisk
                {
                    Risk = "Readiness gap: " + g,
                    Mitigation = "Close or explicitly accept the gap at plan approval",
                }),
            ],
            Rollout = "Draft PR only; deterministic verification, then human " +
                      "approval bound to the exact diff hash before merge.",
            Rollback = "Revert the single PR; no data migration in scope unless " +
                       "the approved spec says otherwise.",
            OpenQuestions = [],
            Assumptions = ["Template fallback draft: design options are generic " +
                           "until replaced by a model or human draft"],
        };
    }

    /// A check is executable when an automated test/verifier can assert
    /// it; only explicitly manual/visual checks are labelled manual.
    private static bool IsExecutable(string text)
    {
        var t = text.ToLowerInvariant();
        return !new[] { "manual", "visually", "looks ", "eyeball",
                        "fresh clone", "end to end by hand" }
            .Any(k => t.Contains(k));
    }

    private static JsonElement Schema() => JsonDocument.Parse("""
        {"type":"object","properties":{
          "problem":{"type":"string"},
          "goals":{"type":"array","items":{"type":"string"}},
          "nonGoals":{"type":"array","items":{"type":"string"}},
          "acceptanceChecks":{"type":"array","items":{"type":"object","properties":{
            "ticketCheckId":{"type":"string"},"check":{"type":"string"},
            "executable":{"type":"boolean"},"verification":{"type":"string"}},
            "required":["ticketCheckId","check","executable","verification"]}},
          "options":{"type":"array","items":{"type":"object","properties":{
            "name":{"type":"string"},"summary":{"type":"string"},
            "tradeoffs":{"type":"string"}},
            "required":["name","summary","tradeoffs"]}},
          "chosenOption":{"type":"string"},
          "decisionRationale":{"type":"string"},
          "risks":{"type":"array","items":{"type":"object","properties":{
            "risk":{"type":"string"},"mitigation":{"type":"string"}},
            "required":["risk","mitigation"]}},
          "rollout":{"type":"string"},
          "rollback":{"type":"string"},
          "openQuestions":{"type":"array","items":{"type":"string"}},
          "assumptions":{"type":"array","items":{"type":"string"}}},
         "required":["problem","goals","nonGoals","acceptanceChecks","options",
                     "chosenOption","decisionRationale","risks","rollout",
                     "rollback","openQuestions","assumptions"]}
        """).RootElement.Clone();

    public static async Task<(SpecDraft Draft, bool UsedFallback, List<string> Evidence)>
        DraftAsync(TicketWorkOrder ticket, string triageContext,
            IReadOnlyList<string> readinessGaps, IModelGateway? gateway,
            string modelName, CancellationToken ct)
    {
        var evidence = new List<string>();
        if (gateway is null)
        {
            evidence.Add("draft: rule-based template fallback (labelled)");
            return (TemplateDraft(ticket, readinessGaps), true, evidence);
        }
        try
        {
            var system =
                "You are the spec/ADR station of a software factory. Draft a " +
                "spec for the ticket. Requirements: problem statement; goals " +
                "and non-goals; acceptanceChecks mapping EVERY ticket check " +
                "by its exact ticketCheckId, each executable=true with a " +
                "concrete automated verification where possible, else " +
                "executable=false and verification starting 'Manual'; at " +
                "least 2 distinct design options with honest tradeoffs; " +
                "chosenOption exactly one option name; decisionRationale " +
                "ADR-style (context, decision, consequences); risks with " +
                "mitigations; rollout and rollback; openQuestions BLOCKING " +
                "ONLY (empty array when the ticket is specified); " +
                "assumptions listing anything you inferred. Never invent " +
                "file paths, APIs, or existing code structure: if you must " +
                "mention a path not given in the ticket, list it in " +
                "assumptions as assumed. Answer only with the schema JSON.";
            var user =
                $"Goal: {ticket.Goal}\nRisk tier: {ticket.RiskTier}\n" +
                $"Constraints: {string.Join("; ", ticket.Constraints)}\n" +
                "Ticket acceptance checks:\n" +
                string.Join("\n", ticket.AcceptanceChecks.Select(
                    c => $"- {c.Id}: {c.Description}")) + "\n" +
                $"Triage: {triageContext}\n" +
                $"Readiness gaps: {(readinessGaps.Count == 0 ? "none" : string.Join("; ", readinessGaps))}";
            var raw = await gateway.CompleteStructuredAsync(
                system, user, Schema(), maxTokens: 2048, ct);
            var draft = JsonSerializer.Deserialize<SpecDraft>(raw,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("empty spec draft");
            var errors = Validate(draft, ticket,
                ticket.Goal + " " + string.Join(" ", ticket.Constraints) +
                " " + triageContext);
            if (errors.Count > 0)
                throw new InvalidDataException(
                    "model draft failed deterministic validation: " +
                    string.Join("; ", errors));
            evidence.Add($"draft: model {modelName}, schema-constrained, " +
                         "deterministic validation passed");
            evidence.Add($"model tokens ~{(system.Length + user.Length + raw.Length) / 4} " +
                         "(estimated; gateway returns text only)");
            return (draft, false, evidence);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            evidence.Add($"draft: rule-based template fallback (labelled); " +
                         $"model draft rejected/unavailable ({ex.GetType().Name}: " +
                         $"{ex.Message[..Math.Min(160, ex.Message.Length)]})");
            return (TemplateDraft(ticket, readinessGaps), true, evidence);
        }
    }

    public static string RenderMarkdown(TicketWorkOrder ticket, SpecDraft d,
        string model, bool usedFallback, string readinessLine)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Spec: {ticket.Goal}");
        sb.AppendLine();
        sb.AppendLine($"- Ticket: `{ticket.Id}`  Risk: {ticket.RiskTier}  " +
                      $"Source: {ticket.SourceId ?? "local"}");
        sb.AppendLine($"- Draft by: {(usedFallback ? "rule-based template fallback (labelled)" : model)}");
        sb.AppendLine($"- Readiness: {readinessLine}");
        sb.AppendLine("- Status: DRAFT awaiting plan approval (hash-bound; " +
                      "editing this file invalidates approval)");
        sb.AppendLine();
        sb.AppendLine("## Problem"); sb.AppendLine(d.Problem); sb.AppendLine();
        sb.AppendLine("## Goals");
        foreach (var g in d.Goals) sb.AppendLine($"- {g}");
        sb.AppendLine(); sb.AppendLine("## Non-goals");
        foreach (var g in d.NonGoals) sb.AppendLine($"- {g}");
        sb.AppendLine(); sb.AppendLine("## Acceptance checks");
        foreach (var c in d.AcceptanceChecks)
            sb.AppendLine($"- [{(c.Executable ? "executable" : "manual")}] " +
                          $"{(c.TicketCheckId.Length > 0 ? c.TicketCheckId + ": " : "")}" +
                          $"{c.Check} — verify: {c.Verification}");
        sb.AppendLine(); sb.AppendLine("## Design options");
        foreach (var o in d.Options)
        {
            sb.AppendLine($"### {o.Name}");
            sb.AppendLine(o.Summary);
            sb.AppendLine($"Tradeoffs: {o.Tradeoffs}");
            sb.AppendLine();
        }
        sb.AppendLine("## ADR — Decision");
        sb.AppendLine($"Chosen: **{d.ChosenOption}**");
        sb.AppendLine();
        sb.AppendLine(d.DecisionRationale);
        sb.AppendLine(); sb.AppendLine("## Risks");
        foreach (var r in d.Risks)
            sb.AppendLine($"- Risk: {r.Risk} — Mitigation: {r.Mitigation}");
        sb.AppendLine(); sb.AppendLine("## Rollout"); sb.AppendLine(d.Rollout);
        sb.AppendLine(); sb.AppendLine("## Rollback"); sb.AppendLine(d.Rollback);
        sb.AppendLine(); sb.AppendLine("## Open questions (blocking only)");
        if (d.OpenQuestions.Count == 0) sb.AppendLine("- none");
        foreach (var q in d.OpenQuestions) sb.AppendLine($"- {q}");
        sb.AppendLine(); sb.AppendLine("## Assumptions");
        if (d.Assumptions.Count == 0) sb.AppendLine("- none");
        foreach (var a in d.Assumptions) sb.AppendLine($"- {a}");
        return sb.ToString();
    }

    private static HandoffPacket? LoadPacket(string workspace, string ticketId)
    {
        var path = Path.Combine(workspace, PacketRefFor(ticketId));
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<HandoffPacket>(
                File.ReadAllText(path), TicketStore.JsonOptions);
        }
        catch (JsonException) { return null; }
    }

    private static void SavePacket(string workspace, HandoffPacket packet)
    {
        var path = Path.Combine(workspace, PacketRefFor(packet.TicketId));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,
            JsonSerializer.Serialize(packet, TicketStore.JsonOptions));
    }

    /// Draft a spec and park it at the blocking plan-approval gate.
    /// Readiness is scanned and checkpointed first (entry criteria:
    /// triaged, readiness known). Station stays Pending until approval —
    /// a draft is not a completed spec.
    public static async Task<SpecResult> RunAsync(
        string workspace, string ticketId, IModelGateway? gateway,
        string modelName, bool dryRun, bool force, CancellationToken ct)
    {
        var store = new TicketStore(workspace);
        var ticket = store.Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var entry = ticket.Station("spec")
            ?? throw new InvalidOperationException("ticket plan has no spec station");
        if (entry.State == StationState.Completed && !force)
        {
            var approved = LoadPacket(workspace, ticketId);
            return new SpecResult
            {
                TicketId = ticketId, Status = "already-approved",
                SpecRef = SpecRefFor(ticketId),
                SpecHash = approved?.ArtifactHash ?? "",
                NextStation = ticket.NextStation()?.Station,
                HandoffPacketRef = entry.HandoffPacketRef,
            };
        }
        var triage = ticket.Station("triage");
        if (triage is not null && triage.State is not
                (StationState.Completed or StationState.SkippedVerified))
            throw new InvalidOperationException(
                "spec entry criteria not met: run triage first " +
                $"(triage is {triage.State})");

        var specPath = Path.Combine(workspace, SpecRefFor(ticketId));
        var existing = LoadPacket(workspace, ticketId);
        if (!force && !dryRun && existing is { Superseded: false } &&
            File.Exists(specPath) &&
            existing.Review.ApprovedHash is null)
        {
            return new SpecResult
            {
                TicketId = ticketId, Status = "draft-awaiting-approval",
                SpecRef = SpecRefFor(ticketId),
                SpecHash = HashOf(File.ReadAllText(specPath)),
                OpenQuestions = existing.OpenRisks,
                Evidence = ["existing draft awaiting plan approval; " +
                            "re-run with --force to redraft"],
                NextStation = ticket.NextStation()?.Station,
                HandoffPacketRef = PacketRefFor(ticketId),
            };
        }

        var readiness = ReadinessStation.Scan(workspace);
        var gaps = readiness.Gaps
            .Select(g => $"[{g.Severity}] {g.Category}: {g.Finding}").ToList();
        var triageContext = triage is null ? "not in plan"
            : string.Join("; ", triage.Evidence.Take(3));
        // Duplicate question from triage is surfaced, not buried: it rides
        // into the spec as a blocking question for the approver.
        var duplicateQuestion = triage?.Evidence
            .FirstOrDefault(e => e.StartsWith("question: Possible duplicate"))
            ?["question: ".Length..];

        if (!dryRun)
        {
            var readinessEntry = ticket.Station("readiness");
            if (readinessEntry is { State: StationState.Pending or StationState.Failed })
                store.Checkpoint(ticketId, "readiness", StationState.Completed,
                    [$"readiness scan {readiness.OverallScore}/100; gaps: " +
                     (gaps.Count == 0 ? "none" : string.Join("; ", gaps))]);
            store.Checkpoint(ticketId, "spec", StationState.Running);
            ticket = store.Load(ticketId)!;
        }

        var (draft, usedFallback, evidence) = await DraftAsync(
            ticket, triageContext, gaps, gateway, modelName, ct);
        if (duplicateQuestion is not null &&
            !draft.OpenQuestions.Contains(duplicateQuestion))
        {
            draft.OpenQuestions.Insert(0, duplicateQuestion);
            evidence.Add("duplicate question from triage carried into spec " +
                         "open questions for the approver");
        }
        var errors = Validate(draft, ticket,
            ticket.Goal + " " + string.Join(" ", ticket.Constraints));
        var readinessLine = $"{readiness.OverallScore}/100" +
            (gaps.Count == 0 ? ", no gaps" : $", gaps: {string.Join("; ", gaps)}");
        var markdown = RenderMarkdown(ticket, draft, modelName,
            usedFallback, readinessLine);
        var hash = HashOf(markdown);
        var result = new SpecResult
        {
            TicketId = ticketId,
            Status = "draft-awaiting-approval",
            SpecRef = SpecRefFor(ticketId),
            SpecHash = hash,
            ChosenOption = draft.ChosenOption,
            Options = draft.Options.Count,
            ChecksCovered = ticket.AcceptanceChecks.Count - errors.Count(
                e => e.Contains("not covered")),
            ChecksTotal = ticket.AcceptanceChecks.Count,
            ExecutableRatio = Math.Round(ExecutableRatio(draft), 3),
            OpenQuestions = draft.OpenQuestions,
            UsedFallback = usedFallback,
            Model = usedFallback ? "rule-fallback" : modelName,
            Evidence = evidence,
            ValidationErrors = errors,
            Applied = !dryRun,
            Markdown = markdown,
        };
        if (dryRun)
        {
            result.NextStation = ticket.NextStation()?.Station;
            return result;
        }
        if (errors.Count > 0)
        {
            store.Checkpoint(ticketId, "spec", StationState.Failed,
                ["spec draft failed deterministic validation: " +
                 string.Join("; ", errors)]);
            result.Status = "validation-failed";
            result.NextStation = ticket.NextStation()?.Station;
            return result;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(specPath)!);
        File.WriteAllText(specPath, markdown);
        var packet = new HandoffPacket
        {
            TicketId = ticketId,
            FromStation = "spec",
            ToStation = "implement",
            ArtifactRef = SpecRefFor(ticketId),
            ArtifactHash = hash,
            VerifierResults =
            [
                new() { Name = "spec-structure", Passed = true,
                        EvidenceRef = "sections present, options>=2, risks present" },
                new() { Name = "acceptance-coverage", Passed = true,
                        EvidenceRef = $"{result.ChecksCovered}/{result.ChecksTotal} " +
                                      "ticket checks covered" },
                new() { Name = "executable-checks",
                        Passed = result.ExecutableRatio >= 0.8 ||
                                 draft.AcceptanceChecks.All(
                                     c => c.Executable ||
                                          c.Verification.StartsWith("Manual")),
                        EvidenceRef = $"executable ratio {result.ExecutableRatio:P0}; " +
                                      "manual checks explicitly labelled" },
            ],
            AcceptanceChecks = ticket.AcceptanceChecks,
            OpenRisks = draft.OpenQuestions
                .Concat(draft.Risks.Select(r => r.Risk)).ToList(),
            Budget = new BudgetConsumed { ModelCalls = usedFallback ? 0 : 1 },
            TraceId = $"spec-{ticketId}",
            Review = new ReviewState { GateType = "blocking" },
        };
        SavePacket(workspace, packet);

        ticket.RecordDecision(
            usedFallback ? "rule" : $"model:{modelName}",
            $"spec draft: {draft.ChosenOption}, awaiting plan approval",
            $"spec hash {hash[..12]}; options {draft.Options.Count}; " +
            $"coverage {result.ChecksCovered}/{result.ChecksTotal}",
            evidence);
        store.Save(ticket);
        // Back to Pending: draft exists, plan approval is the gate.
        var updated = store.Checkpoint(ticketId, "spec", StationState.Pending,
            [$"spec draft awaiting plan approval: {SpecRefFor(ticketId)} " +
             $"hash {hash[..12]} via {result.Model}",
             .. evidence,
             .. draft.OpenQuestions.Select(q => $"question: {q}")],
            new BudgetConsumed { ModelCalls = usedFallback ? 0 : 1 },
            handoffPacketRef: PacketRefFor(ticketId));
        result.NextStation = updated.NextStation()?.Station;
        result.HandoffPacketRef = PacketRefFor(ticketId);
        return result;
    }

    /// Human plan approval, bound to the exact spec hash re-read from disk.
    /// A confirm prefix that does not match the current file refuses —
    /// approval of an edited spec is impossible by construction.
    public static SpecResult Approve(string workspace, string ticketId,
        string confirmPrefix)
    {
        var store = new TicketStore(workspace);
        var ticket = store.Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var packet = LoadPacket(workspace, ticketId)
            ?? throw new InvalidOperationException(
                "no spec draft on record; run ticket spec first");
        if (packet.Superseded)
            throw new InvalidOperationException(
                "spec packet superseded by send-back; redraft before approval");
        var specPath = Path.Combine(workspace, SpecRefFor(ticketId));
        if (!File.Exists(specPath))
            throw new InvalidOperationException(
                $"spec file missing: {SpecRefFor(ticketId)}");
        var hash = HashOf(File.ReadAllText(specPath));
        if (confirmPrefix.Length < 7 ||
            !hash.StartsWith(confirmPrefix.ToLowerInvariant(),
                StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"confirm prefix does not match current spec hash {hash[..12]}; " +
                "approval refused (spec changed since review, or wrong prefix)");
        if (hash != packet.ArtifactHash)
            throw new InvalidOperationException(
                "spec file hash differs from packet artifact hash; " +
                "redraft so packet and file agree before approval");

        packet.Review.Approver = "human";
        packet.Review.ApprovedHash = hash;
        SavePacket(workspace, packet);
        ticket.RecordDecision("human",
            $"plan approval: spec approved at hash {hash[..12]}",
            packet.OpenRisks.Count > 0
                ? "approved with open questions/risks acknowledged: " +
                  string.Join("; ", packet.OpenRisks.Take(3))
                : "approved; no open questions",
            [$"spec {SpecRefFor(ticketId)}", $"hash {hash}"]);
        store.Save(ticket);
        var updated = store.Checkpoint(ticketId, "spec", StationState.Completed,
            [$"plan approval: human approved spec hash {hash[..12]} " +
             "(exact-hash bound)"],
            handoffPacketRef: PacketRefFor(ticketId));
        return new SpecResult
        {
            TicketId = ticketId, Status = "approved",
            SpecRef = SpecRefFor(ticketId), SpecHash = hash,
            Applied = true,
            NextStation = updated.NextStation()?.Station,
            HandoffPacketRef = PacketRefFor(ticketId),
            Evidence = [$"approved hash {hash}"],
        };
    }

    /// Send-back: packet superseded (kept for audit), station returns to
    /// Pending, downstream approval invalidated. Redraft with --force.
    public static SpecResult SendBack(string workspace, string ticketId,
        string reason)
    {
        var store = new TicketStore(workspace);
        var ticket = store.Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var packet = LoadPacket(workspace, ticketId);
        if (packet is not null)
        {
            packet.Superseded = true;
            packet.Review.Approver = null;
            packet.Review.ApprovedHash = null;
            SavePacket(workspace, packet);
        }
        ticket.SendBackCount++;
        ticket.RecordDecision("human", "spec send-back", reason,
            [$"send-back #{ticket.SendBackCount}; packet superseded"]);
        store.Save(ticket);
        var updated = store.Checkpoint(ticketId, "spec", StationState.Pending,
            [$"sent back by human: {reason}; packet superseded, approval invalidated"]);
        return new SpecResult
        {
            TicketId = ticketId, Status = "sent-back",
            SpecRef = SpecRefFor(ticketId),
            SpecHash = packet?.ArtifactHash ?? "",
            Applied = true,
            NextStation = updated.NextStation()?.Station,
            HandoffPacketRef = PacketRefFor(ticketId),
            Evidence = [$"send-back: {reason}"],
        };
    }
}
