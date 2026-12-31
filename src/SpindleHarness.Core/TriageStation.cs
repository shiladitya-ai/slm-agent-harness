using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4g — Triage station (catalog: classify, dedupe, route work).
// Model proposes, deterministic decides:
//   - the SLM classifies (category, risk suggestion, route, questions)
//     schema-constrained via the existing Ollama gateway;
//   - deterministic rules own the risk floor (a suggestion never lowers
//     the ticket tier or a keyword floor), duplicate detection vs open
//     tickets, underspecified detection, and route validity;
//   - underspecified or duplicate-suspect work routes to Needs me with
//     clarifying questions — triage never auto-closes or merges anything.
// When the model is unavailable the rule-based fallback runs and is
// labelled as fallback in evidence, never passed off as a model result.

public sealed class TriageResult
{
    public string TicketId { get; set; } = "";
    public string Category { get; set; } = "";       // bug|feature|refactor|docs|security|incident
    public string RiskSuggested { get; set; } = "";  // model/fallback suggestion
    public string RiskFinal { get; set; } = "";      // after deterministic floor
    public string Route { get; set; } = "";          // readiness|spec|needs-me
    public double Confidence { get; set; }
    public string Rationale { get; set; } = "";
    public List<string> Questions { get; set; } = new();
    public string? DuplicateOf { get; set; }
    public double DuplicateSimilarity { get; set; }
    public bool Underspecified { get; set; }
    public bool UsedFallback { get; set; }
    public string Model { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
    public bool Applied { get; set; }
    public string? NextStation { get; set; }
    public string? HandoffPacketRef { get; set; }
}

public static class TriageStation
{
    public static readonly string[] Categories =
        ["bug", "feature", "refactor", "docs", "security", "incident"];
    public static readonly string[] Routes = ["readiness", "spec", "needs-me"];
    public const double DuplicateThreshold = 0.6;

    private static readonly HashSet<string> Stopwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "to", "of", "for", "in", "on", "and", "or", "with",
        "add", "fix", "update", "make", "when", "is", "are", "be", "it",
    };

    private static readonly string[] SecurityKeywords =
        ["auth", "password", "token", "secret", "credential", "encryption",
         "pii", "payment", "vulnerab", "cve", "xss", "injection", "permission",
         "access control", "session", "certificate"];
    private static readonly string[] IncidentKeywords =
        ["outage", "sev1", "sev 1", "sev2", "sev 2", "production down",
         "service down", "incident", "data loss"];

    public static HashSet<string> Tokens(string text) =>
        new(text.ToLowerInvariant()
            .Split([' ', '\t', '\n', '\r', '-', '_', '/', '.', ',', ':', ';', '(', ')', '[', ']'],
                StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 2 && !Stopwords.Contains(t)),
            StringComparer.OrdinalIgnoreCase);

    /// Jaccard similarity over normalized goal tokens. Deterministic and
    /// explainable: the shared tokens are the duplicate evidence.
    public static double Similarity(string a, string b)
    {
        var ta = Tokens(a); var tb = Tokens(b);
        if (ta.Count == 0 || tb.Count == 0) return 0;
        var inter = ta.Count(t => tb.Contains(t));
        var union = ta.Count + tb.Count - inter;
        return union == 0 ? 0 : (double)inter / union;
    }

    public sealed record PreChecks(
        string? DuplicateOf, double DuplicateSimilarity, bool Underspecified,
        RiskTier RiskFloor, List<string> Findings);

