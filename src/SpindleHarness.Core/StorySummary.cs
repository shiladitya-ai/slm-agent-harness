namespace SpindleHarness.Core;

/// Phase 4e story-navigation summaries: Home / Factory / Connect data behind
/// the five-item story nav (Home, Work, Factory, Brain, Connect). Derived
/// from the same durable stores as the CLI — tickets, station catalog,
/// readiness scan, config — never a second source of truth.
public static class StorySummary
{
    /// Brain default since the Phase 3 gate passed (2026-12-28).
    public const string DefaultLocalModel = "spindle-qwen3-4b";
    public const string BaselineLocalModel = "qwen3:4b";

    public static readonly object ModelGates = new
    {
        model = DefaultLocalModel,
        positioning = "advanced-level software engineering expert: coding, code review, architecture, tool use",
        repair = "50/50", repairBaseline = "45/50",
        review = "9/10", reviewBaseline = "5/10",
        injection = "2/2", retrieval = "10/10",
        note = "Held-out golden tasks, never trained on. Baseline is the untuned qwen3:4b checkpoint.",
    };

    /// Home: what needs you now, factory health, one next step, setup.
    public static object Home(string workspace)
    {
        var tickets = new TicketStore(workspace).List();
        var needsMe = tickets.Where(t => WorkQueue.BucketOf(t) == "needs-me").ToList();
        var running = tickets.Count(t => WorkQueue.BucketOf(t) == "running");
        var done = tickets.Count(t => WorkQueue.BucketOf(t) == "done");
        var readiness = ReadinessStation.Scan(workspace);
        var built = StationCatalog.All.Count(s => s.Status.StartsWith("Built"));
        var cfg = HarnessConfig.Load(workspace);
        var configExists = File.Exists(HarnessConfig.PathFor(workspace));

        string nextStep;
        if (needsMe.Count > 0)
        {
            var first = needsMe[0];
            nextStep = $"Open Work: \"{first.Goal}\" waits on you at station " +
                       $"{first.NextStation()?.Station ?? "done"} ({first.RiskTier} risk).";
        }
        else if (readiness.Gaps.Any(g => g.Severity == "high"))
        {
            var gap = readiness.Gaps.First(g => g.Severity == "high");
            nextStep = $"Fix the top readiness gap ({gap.Category}): {gap.Fix}";
        }
        else if (tickets.Count == 0)
        {
            nextStep = "Create your first ticket: spindle ticket create . \"<goal>\" --risk medium";
        }
        else
        {
            nextStep = "Nothing needs you. Start new work from Work, or deepen a station in Factory.";
        }

        return new
        {
            needsMeCount = needsMe.Count,
            runningCount = running,
            doneCount = done,
            needsMe = needsMe.Select(WorkQueue.Summary).ToArray(),
            readiness = new
            {
                score = readiness.OverallScore,
                gaps = readiness.Gaps.Select(g => new
                {
                    severity = g.Severity, category = g.Category,
                    finding = g.Finding, fix = g.Fix,
                }).ToArray(),
            },
            stationsBuilt = built,
            stationsTotal = StationCatalog.All.Count,
            modelGates = ModelGates,
            nextStep,
            setup = new
            {
                configExists,
                localModel = cfg.LocalModel,
                defaultLocalModel = DefaultLocalModel,
                modelIsDefault = cfg.LocalModel == DefaultLocalModel,
                routerMode = cfg.RouterMode,
                ticketCount = tickets.Count,
            },
        };
    }

    /// Factory: the 14-station catalog as one sequential train timeline.
    /// State is derived deterministically from catalog status: Built = past,
    /// the first unbuilt station in catalog order = current frontier,
    /// every later unbuilt station = next todo (numbered in order).
    public static object Stations()
    {
        var all = StationCatalog.All;
        var currentIndex = -1;
        for (var i = 0; i < all.Count; i++)
            if (!all[i].Status.StartsWith("Built")) { currentIndex = i; break; }
        var todo = 0;
        var stations = all.Select((s, i) =>
        {
            var built = s.Status.StartsWith("Built");
            var state = built ? "past" : i == currentIndex ? "current" : "next";
            return new
            {
                id = s.Id, name = s.Name, group = s.Group, purpose = s.Purpose,
                input = s.InputContract, output = s.OutputContract,
                verifier = s.DeterministicVerifier,
                entryCriteria = s.EntryCriteria, exitCriteria = s.ExitCriteria,
                evalSuite = s.EvalSuite, gate = s.Gate,
                autonomy = s.Autonomy, reviewPolicy = s.ReviewPolicy,
                routing = s.RoutingDefault, status = s.Status,
                measuredScore = s.MeasuredScore,
                built,
                order = i + 1,
                state,
                todoNumber = state == "next" ? ++todo : 0,
            };
        }).ToArray();
        var current = currentIndex >= 0 ? all[currentIndex] : null;
        return new
        {
            stations,
            processGates = StationCatalog.ProcessGates,
            builtCount = stations.Count(x => x.built),
            totalCount = stations.Length,
            pastCount = stations.Count(x => x.state == "past"),
            currentCount = stations.Count(x => x.state == "current"),
            nextCount = stations.Count(x => x.state == "next"),
            currentId = current?.Id,
            currentName = current?.Name,
            currentReason = current is null
                ? "All stations built."
                : "First unbuilt station in catalog sequence — the build frontier.",
            nextThree = stations.Where(x => x.state == "next")
                .Take(3).Select(x => x.name).ToArray(),
        };
    }

