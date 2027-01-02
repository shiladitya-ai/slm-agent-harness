using System.Text.RegularExpressions;

namespace SpindleHarness.Core;

// Implement verifier guards added after the 2027-01-01 gate run exposed
// vacuous-green holes: the model overwrote a lab golden task
// (lab/phase0/golden-tasks/task-001.../Program.cs) with a PaymentClient
// containing invalid catch/else syntax and an IsTransientError placeholder
// returning false, and the station completed because the changed file was
// not part of any project the verifier built. These guards are
// deterministic and run pre-write, feeding repair feedback:
//   - scope: lab/**, docs/diagrams, eval-results, golden/fixture paths are
//     never implementation targets unless the ticket explicitly names them;
//   - compilation coverage: every changed .cs must be owned by a project
//     under src/ (or a root project) that actually includes the file, and
//     the verifier builds that owning project specifically;
//   - placeholder: TODO/FIXME/placeholder/NotImplemented/stub returns are
//     refused when acceptance checks require real behavior;
//   - rewrite: full-file rewrites of existing large files (>8000 chars),
//     proposals deleting >30% of an existing file's lines, and edits to
//     core infrastructure files are refused unless the ticket explicitly
//     names the exact path — the 2027-01-01 force run rewrote
//     AgentLoop.cs at 34-38K chars, truncating the JSON and leaving a
//     +37/-98 destructive patch. New work is one new small file;
//   - BCL-only scope: test files (*Test.cs/*Tests.cs) belong to the
//     test-generation station and external packages (Moq/Xunit/...) the
//     owning project does not reference can never compile — the next
//     force run paired a good PaymentClient.cs with a Moq/Xunit
//     PaymentClientTests.cs and burned iterations on a build failure
//     validation could have named pre-write.
public static class ImplementGuards
{
    public static string? ScopeViolation(string path, TicketWorkOrder? ticket)
    {
        var norm = path.Trim().Replace('\\', '/');
        var segments = norm.Split('/');
        var lower = segments.Select(x => x.ToLowerInvariant()).ToArray();
        var file = lower[^1];
        string? why = null;
        if (lower[0] == "lab")
            why = "lab/ eval+golden fixtures are not implementation targets";
        else if (lower.Length >= 2 && lower[0] == "docs" && lower[1] == "diagrams")
            why = "docs/diagrams generated assets are not implementation targets";
        else if (file.Contains("eval-results"))
            why = "eval result artifacts are not implementation targets";
        else if (lower.Any(x => x is "golden" or "golden-tasks" or "fixtures"
                                     or "fixture" or "testdata"))
            why = "golden/fixture paths are not implementation targets";
        if (why is null) return null;
        if (ticket is not null && TicketExplicitlyTargets(ticket, norm)) return null;
        return $"scope refused: {why}: {norm} " +
               "(put new code under src/<ExistingProject>/; the ticket must " +
               "explicitly name this path to override)";
    }