    /// Deterministic pre-checks run before (and independently of) any
    /// model call: duplicates, missing acceptance checks, scope keywords.
    public static PreChecks PreCheck(TicketWorkOrder ticket,
        IReadOnlyList<TicketWorkOrder> others)
    {
        var findings = new List<string>();
        string? dupOf = null; var dupSim = 0.0;
        foreach (var other in others.Where(o => o.Id != ticket.Id &&
                     o.NextStation() is not null))
        {
            var sim = Similarity(ticket.Goal, other.Goal);
            if (sim > dupSim) { dupSim = sim; dupOf = other.Id; }
        }
        if (dupSim < DuplicateThreshold) dupOf = null;
        else findings.Add(
            $"duplicate-suspect: similarity {dupSim:F2} >= {DuplicateThreshold:F2} vs {dupOf}");

        var underspecified = ticket.AcceptanceChecks.Count == 0;
        if (underspecified)
            findings.Add("underspecified: no acceptance checks on ticket");
        if (Tokens(ticket.Goal).Count < 3)
        {
            underspecified = true;
            findings.Add("underspecified: goal too vague to route");
        }

        var text = (ticket.Goal + " " + string.Join(" ", ticket.Constraints))
            .ToLowerInvariant();
        var floor = RiskTier.Low;
        if (IncidentKeywords.Any(k => text.Contains(k)))
        {
            floor = RiskTier.High;
            findings.Add("risk floor High: incident keywords in scope");
        }
        if (text.Contains("sev1") || text.Contains("sev 1") || text.Contains("data loss"))
        {
            floor = RiskTier.Critical;
            findings.Add("risk floor Critical: sev1/data-loss keywords");
        }
        if (SecurityKeywords.Any(k => text.Contains(k)))
        {
            if (floor < RiskTier.High) floor = RiskTier.High;
            findings.Add("risk floor High: security-sensitive scope keywords");
        }
        return new PreChecks(dupOf, dupSim, underspecified, floor, findings);
    }

    /// Rule-based classification. Used when the model is unavailable and
    /// always labelled fallback — a degraded path, not a silent swap.
    public static (string Category, RiskTier Risk, string Route, string Rationale)
        RuleClassify(TicketWorkOrder ticket)
    {
        var text = (ticket.Goal + " " + string.Join(" ", ticket.Constraints))
            .ToLowerInvariant();
        bool Has(params string[] ks) => ks.Any(k => text.Contains(k));
        var category =
            Has("outage", "sev1", "sev2", "incident", "production down", "service down") ? "incident" :
            Has("vulnerab", "cve", "xss", "injection", "auth bypass", "secret leak",
                "security", "encrypt") ? "security" :
            Has("crash", "error", "fails", "failing", "broken", "regression", "bug",
                "exception", "timeout", "incorrect", "wrong") ? "bug" :
            Has("document", "readme", "docs", "guide", "changelog") ? "docs" :
            Has("refactor", "rename", "cleanup", "clean up", "migrate", "extract",
                "restructure", "deprecat") ? "refactor" :
            "feature";
        // Generic risk rubric, same calibration the prompt teaches:
        // docs/cosmetic with no production impact is Low; contained
        // feature/bug/refactor work is Medium; security/incident scope
        // is High (deterministic floor may raise further to Critical).
        var risk = category switch
        {
            "incident" or "security" => RiskTier.High,
            "docs" => RiskTier.Low,
            _ => RiskTier.Medium,
        };
        // Route = next station after triage. Plan order is
        // triage -> readiness -> spec, so specified work routes to
        // readiness; underspecified work is forced to needs-me below.
        var route = "readiness";
        return (category, risk, route,
            $"rule-based fallback: keyword class '{category}'");
    }

    private static JsonElement Schema() => JsonDocument.Parse("""
        {"type":"object","properties":{
          "category":{"type":"string","enum":["bug","feature","refactor","docs","security","incident"]},
          "risk":{"type":"string","enum":["low","medium","high","critical"]},
          "route":{"type":"string","enum":["readiness","spec","needs-me"]},
          "confidence":{"type":"number"},
          "rationale":{"type":"string"},
          "questions":{"type":"array","items":{"type":"string"}}},
         "required":["category","risk","route","confidence","rationale","questions"]}
        """).RootElement.Clone();