    /// Connect: providers by category, honest status per adapter.
    /// built = adapter implemented and self-tested; contract = interface
    /// defined, adapter is a later slice; degraded = works with reduced
    /// capability by design (local zero-cloud).
    public static object Connect(string workspace)
    {
        var cfg = HarnessConfig.Load(workspace);
        bool EnvPresent(string name) =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name));

        var categories = new[]
        {
            new
            {
                category = "Repository",
                providers = new[]
                {
                    Provider("GitHub", "built", "Draft PRs, checks polling, evidence comments. Token env: GITHUB_TOKEN.",
                        EnvPresent("GITHUB_TOKEN") ? "token env present" : "token env not set (probe still works read-only)"),
                    Provider("Azure DevOps (VSO) Repos", "built", "Draft PRs, work-item refs, PR statuses, poll-only (unsigned hooks). PAT env: AZURE_DEVOPS_PAT.",
                        EnvPresent("AZURE_DEVOPS_PAT") ? "PAT env present" : "PAT env not set"),
                    Provider("Local Git", "built", "Zero-cloud default. No PR surface; evidence stays in ticket/handoff packet.", "always available"),
                },
            },
            new
            {
                category = "Work items",
                providers = new[]
                {
                    Provider("Azure Boards", "contract", "IWorkItemProvider defined; transition-safe sync, never bypassRules. Adapter next slice.", "not connected"),
                    Provider("GitHub Issues", "built", "Intake: labelled issues -> ticket work-orders (spindle intake github <owner/repo>, dry-run default). Factory state as spindle:* labels; never closes issues. Token env: GITHUB_TOKEN.",
                        EnvPresent("GITHUB_TOKEN") ? "token env present" : "token env not set (dry-run read still works on public repos)"),
                    Provider("Local tickets", "built", "Durable ticket work-orders in .spindle/tickets — the Work queue.", "always available"),
                },
            },
            new
            {
                category = "Pipelines (CI/CD)",
                providers = new[]
                {
                    Provider("GitHub Actions", "contract", "IPipelineProvider defined; check-runs already polled via repository adapter.", "CI decides, harness posts evidence"),
                    Provider("Azure Pipelines", "contract", "IPipelineProvider defined. Adapter next slice.", "not connected"),
                    Provider("Jenkins", "contract", "IPipelineProvider defined; no native PR checks — harness posts result as check/status.", "not connected"),
                },
            },
            new
            {
                category = "Models",
                providers = new[]
                {
                    Provider($"Local SLM ({DefaultLocalModel})", "built",
                        "Advanced-level expert, Phase 3 gate passed. Served by Ollama/llama.cpp on your GPU.",
                        cfg.LocalModel == DefaultLocalModel ? "configured as default" : $"config still points at {cfg.LocalModel} — update in Brain > Routing"),
                    Provider("Cloud router", "built", $"Mode: {cfg.RouterMode}. OpenAI-compatible endpoint; key by env-var name only ({cfg.CloudKeyEnv}).",
                        string.IsNullOrEmpty(cfg.CloudModel) ? "no cloud model configured" : cfg.CloudModel),
                },
            },
            new
            {
                category = "MCP tools",
                providers = new[]
                {
                    Provider("Built-in server", "built", "read_file / list_dir / run_build, workspace-jailed, no Node/uv needed.", "always available"),
                    Provider("Marketplace servers", "built", "Connect & list tools from the MCP tab; npx/uvx servers need Node.js/uv installed.", "test before trusting"),
                },
            },
        };

        // Contract providers are planned work, not degradation: the badge
        // counts only providers that work with reduced capability.
        var degraded = categories
            .SelectMany(c => c.providers)
            .Count(p => p.status == "degraded");
        var contract = categories
            .SelectMany(c => c.providers)
            .Count(p => p.status == "contract");
        return new { categories, degradedCount = degraded, contractCount = contract };

        static dynamic Provider(string name, string status, string detail, string health) =>
            new { name, status, detail, health };
    }
}
