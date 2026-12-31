using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SpindleHarness.Core;

// Phase 4f — Intake importer: external work item -> ticket work-order.
// Deterministic mapping, no model call: goal from title, constraints
// from body, acceptance checks parsed from checklist / acceptance
// section, risk tier from labels. Dedupe by external source id:
// re-importing the same issue updates the source snapshot on the
// existing ticket and preserves station states, budget and decisions
// — polling intake on a schedule never duplicates work (§2.3).
//
// Entry assessment on import is deliberately conservative: an issue
// body that merely mentions a PR/branch is not evidence a diff meets
// exit criteria, so imported work enters at Triage with the full plan
// until a human (or provider read-back) supplies real artifact
// evidence through `ticket assess`. Skips are never assumed (§2.3).

public sealed record IntakePlanItem(
    GitHubIssue Issue,
    string Action,          // create | update | unchanged
    string? TicketId,
    RiskTier Risk,
    int AcceptanceChecks,
    string EntryStation);

public static partial class IntakeImporter
{
    public const string ProviderName = "github-issues";

    public static string SourceIdFor(string owner, string repo, int number) =>
        $"{owner}/{repo}#{number}";

    /// Content hash of the source as imported. updated_at is excluded
    /// on purpose: a comment or label touch that changes nothing the
    /// ticket carries must read as unchanged, not as an update.
    public static string SourceHash(GitHubIssue issue)
    {
        var material = string.Join("\n",
            issue.Title, issue.Body,
            string.Join(",", issue.Labels.OrderBy(l => l, StringComparer.OrdinalIgnoreCase)));
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
    }

    public static RiskTier RiskFromLabels(IReadOnlyList<string> labels)
    {
        var lower = labels.Select(l => l.ToLowerInvariant()).ToList();
        bool Has(params string[] needles) =>
            lower.Any(l => needles.Any(n => l == n || l.Contains(n)));
        if (Has("critical", "p0", "sev1", "sev-1")) return RiskTier.Critical;
        if (Has("high", "p1", "priority", "sev2", "sev-2")) return RiskTier.High;
        if (Has("low", "p3", "nice-to-have")) return RiskTier.Low;
        return RiskTier.Medium;
    }

    /// Acceptance checks from the issue body: markdown checklist items
    /// anywhere, plus bullet lines under an Acceptance heading. A
    /// checked box in the issue is the author's claim, not verified
    /// evidence — imported checks start Pending either way.
    public static List<AcceptanceCheck> ParseAcceptanceChecks(string body)
    {
        var checks = new List<AcceptanceCheck>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string text)
        {
            text = text.Trim().TrimEnd('.');
            if (text.Length < 3 || !seen.Add(text)) return;
            checks.Add(new AcceptanceCheck
            {
                Id = $"ac-{checks.Count + 1}",
                Description = text,
                Status = AcceptanceStatus.Pending,
            });
        }

        var inAcceptance = false;
        foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#'))
            {
                inAcceptance = line.Contains("acceptance", StringComparison.OrdinalIgnoreCase)
                               || line.Contains("definition of done", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            var checklist = ChecklistRegex().Match(line);
            if (checklist.Success) { Add(checklist.Groups[1].Value); continue; }
            if (inAcceptance && (line.StartsWith("- ") || line.StartsWith("* ")))
                Add(line[2..]);
        }
        return checks;
    }

    [GeneratedRegex(@"^[-*]\s+\[[ xX]\]\s+(.+)$")]
    private static partial Regex ChecklistRegex();

    public static List<string> ConstraintsFromBody(GitHubIssue issue, string owner, string repo)
    {
        var constraints = new List<string>
        {
            $"Source: GitHub issue {SourceIdFor(owner, repo, issue.Number)}" +
            (issue.HtmlUrl is null ? "" : $" ({issue.HtmlUrl})"),
        };
        var body = issue.Body.Trim();
        if (body.Length > 0)
        {
            // Body excerpt as constraint context, bounded: the ticket
            // carries enough to plan from; the issue remains canonical.
            var excerpt = body.Length <= 1000 ? body : body[..1000] + " …[truncated, see issue]";
            constraints.Add(excerpt);
        }
        if (issue.Labels.Count > 0)
            constraints.Add($"Labels: {string.Join(", ", issue.Labels)}");
        return constraints;
    }