    /// Classify one ticket. gateway null (or a failed/invalid model call)
    /// means labelled rule fallback. Deterministic decisions are applied
    /// after the proposal in all paths.
    public static async Task<TriageResult> ClassifyAsync(
        TicketWorkOrder ticket, IReadOnlyList<TicketWorkOrder> others,
        IModelGateway? gateway, string modelName, CancellationToken ct)
    {
        var pre = PreCheck(ticket, others);
        string category, rationale, route;
        RiskTier suggested;
        double confidence;
        var questions = new List<string>();
        var usedFallback = false;
        long estTokens = 0;

        if (gateway is null)
        {
            (category, suggested, route, rationale) = RuleClassify(ticket);
            confidence = 0.5; usedFallback = true;
        }
        else
        {
            try
            {
                var system =
                    "You are the triage station of a software factory. Classify the " +
                    "work item. Category: bug, feature, refactor, docs, security, or " +
                    "incident. Route is the NEXT station after triage; plan order is " +
                    "triage -> readiness -> spec. Route readiness for specified work " +
                    "(repo/context check is next), spec only when readiness is already " +
                    "completed or skipped-verified, or needs-me when the item is " +
                    "underspecified. " +
                    "QUESTIONS ARE BLOCKING ONLY: ask a question only when the item " +
                    "cannot be routed or started without a human answer " +
                    "(underspecified scope, missing acceptance criteria, or a " +
                    "decision only a human can make). If acceptance checks are " +
                    "present and you route readiness or spec, questions MUST be " +
                    "an empty array [] — do not ask nice-to-have, scoping, or " +
                    "implementation-detail questions; later stations handle those. " +
                    "RISK RUBRIC (suggest by blast radius, not by default): " +
                    "low = docs, cosmetic, or internal-only change with no " +
                    "production behaviour impact; " +
                    "medium = contained feature, bug fix, or refactor affecting " +
                    "one area with reversible impact; " +
                    "high = security, payment, authentication, authorization, " +
                    "personal/financial data, or broad production behaviour; " +
                    "critical = active incident, data loss, or sev1-class outage. " +
                    "Do not default to medium when the rubric clearly says low, " +
                    "high, or critical. " +
                    "Never suggest closing or merging the item. " +
                    "Answer only with the schema JSON.";
                var user =
                    $"Goal: {ticket.Goal}\n" +
                    $"Constraints: {string.Join("; ", ticket.Constraints)}\n" +
                    $"Acceptance checks: {(ticket.AcceptanceChecks.Count == 0 ? "(none)" : string.Join("; ", ticket.AcceptanceChecks.Select(c => c.Description)))}\n" +
                    $"Current risk tier: {ticket.RiskTier}\n" +
                    $"Source: {ticket.SourceId ?? "local"}";
                var raw = await gateway.CompleteStructuredAsync(
                    system, user, Schema(), maxTokens: 512, ct);
                estTokens = (system.Length + user.Length + raw.Length) / 4;
                using var doc = JsonDocument.Parse(raw);
                var r = doc.RootElement;
                category = r.GetProperty("category").GetString() ?? "";
                route = r.GetProperty("route").GetString() ?? "";
                rationale = r.TryGetProperty("rationale", out var rat)
                    ? rat.GetString() ?? "" : "";
                confidence = r.TryGetProperty("confidence", out var conf) &&
                             conf.ValueKind == JsonValueKind.Number
                    ? Math.Clamp(conf.GetDouble(), 0, 1) : 0.5;
                suggested = Enum.TryParse<RiskTier>(
                    r.GetProperty("risk").GetString(), ignoreCase: true, out var sr)
                    ? sr : RiskTier.Medium;
                if (r.TryGetProperty("questions", out var qs) &&
                    qs.ValueKind == JsonValueKind.Array)
                    questions = qs.EnumerateArray()
                        .Select(q => q.GetString() ?? "")
                        .Where(q => q.Length > 0).Take(3).ToList();
                if (!Categories.Contains(category) || !Routes.Contains(route))
                    throw new InvalidDataException(
                        $"model returned out-of-contract category/route: {category}/{route}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                (category, suggested, route, rationale) = RuleClassify(ticket);
                rationale += $"; model unavailable ({ex.GetType().Name})";
                confidence = 0.5; usedFallback = true; questions = new();
            }
        }

        // Deterministic decisions over the proposal.
        var evidence = new List<string>(pre.Findings);
        var riskFinal = new[] { ticket.RiskTier, suggested, pre.RiskFloor }.Max();
        if (riskFinal > suggested)
            evidence.Add($"risk raised {suggested} -> {riskFinal} by deterministic floor " +
                         "(suggestion never lowers tier)");
        // Route semantics: spec cannot jump the queue. Unless readiness
        // is already Completed/SkippedVerified on this ticket, the next
        // station after triage is readiness (plan order), whatever the
        // proposal said. Deterministic, evidence recorded.
        var readinessState = ticket.Station("readiness")?.State;
        if (route == "spec" && readinessState is not
                (StationState.Completed or StationState.SkippedVerified))
        {
            evidence.Add("route spec -> readiness: readiness is next in " +
                         "plan order (triage -> readiness -> spec) and is " +
                         "not completed/skipped-verified");
            route = "readiness";
        }
        if (pre.DuplicateOf is not null)
        {
            route = "needs-me";
            questions.Insert(0,
                $"Possible duplicate of {pre.DuplicateOf} " +
                $"(similarity {pre.DuplicateSimilarity:F2}). Confirm before factory work starts?");
            evidence.Add("route forced needs-me: duplicate-suspect (never auto-merge/close)");
        }
        if (pre.Underspecified)
        {
            if (ticket.AcceptanceChecks.Count == 0)
                questions.Add("What are the acceptance criteria for done?");
            if (route != "needs-me")
            {
                evidence.Add($"route {route} -> needs-me: underspecified work " +
                             "waits on human answers, not a station");
                route = "needs-me";
            }
        }
        // Blocking-questions-only contract, enforced deterministically:
        // questions exist to park work in Needs me. When the item routes
        // onward (readiness/spec) and acceptance checks are present, any
        // model questions are non-blocking by definition and are dropped
        // with an evidence note — never silently, never parked.
        if (route != "needs-me" && questions.Count > 0)
        {
            evidence.Add($"dropped {questions.Count} non-blocking model " +
                         "question(s): route is " + route + " with acceptance " +
                         "checks present; questions are blocking-only");
            questions = new();
        }
        if (route == "needs-me" && questions.Count == 0)
            questions.Add("What decision or information is needed to route this work?");
        evidence.Add(usedFallback
            ? "classification: rule-based fallback (labelled)"
            : $"classification: model {modelName}, schema-constrained");
        if (estTokens > 0)
            evidence.Add($"model tokens ~{estTokens} (estimated; gateway returns text only)");

        return new TriageResult
        {
            TicketId = ticket.Id,
            Category = category,
            RiskSuggested = suggested.ToString(),
            RiskFinal = riskFinal.ToString(),
            Route = route,
            Confidence = confidence,
            Rationale = rationale,
            Questions = questions.Distinct().Take(4).ToList(),
            DuplicateOf = pre.DuplicateOf,
            DuplicateSimilarity = Math.Round(pre.DuplicateSimilarity, 3),
            Underspecified = pre.Underspecified,
            UsedFallback = usedFallback,
            Model = usedFallback ? "rule-fallback" : modelName,
            Evidence = evidence,
        };
    }

    /// Run triage and checkpoint it: Running -> Completed with evidence,
    /// decision record, risk raise applied, HandoffPacket written under
    /// .spindle/handoffs/. Dry-run classifies only and writes nothing.
    /// Already-triaged tickets are reported, not re-run, unless forced.
    public static async Task<TriageResult> RunAsync(
        string workspace, string ticketId, IModelGateway? gateway,
        string modelName, bool dryRun, bool force, CancellationToken ct)
    {
        var store = new TicketStore(workspace);
        var ticket = store.Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var entry = ticket.Station("triage")
            ?? throw new InvalidOperationException("ticket plan has no triage station");
        if (entry.State == StationState.Completed && !force)
        {
            return new TriageResult
            {
                TicketId = ticketId,
                Category = "(already triaged)",
                Route = ticket.NextStation()?.Station ?? "done",
                Rationale = "triage already Completed; re-run with --force to redo",
                NextStation = ticket.NextStation()?.Station,
                HandoffPacketRef = entry.HandoffPacketRef,
            };
        }

        var others = store.List();
        if (!dryRun)
            store.Checkpoint(ticketId, "triage", StationState.Running);
        var result = await ClassifyAsync(ticket, others, gateway, modelName, ct);
        result.Applied = !dryRun;
        if (dryRun)
        {
            result.NextStation = ticket.NextStation()?.Station;
            return result;
        }

        // Reload after Running checkpoint; apply risk raise + decision.
        ticket = store.Load(ticketId)!;
        if (Enum.TryParse<RiskTier>(result.RiskFinal, out var final) &&
            final > ticket.RiskTier)
            ticket.RiskTier = final;
        ticket.RecordDecision(
            result.UsedFallback ? "rule" : $"model:{modelName}",
            $"triage: {result.Category}, risk {result.RiskFinal}, route {result.Route}",
            result.Rationale, result.Evidence);
        store.Save(ticket);

        var packetDir = Path.Combine(workspace, ".spindle", "handoffs");
        Directory.CreateDirectory(packetDir);
        var packetRef = $".spindle/handoffs/{ticketId}-triage.json";
        var artifact = JsonSerializer.Serialize(result, TicketStore.JsonOptions);
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(artifact))).ToLowerInvariant();
        var next = ticket.StationPlan
            .SkipWhile(s => s.Station != "triage").Skip(1)
            .FirstOrDefault(s => s.State is StationState.Pending or StationState.Failed)
            ?.Station ?? "readiness";
        var packet = new HandoffPacket
        {
            TicketId = ticketId,
            FromStation = "triage",
            ToStation = next,
            ArtifactRef = packetRef,
            ArtifactHash = hash,
            VerifierResults =
            [
                new() { Name = "triage-schema", Passed = true,
                        EvidenceRef = $"category={result.Category} route={result.Route}" },
                new() { Name = "duplicate-check", Passed = true,
                        EvidenceRef = result.DuplicateOf is null
                            ? $"no duplicate >= {DuplicateThreshold:F2}"
                            : $"duplicate-suspect {result.DuplicateOf} " +
                              $"{result.DuplicateSimilarity:F2}, routed needs-me" },
                new() { Name = "risk-floor", Passed = true,
                        EvidenceRef = $"final risk {result.RiskFinal}" },
            ],
            AcceptanceChecks = ticket.AcceptanceChecks,
            OpenRisks = result.Questions,
            Budget = new BudgetConsumed
            {
                ModelCalls = result.UsedFallback ? 0 : 1,
            },
            TraceId = $"triage-{ticketId}",
            Review = new ReviewState
            {
                GateType = result.Route == "needs-me" ? "blocking" : "none",
            },
        };
        File.WriteAllText(Path.Combine(workspace, packetRef),
            JsonSerializer.Serialize(packet, TicketStore.JsonOptions));

        var evidence = new List<string>
        {
            $"category={result.Category} risk={result.RiskFinal} route={result.Route} " +
            $"confidence={result.Confidence:F2} via {result.Model}",
        };
        evidence.AddRange(result.Evidence);
        evidence.AddRange(result.Questions.Select(q => $"question: {q}"));
        var updated = store.Checkpoint(ticketId, "triage", StationState.Completed,
            evidence,
            new BudgetConsumed { ModelCalls = result.UsedFallback ? 0 : 1 },
            handoffPacketRef: packetRef);
        result.NextStation = updated.NextStation()?.Station;
        result.HandoffPacketRef = packetRef;
        return result;
    }
}