    public static bool TicketExplicitlyTargets(TicketWorkOrder ticket, string norm)
    {
        var text = string.Join("\n", new[] { ticket.Goal }
            .Concat(ticket.Constraints).Concat(ticket.PolicyScope)
            .Concat(ticket.AcceptanceChecks.Select(c => c.Description)))
            .Replace('\\', '/');
        return text.Contains(norm, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly (Regex Pattern, string Label)[] PlaceholderPatterns =
    [
        (new Regex(@"\bTODO\b", RegexOptions.IgnoreCase), "TODO"),
        (new Regex(@"\bFIXME\b", RegexOptions.IgnoreCase), "FIXME"),
        (new Regex(@"\bplaceholder\b", RegexOptions.IgnoreCase), "placeholder"),
        (new Regex(@"NotImplementedException"), "NotImplementedException"),
        (new Regex(@"not implemented", RegexOptions.IgnoreCase), "not implemented"),
        (new Regex(@"return\s+(false|default|null|0)\s*;\s*//"),
            "stub return with comment"),
    ];

    public static List<string> PlaceholderViolations(ImplementFile f)
    {
        var errors = new List<string>();
        if (!f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            return errors;
        foreach (var (pattern, label) in PlaceholderPatterns)
            if (pattern.IsMatch(f.Content ?? ""))
                errors.Add($"placeholder/stub refused ({label}) in {f.Path.Trim()}: " +
                           "implement the behavior the acceptance checks require");
        return errors;
    }

    /// Nearest ancestor directory containing a .csproj — the project SDK
    /// globbing assigns this file to, and the target the verifier builds.
    public static (string Dir, string Csproj)? OwningProject(
        string sandbox, string[] segments)
    {
        for (var depth = segments.Length - 1; depth >= 0; depth--)
        {
            var dirRel = depth == 0 ? "" : string.Join("/", segments[..depth]);
            var dir = depth == 0 ? sandbox : Path.Combine(sandbox, dirRel);
            if (!Directory.Exists(dir)) continue;
            var csproj = Directory.EnumerateFiles(dir, "*.csproj")
                .OrderBy(x => x).FirstOrDefault();
            if (csproj is not null)
                return (dirRel, (dirRel.Length == 0 ? "" : dirRel + "/") +
                                 Path.GetFileName(csproj));
        }
        return null;
    }

    public static bool ProjectDirInScope(string dirRel,
        TicketWorkOrder? ticket, string norm)
    {
        if (dirRel.Length == 0) return true; // root project (eval/temp repos)
        if (dirRel.Equals("src", StringComparison.OrdinalIgnoreCase) ||
            dirRel.StartsWith("src/", StringComparison.OrdinalIgnoreCase))
            return true;
        return ticket is not null && TicketExplicitlyTargets(ticket, norm);
    }

    /// Does the owning project actually compile this file? Compile Remove
    /// entries and EnableDefaultCompileItems=false can silently exclude it.
    public static bool ProjectIncludesFile(string sandbox,
        (string Dir, string Csproj) owner, string[] segments)
    {
        var csprojPath = Path.Combine(sandbox, owner.Csproj);
        if (!File.Exists(csprojPath)) return false;
        var text = File.ReadAllText(csprojPath);
        var file = segments[^1];
        var relToProject = owner.Dir.Length == 0
            ? string.Join("/", segments)
            : string.Join("/", segments[(owner.Dir.Split('/').Length)..]);
        foreach (Match m in Regex.Matches(text,
                     @"<Compile\s+Remove\s*=\s*""([^""]+)""",
                     RegexOptions.IgnoreCase))
        {
            var remove = m.Groups[1].Value.Replace('\\', '/');
            if (remove.Equals(relToProject, StringComparison.OrdinalIgnoreCase) ||
                remove.Equals(file, StringComparison.OrdinalIgnoreCase) ||
                (remove.EndsWith("/**/*.cs", StringComparison.OrdinalIgnoreCase) &&
                 relToProject.StartsWith(remove[..^7],
                     StringComparison.OrdinalIgnoreCase)))
                return false;
        }
        if (Regex.IsMatch(text,
                @"<EnableDefaultCompileItems>\s*false\s*</EnableDefaultCompileItems>",
                RegexOptions.IgnoreCase))
        {
            return Regex.Matches(text,
                    @"<Compile\s+Include\s*=\s*""([^""]+)""",
                    RegexOptions.IgnoreCase)
                .Any(m => m.Groups[1].Value.Replace('\\', '/')
                    .Equals(relToProject, StringComparison.OrdinalIgnoreCase));
        }
        return true;
    }

    /// Test-file shape: *Test.cs / *Tests.cs. Tests are the
    /// test-generation station's job, with its own project and packages;
    /// implement proposing them inside a non-test project only produces
    /// uncompilable Moq/Xunit references.
    public static bool IsTestFileName(string norm)
    {
        var file = norm.Split('/')[^1];
        return file.EndsWith("Tests.cs", StringComparison.OrdinalIgnoreCase) ||
               file.EndsWith("Test.cs", StringComparison.OrdinalIgnoreCase);
    }

    /// Does this project legitimately host tests (test SDK / framework
    /// package referenced, or a *Test* project name)?
    public static bool IsTestProject(string sandbox, string csprojRel)
    {
        var name = Path.GetFileNameWithoutExtension(csprojRel);
        if (name.Contains("Test", StringComparison.OrdinalIgnoreCase)) return true;
        var path = Path.Combine(sandbox, csprojRel);
        if (!File.Exists(path)) return false;
        var text = File.ReadAllText(path);
        return text.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("xunit", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("nunit", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("MSTest", StringComparison.OrdinalIgnoreCase);
    }

    // Known external-package namespace roots. A using under one of these
    // compiles only when the owning project references the package;
    // implement may not add packages (csproj edits are refused), so an
    // unreferenced one is a guaranteed build failure named pre-write.
    private static readonly string[] ExternalNamespaceRoots =
    [
        "Moq", "Xunit", "NUnit", "FluentAssertions", "Newtonsoft",
        "Serilog", "AutoMapper", "MediatR", "Polly", "RestSharp",
        "Dapper", "StackExchange", "MongoDB", "Npgsql", "MySqlConnector",
        "Confluent", "MassTransit", "Hangfire", "Quartz", "Bogus",
        "Shouldly", "NSubstitute", "FakeItEasy", "Castle", "Grpc",
        "Google", "Amazon", "Azure", "OpenAI", "Anthropic",
    ];

    /// BCL-only scope, sandbox-aware: every using directive must be
    /// System.* (BCL), a namespace already declared in the owning
    /// project's existing sources, or backed by a PackageReference /
    /// FrameworkReference in the owning csproj. Anything else — Moq,
    /// Xunit, Newtonsoft, ... — is refused with repair feedback to
    /// implement the component only, BCL only. Fully-qualified external
    /// type names without a using are still caught by the build, whose
    /// compiler errors now print in evidence.
    public static List<string> ExternalPackageViolations(
        ImplementFile f, string sandbox, (string Dir, string Csproj)? owner)
    {
        var errors = new List<string>();
        if (!f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            return errors;
        var norm = f.Path.Trim().Replace('\\', '/');
        var references = new List<string>();
        if (owner is not null)
        {
            var csprojPath = Path.Combine(sandbox, owner.Value.Csproj);
            if (File.Exists(csprojPath))
                foreach (Match m in Regex.Matches(File.ReadAllText(csprojPath),
                             @"<(?:PackageReference|FrameworkReference)\s+Include\s*=\s*""([^""]+)""",
                             RegexOptions.IgnoreCase))
                    references.Add(m.Groups[1].Value);
        }
        var declared = DeclaredNamespaces(sandbox, owner?.Dir ?? "");
        foreach (Match m in Regex.Matches(f.Content ?? "",
                     @"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:\w+\s*=\s*)?([\w\.]+)\s*;",
                     RegexOptions.Multiline))
        {
            var ns = m.Groups[1].Value;
            var root = ns.Split('.')[0];
            if (root.Equals("System", StringComparison.OrdinalIgnoreCase)) continue;
            if (declared.Any(d => ns.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                    ns.StartsWith(d + ".", StringComparison.OrdinalIgnoreCase) ||
                    d.StartsWith(ns + ".", StringComparison.OrdinalIgnoreCase)))
                continue;
            var referenced = references.Any(r =>
                r.Contains(root, StringComparison.OrdinalIgnoreCase) ||
                root.Contains(r.Split('.')[0], StringComparison.OrdinalIgnoreCase));
            if (referenced) continue;
            var known = ExternalNamespaceRoots.Contains(root,
                StringComparer.OrdinalIgnoreCase);
            errors.Add(
                $"external package refused: using {ns} in {norm} is " +
                (known ? "not BCL and " : "") +
                "not referenced by the owning project" +
                (owner is null ? "" : $" ({owner.Value.Csproj})") +
                "; implement the component only, BCL only (System.*) — " +
                "no new packages, and tests belong to the test-generation station");
        }
        return errors;
    }

    /// Namespaces already declared by existing sources under the owning
    /// project directory — the project's own code is always in scope.
    private static List<string> DeclaredNamespaces(string sandbox, string dirRel)
    {
        var result = new List<string>();
        var dir = dirRel.Length == 0 ? sandbox : Path.Combine(sandbox, dirRel);
        if (!Directory.Exists(dir)) return result;
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs",
                     SearchOption.AllDirectories).Take(200))
        {
            if (file.Replace('\\', '/').Split('/').Any(s => s is "bin" or "obj"))
                continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(file),
                         @"^\s*namespace\s+([\w\.]+)", RegexOptions.Multiline))
                result.Add(m.Groups[1].Value);
        }
        return result;
    }

    /// Existing in-scope projects, for the model prompt: new code goes
    /// under one of these directories, nowhere else.
    public static List<string> ListInScopeProjects(string root)
    {
        if (!Directory.Exists(root)) return new();
        return Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(p => !p.Split('/').Any(s => s is "bin" or "obj" or ".spindle"))
            .Where(p =>
            {
                var dir = p.Contains('/') ? p[..p.LastIndexOf('/')] : "";
                return ProjectDirInScope(dir, null, p);
            })
            .OrderBy(p => p).ToList();
    }

    /// Repo-context noise filter: golden/eval fixtures taught the model to
    /// write into lab/; they are not context for implementation.
    public static bool IsContextNoise(string relPath)
    {
        var lower = relPath.ToLowerInvariant().Split('/');
        return lower[0] == "lab" ||
               (lower.Length >= 2 && lower[0] == "docs" && lower[1] == "diagrams") ||
               lower[^1].Contains("eval-results") ||
               lower.Any(x => x is "golden" or "golden-tasks" or "fixtures"
                                  or "fixture" or "testdata");
    }

    // Core infrastructure: stations, ticket state, gateway, policy and
    // verifier machinery. A feature ticket never needs to rewrite these;
    // only a ticket explicitly naming the exact path may touch them.
    private static readonly HashSet<string> CoreInfrastructureFiles =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "AgentLoop.cs", "ImplementStation.cs", "ImplementGuards.cs",
            "SpecStation.cs", "TriageStation.cs", "BuildBreakStation.cs",
            "CodeReviewStation.cs", "ReadinessStation.cs", "TicketStore.cs",
            "TicketWorkOrder.cs", "HandoffPacket.cs", "ModelGateway.cs",
            "Policy.cs", "Verifier.cs", "Mcp.cs", "UiServer.cs",
            "HarnessConfig.cs", "StationCatalog.cs", "EntryAssessment.cs",
            "WorkQueue.cs", "Memory.cs", "Trace.cs", "RunState.cs",
            "RepositoryProvider.cs", "GitHubIssuesProvider.cs",
            "IntakeImporter.cs", "StorySummary.cs",
        };

    /// Existing-file rewrite guard, run pre-write against sandbox content.
    /// Refuses: core infrastructure edits, full rewrites of files over the
    /// per-file budget, and proposals deleting >30% of existing lines.
    /// The repair instruction is always the same: one new small component
    /// file under the same project.
    public static List<string> RewriteViolations(string norm,
        string existing, string proposed, TicketWorkOrder? ticket)
    {
        var errors = new List<string>();
        if (ticket is not null && TicketExplicitlyTargets(ticket, norm))
            return errors;
        var file = norm.Split('/')[^1];
        var dir = norm.Contains('/') ? norm[..norm.LastIndexOf('/')] : ".";
        var advice = $"create ONE NEW small component file under {dir}/ " +
                     "(named after the component, under 150 lines) instead";
        if (CoreInfrastructureFiles.Contains(file))
            errors.Add($"core infrastructure rewrite refused: {norm} is " +
                       $"harness machinery, not a feature target; {advice} " +
                       "(the ticket must explicitly name this path to override)");
        if (existing.Length > ImplementStation.MaxFileChars)
            errors.Add($"existing large file rewrite refused: {norm} is " +
                       $"{existing.Length} chars > {ImplementStation.MaxFileChars}; " +
                       $"full-file contents truncate the JSON; {advice}");
        var existingLines = existing.Replace("\r\n", "\n").Split('\n')
            .Where(l => l.Trim().Length > 0).ToList();
        if (existingLines.Count >= 20)
        {
            var proposedLines = new HashSet<string>(
                proposed.Replace("\r\n", "\n").Split('\n')
                    .Select(l => l.Trim()).Where(l => l.Length > 0));
            var deleted = existingLines.Count(l => !proposedLines.Contains(l.Trim()));
            if (deleted > existingLines.Count * 0.30)
                errors.Add($"destructive rewrite refused: {norm} deletes " +
                           $"{deleted}/{existingLines.Count} existing lines " +
                           $"(>30%); {advice}");
        }
        return errors;
    }
}