    /// Plan an import without writing anything (dry-run). Actions are
    /// derived from the store's current tickets + source hashes.
    public static IReadOnlyList<IntakePlanItem> Plan(
        TicketStore store, string owner, string repo, IReadOnlyList<GitHubIssue> issues)
    {
        var existing = store.List()
            .Where(t => t.SourceProvider == ProviderName && t.SourceId is not null)
            .ToDictionary(t => t.SourceId!, StringComparer.OrdinalIgnoreCase);
        return issues.Select(issue =>
        {
            var sourceId = SourceIdFor(owner, repo, issue.Number);
            var hash = SourceHash(issue);
            var action = !existing.TryGetValue(sourceId, out var ticket) ? "create"
                : ticket.SourceHash == hash ? "unchanged" : "update";
            return new IntakePlanItem(
                issue, action, ticket?.Id, RiskFromLabels(issue.Labels),
                ParseAcceptanceChecks(issue.Body).Count, "triage");
        }).ToList();
    }

    /// Apply a plan: create new tickets, refresh source snapshots on
    /// changed ones (station states/budget/decisions preserved),
    /// leave unchanged ones untouched. Returns the plan with ticket
    /// ids filled in for creates.
    public static IReadOnlyList<IntakePlanItem> Apply(
        TicketStore store, string owner, string repo, IReadOnlyList<GitHubIssue> issues)
    {
        var plan = Plan(store, owner, repo, issues).ToList();
        var existing = store.List()
            .Where(t => t.SourceProvider == ProviderName && t.SourceId is not null)
            .ToDictionary(t => t.SourceId!, StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < plan.Count; i++)
        {
            var item = plan[i];
            var issue = item.Issue;
            var sourceId = SourceIdFor(owner, repo, issue.Number);
            switch (item.Action)
            {
                case "unchanged":
                    break;
                case "create":
                {
                    var ticket = TicketWorkOrder.Create(
                        issue.Title, item.Risk,
                        actor: "intake:github-issues",
                        triggerSource: $"github-issue:{sourceId}");
                    ticket.Constraints = ConstraintsFromBody(issue, owner, repo);
                    ticket.AcceptanceChecks = ParseAcceptanceChecks(issue.Body);
                    if (ticket.AcceptanceChecks.Count == 0)
                        ticket.AcceptanceChecks.Add(new AcceptanceCheck
                        {
                            Id = "ac-1",
                            Description = $"Acceptance for {sourceId} confirmed at spec station " +
                                          "(issue carried no checklist/acceptance section)",
                            Status = AcceptanceStatus.Pending,
                        });
                    ticket.SourceProvider = ProviderName;
                    ticket.SourceId = sourceId;
                    ticket.SourceUrl = issue.HtmlUrl;
                    ticket.SourceHash = SourceHash(issue);
                    // Entry assessment: fresh imported work, no verified
                    // artifacts — enters at Triage, nothing skipped.
                    var assessment = EntryAssessment.Assess(ticket, new ArtifactState());
                    EntryAssessment.Apply(ticket, assessment, actor: "rule:intake");
                    ticket.RecordDecision("rule:intake",
                        $"imported from GitHub issue {sourceId}",
                        $"risk {item.Risk} from labels [{string.Join(", ", issue.Labels)}]; " +
                        $"{ticket.AcceptanceChecks.Count} acceptance check(s) parsed; " +
                        "entry at triage (issue text is not artifact evidence)");
                    store.Save(ticket);
                    plan[i] = item with { TicketId = ticket.Id };
                    break;
                }
                case "update":
                {
                    var ticket = existing[sourceId];
                    ticket.Goal = issue.Title;
                    ticket.Constraints = ConstraintsFromBody(issue, owner, repo);
                    // Refresh acceptance checks, preserving status/evidence
                    // for checks whose description survives the edit.
                    var prior = ticket.AcceptanceChecks.ToDictionary(
                        c => c.Description, StringComparer.OrdinalIgnoreCase);
                    var refreshed = ParseAcceptanceChecks(issue.Body);
                    foreach (var check in refreshed)
                        if (prior.TryGetValue(check.Description, out var old))
                        {
                            check.Status = old.Status;
                            check.Evidence = old.Evidence;
                        }
                    if (refreshed.Count > 0) ticket.AcceptanceChecks = refreshed;
                    ticket.SourceUrl = issue.HtmlUrl;
                    ticket.SourceHash = SourceHash(issue);
                    ticket.RecordDecision("rule:intake",
                        $"source updated from GitHub issue {sourceId}",
                        "issue content changed since last import; station states, " +
                        "budget and prior decisions preserved");
                    store.Save(ticket);
                    break;
                }
            }
        }
        return plan;
    }
}
