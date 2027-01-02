using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SpindleHarness.Core;

// Phase 4j — Test Generation station (catalog: tests from acceptance
// checks; verifier: tests compile, pass, and fail on mutated code).
// Safety contract, enforced deterministically — never prompt advice alone:
//   - entry only with implement Completed, its handoff packet present and
//     not superseded, and the implement patch re-applied in a FRESH
//     pristine sandbox whose changed-files hash re-computes to the packet
//     hash (tests grade the exact implementation that was approved);
//   - the test harness scaffold (plain-assert console self-check project
//     under tests/SpindleHarness.SelfChecks/) is station-generated from a
//     template: the model cannot propose or edit the csproj, Program.cs
//     runner, or Check.cs assertions — it proposes *Checks.cs files only,
//     BCL-only, jailed to the scaffold directory, small-file budgets;
//   - deterministic guards pre-write: tautology assertions refused, every
//     acceptance check mapped, >=2 assertions and >=1 negative/boundary
//     assertion per check, component type must be referenced, no
//     Process/File/Http/Environment/Reflection escape hatches;
//   - verifier: dotnet run the self-checks in the sandbox; compiler/test
//     failures feed back for at most MaxIters repair iterations; then a
//     mutation-sanity run flips one comparison operator in the component
//     and re-runs — a surviving mutant is named evidence/open risk and
//     earns a repair iteration when budget remains;
//   - acceptance checks become Pass only when mapped tests actually ran
//     green; otherwise they stay Manual/Failed, honestly. Working tree
//     never edited; output is a separate test patch + handoff packet.
// --no-model produces a labelled scaffold only and never completes.
// Honest limit (same as implement): the sandbox is directory isolation;
// dotnet run executes model-written check code as the user.

public sealed class TestGenResult
{
    public string TicketId { get; set; } = "";
    public string Status { get; set; } = ""; // completed|failed|dry-run-plan|already-completed|scaffold-only
    public string SandboxRef { get; set; } = "";
    public string SandboxMode { get; set; } = "";
    public string ImplementPatchRef { get; set; } = "";
    public string TestPatchRef { get; set; } = "";
    public string ChangedFilesHash { get; set; } = "";
    public List<string> ChangedFiles { get; set; } = new();
    public List<string> ComponentFiles { get; set; } = new();
    public List<string> PassedChecks { get; set; } = new();
    public List<string> ManualChecks { get; set; } = new();
    public int Assertions { get; set; }
    public int TestMethods { get; set; }
    public string Mutation { get; set; } = ""; // killed|survived|not-applicable|not-run
    public int Insertions { get; set; }
    public int Deletions { get; set; }
    public int Iterations { get; set; }
    public int ModelCalls { get; set; }
    public bool UsedFallback { get; set; }
    public string Model { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
    public List<string> RawTraceRefs { get; set; } = new();
    public List<string> ValidationErrors { get; set; } = new();
    public bool Applied { get; set; }
    public string? NextStation { get; set; }
    public string? HandoffPacketRef { get; set; }
}

public static class TestGenStation
{
    public const int MaxFiles = 3;
    public const int MaxFileChars = 8000;
    public const int MaxTotalChars = 16000;
    public const int MaxFileLines = 200;
    public const int MaxOutputTokens = 8192;
    public const int MaxParseRetries = 2;
    public const int MaxPromptChars = 14000;
    public const string ScaffoldDir = "tests/SpindleHarness.SelfChecks";

    public static string SandboxRefFor(string ticketId) =>
        $".spindle/sandboxes/{ticketId}-testgen";
    public static string TestPatchRefFor(string ticketId) =>
        $".spindle/patches/{ticketId}-tests.patch";
    public static string PacketRefFor(string ticketId) =>
        $".spindle/handoffs/{ticketId}-test-generation.json";

    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {"type":"object","additionalProperties":false,
         "required":["summary","files"],
         "properties":{
          "summary":{"type":"string"},
          "assumptions":{"type":"array","items":{"type":"string"}},
          "files":{"type":"array","items":{"type":"object","additionalProperties":false,
            "required":["path","content","acceptanceCheckIds"],
            "properties":{"path":{"type":"string"},"content":{"type":"string"},
             "rationale":{"type":"string"},
             "acceptanceCheckIds":{"type":"array","items":{"type":"string"}}}}},
          "checkEvidence":{"type":"array","items":{"type":"object","additionalProperties":false,
            "required":["checkId","evidence","manual"],
            "properties":{"checkId":{"type":"string"},"evidence":{"type":"string"},
             "manual":{"type":"boolean"}}}}}}
        """).RootElement.Clone();

    private const string SystemPrompt =
        "You are the Test Generation station of a software factory. You write " +
        "plain-assert self-checks for an already-implemented component. " +
        "Output ONLY the JSON object matching the schema: full file contents, " +
        "no markdown fences, no prose. HARD BUDGETS: at most 3 files, at most " +
        "8000 chars per file, 16000 total, under 150 lines per file. " +
        "Files MUST be named tests/SpindleHarness.SelfChecks/<Component>Checks.cs " +
        "and nothing else: the csproj, Program.cs runner and Check.cs are " +
        "station-generated and refused if proposed. Each file: namespace " +
        "SpindleHarness.SelfChecks; using System; plus the component namespace; " +
        "public static class <Component>Checks with public static void " +
        "Check_<Name>() methods (no parameters). Assert with Check.That(bool, " +
        "\"message\"), Check.Equal(expected, actual, \"message\") and " +
        "Check.Throws<TException>(() => ..., \"message\") only — no xUnit, " +
        "NUnit, Moq or any external package, BCL only. Every acceptance check " +
        "must be mapped in acceptanceCheckIds, with at least two assertions " +
        "and at least one negative or boundary assertion per check (false " +
        "case, boundary value, or Throws). Tautologies like Check.That(true) " +
        "are refused. Reference the real component type and test its actual " +
        "behavior from the code shown; never re-implement the component in " +
        "the checks. No File, Directory, Process, HttpClient, Environment " +
        "or Reflection. Deterministic only: no Random without a fixed seed, " +
        "no sleeps, no clock dependence. Code must compile with implicit " +
        "usings and nullable enabled.";

    /// Deterministic proposal validation. Component types/namespaces come
    /// from the implement patch, so checks must exercise the real code.
    public static List<string> Validate(ImplementProposal proposal,
        TicketWorkOrder ticket, IReadOnlyList<string> componentTypes,
        IReadOnlyList<string> componentNamespaces)
    {
        var errors = new List<string>();
        if (proposal.Summary.Trim().Length < 10) errors.Add("summary missing or too thin");
        if (proposal.Files.Count == 0) errors.Add("no files proposed");
        if (proposal.Files.Count > MaxFiles)
            errors.Add($"too many files: {proposal.Files.Count} > {MaxFiles}; " +
                       "one small *Checks.cs file is preferred");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var f in proposal.Files)
        {
            var norm = (f.Path ?? "").Trim().Replace('\\', '/');
            var jail = ImplementStation.JailViolation(norm);
            if (jail is not null) { errors.Add(jail); continue; }
            if (!norm.StartsWith(ScaffoldDir + "/", StringComparison.OrdinalIgnoreCase) ||
                norm.Split('/').Length != 3 ||
                !norm.EndsWith("Checks.cs", StringComparison.OrdinalIgnoreCase))
                errors.Add($"test file refused: {norm} — model files must be " +
                           $"{ScaffoldDir}/<Component>Checks.cs only (csproj, " +
                           "Program.cs and Check.cs are station-generated)");
            if (!seen.Add(norm)) errors.Add($"duplicate file path: {norm}");
            var content = f.Content ?? "";
            total += content.Length;
            if (content.Length == 0) errors.Add($"empty content: {norm}");
            if (content.Length > MaxFileChars)
                errors.Add($"file too large ({content.Length} chars > {MaxFileChars}): {norm}");
            var lines = content.Count(c => c == '\n') + 1;
            if (lines > MaxFileLines)
                errors.Add($"file too long ({lines} lines > {MaxFileLines}): {norm}");
            errors.AddRange(ImplementGuards.PlaceholderViolations(f));
            foreach (Match m in Regex.Matches(content,
                         @"(?m)^\s*using\s+([A-Za-z0-9_.]+)\s*;"))
            {
                var ns = m.Groups[1].Value;
                if (!ns.StartsWith("System", StringComparison.Ordinal) &&
                    !componentNamespaces.Contains(ns, StringComparer.Ordinal) &&
                    ns != "SpindleHarness.SelfChecks")
                    errors.Add($"external using refused: {ns} in {norm} — BCL " +
                               "and the component namespace only, no test frameworks");
            }
            foreach (var banned in new[]
                     { "Process.", "File.", "Directory.", "HttpClient",
                       "Environment.", "Reflection", "Assembly.", "Socket" })
                if (content.Contains(banned, StringComparison.Ordinal))
                    errors.Add($"escape hatch refused: {banned} in {norm}");
            if (!Regex.IsMatch(content, @"class\s+\w+Checks\b"))
                errors.Add($"no *Checks class in {norm}");
            if (!Regex.IsMatch(content, @"public\s+static\s+void\s+Check_\w+\s*\(\s*\)"))
                errors.Add($"no public static void Check_<Name>() method in {norm}");
            if (componentTypes.Count > 0 &&
                !componentTypes.Any(t => Regex.IsMatch(content, $@"\b{Regex.Escape(t)}\b")))
                errors.Add($"checks never reference the component type " +
                           $"({string.Join("/", componentTypes)}): {norm}");
            foreach (var pattern in new[]
                     {
                         @"Check\.That\(\s*true\s*[,)]",
                         @"Check\.That\(\s*1\s*==\s*1\s*[,)]",
                         @"Assert\.True\(\s*true\s*\)",
                         @"Check\.Equal\(\s*(\d+)\s*,\s*\1\s*[,)]",
                     })
                if (Regex.IsMatch(content, pattern))
                    errors.Add($"tautology assertion refused in {norm}: " +
                               "assert real component behavior, including a " +
                               "negative/boundary case");
            foreach (var id in f.AcceptanceCheckIds)
                if (!ticket.AcceptanceChecks.Any(c =>
                        string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)))
                    errors.Add($"unknown acceptance check id {id} on {norm}");
        }
        if (total > MaxTotalChars)
            errors.Add($"total proposal too large: {total} > {MaxTotalChars} chars");
        foreach (var check in ticket.AcceptanceChecks)
        {
            var mapped = proposal.Files.Where(f => f.AcceptanceCheckIds.Any(id =>
                string.Equals(id, check.Id, StringComparison.OrdinalIgnoreCase))).ToList();
            if (mapped.Count == 0)
            {
                errors.Add($"acceptance check {check.Id} not mapped to any " +
                           "checks file; every check needs executable tests here");
                continue;
            }
            var assertions = mapped.Sum(f => CountAssertions(f.Content ?? ""));
            if (assertions < 2)
                errors.Add($"acceptance check {check.Id} has {assertions} " +
                           "assertion(s); at least 2 required");
            if (!mapped.Any(f => HasNegativeOrBoundary(f.Content ?? "")))
                errors.Add($"acceptance check {check.Id} has no negative/boundary " +
                           "assertion (false case, boundary value, or Throws); " +
                           "mutation sanity requires one per check");
        }
        return errors;
    }

    public static int CountAssertions(string content) =>
        Regex.Matches(content, @"Check\.(That|Equal|Throws)\b").Count;

    public static bool HasNegativeOrBoundary(string content) =>
        Regex.IsMatch(content,
            @"==\s*false|!=\s*|Check\.Throws|<=|>=|\b0\b|-1|\bnull\b|IsNull|Empty");

    public static async Task<TestGenResult> RunAsync(
        string workspace, string ticketId, IModelGateway? gateway,
        string modelName, bool dryRun, int maxIters, CancellationToken ct,
        bool force = false)
    {
        var started = Stopwatch.StartNew();
        maxIters = Math.Clamp(maxIters, 1, 5);
        var store = new TicketStore(workspace);
        var ticket = store.Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var entry = ticket.Station("test-generation")
            ?? throw new InvalidOperationException("ticket plan has no test-generation station");
        var (packet, patchFiles) = VerifyImplementEntry(workspace, ticket);
        var componentFiles = patchFiles.Keys
            .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p).ToList();
        var componentTypes = patchFiles
            .Where(kv => kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .SelectMany(kv => Regex.Matches(kv.Value,
                    @"public\s+(?:static\s+|sealed\s+|abstract\s+)?(?:class|struct|record|enum|interface)\s+(\w+)")
                .Select(m => m.Groups[1].Value))
            .Distinct().ToList();
        var componentNamespaces = patchFiles
            .Where(kv => kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .SelectMany(kv => Regex.Matches(kv.Value,
                    @"(?m)^\s*namespace\s+([A-Za-z0-9_.]+)\s*[;{]")
                .Select(m => m.Groups[1].Value))
            .Distinct().ToList();
        var result = new TestGenResult
        {
            TicketId = ticketId,
            SandboxRef = SandboxRefFor(ticketId),
            ImplementPatchRef = ImplementStation.PatchRefFor(ticketId),
            TestPatchRef = TestPatchRefFor(ticketId),
            ComponentFiles = componentFiles,
            Model = gateway is null ? "rule-scaffold" : modelName,
            UsedFallback = gateway is null,
            Mutation = "not-run",
        };

        if (entry.State == StationState.Completed && force && !dryRun)
        {
            var invalidated = new List<string>();
            var past = false;
            foreach (var st in ticket.StationPlan)
            {
                if (st.Station == "test-generation") { past = true; continue; }
                if (!past) continue;
                if (st.State is StationState.Completed or StationState.SkippedVerified
                        or StationState.Running or StationState.Failed)
                {
                    st.State = StationState.Pending;
                    st.HandoffPacketRef = null;
                    st.SkipJustification = null;
                    st.Evidence.Add("invalidated by testgen --force rerun");
                    invalidated.Add(st.Station);
                }
            }
            foreach (var check in ticket.AcceptanceChecks)
            {
                check.Status = AcceptanceStatus.Manual;
                check.Evidence = "testgen --force rerun: checks reset to Manual";
            }
            ticket.RecordDecision("human", "testgen --force rerun",
                "supersede prior tests; downstream invalidated: " +
                (invalidated.Count == 0 ? "none" : string.Join(", ", invalidated)));
            entry.State = StationState.Pending;
            entry.HandoffPacketRef = null;
            store.Save(ticket);
            result.Evidence.Add("force rerun: prior test-generation superseded; " +
                "downstream invalidated [" +
                (invalidated.Count == 0 ? "none" : string.Join(", ", invalidated)) +
                "]; acceptance checks reset to Manual");
            entry = ticket.Station("test-generation")!;
        }

        if (entry.State == StationState.Completed)
        {
            result.Status = "already-completed";
            result.NextStation = ticket.NextStation()?.Station;
            result.HandoffPacketRef = entry.HandoffPacketRef;
            result.Evidence.Add("test-generation already Completed; verified-not-repeated");
            return result;
        }

        if (dryRun)
        {
            result.Status = "dry-run-plan";
            result.SandboxMode = "none(dry-run)";
            result.NextStation = ticket.NextStation()?.Station;
            result.Evidence.AddRange(
            [
                $"plan: implement Completed, packet hash {packet.ArtifactHash[..12]} (verified)",
                $"plan: fresh sandbox {result.SandboxRef}; implement patch re-applied, changed-files hash re-verified",
                $"plan: station scaffold {ScaffoldDir}/ (csproj + Program.cs + Check.cs, model cannot edit)",
                $"plan: model {(gateway is null ? "none (scaffold only, cannot complete)" : modelName)} proposes <= {MaxFiles} *Checks.cs files, BCL only, every check mapped with negative/boundary assertion",
                $"plan: dotnet run self-checks in sandbox; repair loop max {maxIters}; mutation-sanity operator flip",
                $"plan: test patch -> {result.TestPatchRef}; checks: {string.Join(", ", ticket.AcceptanceChecks.Select(c => c.Id))}",
                $"component: {string.Join(", ", componentFiles)} types [{string.Join(", ", componentTypes)}]",
                force && entry.State == StationState.Completed
                    ? "plan: --force will supersede and invalidate downstream"
                    : "plan: tautology/escape-hatch guards run pre-write; working tree untouched",
            ]);
            return result;
        }

        store.Checkpoint(ticketId, "test-generation", StationState.Running);
        ticket = store.Load(ticketId)!;

        var sandbox = Path.Combine(workspace, result.SandboxRef);
        result.SandboxMode = ImplementStation.PrepareSandbox(workspace, sandbox);
        // Re-apply the implement patch onto the pristine sandbox and
        // re-verify the exact changed-files hash from the packet.
        foreach (var (rel, content) in patchFiles)
        {
            var target = Path.Combine(sandbox, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, content);
        }
        var recomputed = ChangedFilesHash(patchFiles);
        if (!SpecStation.ChangedFilesHashMatches(
                patchFiles, packet.ArtifactHash, out var legacyVariant))
            throw new InvalidOperationException(
                $"implement patch hash mismatch: sandbox {recomputed[..12]} != " +
                $"packet {packet.ArtifactHash[..12]}; tests would grade a " +
                "different implementation than the one approved");
        result.Evidence.Add($"sandbox {result.SandboxRef} via {result.SandboxMode}; " +
            $"implement patch re-applied, hash {recomputed[..12]} verified" +
            (legacyVariant
                ? " (packet hash was pre-normalization line-ending variant; " +
                  "content identical)"
                : ""));

        var originals = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        WriteScaffold(sandbox, componentFiles, originals);
        result.Evidence.Add($"scaffold {ScaffoldDir}/ station-generated " +
                            "(csproj references component project; runner discovers Check_* methods)");

        if (gateway is null)
        {
            result.Status = "scaffold-only";
            result.Evidence.Add("no model: scaffold only, labelled; a template " +
                                "is not a test suite, station not completed");
            WriteTestPatch(workspace, sandbox, originals, result);
            store.Checkpoint(ticketId, "test-generation", StationState.Failed,
                result.Evidence,
                new BudgetConsumed { WallSeconds = started.Elapsed.TotalSeconds });
            result.NextStation = store.Load(ticketId)!.NextStation()?.Station;
            return result;
        }

        var specMarkdown = File.Exists(Path.Combine(workspace, SpecStation.SpecRefFor(ticketId)))
            ? File.ReadAllText(Path.Combine(workspace, SpecStation.SpecRefFor(ticketId)))
            : "";
        string? repairFeedback = null;
        ImplementProposal? proposal = null;
        var green = false;
        var runOutput = "";
        var parseRetriesUsed = 0;
        var attempt = 0;
        for (var iter = 1; iter <= maxIters; iter++)
        {
            result.Iterations = iter;
            ImplementProposal? parsed = null;
            while (parsed is null)
            {
                attempt++;
                var userPrompt = BuildPrompt(ticket, specMarkdown, patchFiles,
                    componentTypes, componentNamespaces, repairFeedback);
                string raw;
                try
                {
                    result.ModelCalls++;
                    raw = await gateway.CompleteStructuredAsync(
                        SystemPrompt, userPrompt, Schema, MaxOutputTokens, ct);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    result.Evidence.Add($"model unavailable at iteration {iter}: {ex.Message}");
                    goto LoopDone;
                }
                var traceRef = WriteRawTrace(workspace, ticketId, iter, attempt,
                    raw, userPrompt.Length);
                result.RawTraceRefs.Add(traceRef);
                if (ImplementStation.TryParseProposal(raw, out parsed, out var parseError))
                    break;
                result.Evidence.Add(
                    $"iteration {iter} attempt {attempt}: unparseable proposal " +
                    $"(raw {raw.Length} chars, parse error: {parseError}) | raw trace {traceRef}");
                if (parseRetriesUsed >= MaxParseRetries)
                {
                    result.Evidence.Add($"parse retries exhausted ({MaxParseRetries})");
                    goto LoopDone;
                }
                parseRetriesUsed++;
                repairFeedback =
                    "previous output was not valid proposal JSON. Exact parse error: " +
                    parseError + "\nReply JSON ONLY. Minimal shape: {\"summary\":\"...\"," +
                    "\"files\":[{\"path\":\"tests/SpindleHarness.SelfChecks/<Component>Checks.cs\"," +
                    "\"content\":\"...\",\"acceptanceCheckIds\":[\"ac-1\"]}]}. One small file.";
            }
            proposal = parsed!;
            var errors = Validate(proposal, ticket, componentTypes, componentNamespaces);
            result.ValidationErrors = errors;
            if (errors.Count > 0)
            {
                repairFeedback = "proposal rejected by deterministic validation:\n- " +
                                 string.Join("\n- ", errors) +
                                 "\nFix every item and resubmit the full proposal as JSON only.";
                result.Evidence.Add($"iteration {iter}: validation rejected " +
                                    $"({errors.Count} error(s)); nothing written");
                foreach (var error in errors)
                    result.Evidence.Add($"iteration {iter} validation error: {error}");
                continue;
            }

            // Apply with a model-only originals map: ApplyProposal
            // reconciles away files dropped from the proposal, and the
            // station scaffold must never be reconciled away.
            var modelOriginals = new Dictionary<string, string?>(
                StringComparer.OrdinalIgnoreCase);
            ImplementStation.ApplyProposal(sandbox, proposal, modelOriginals);
            foreach (var (rel, original) in modelOriginals)
                if (!originals.ContainsKey(rel)) originals[rel] = original;
            var (ok, output) = await RunSelfChecksAsync(sandbox, ct);
            runOutput = output;
            result.Evidence.Add($"iteration {iter}: self-checks {(ok ? "PASS" : "FAIL")} " +
                $"[{string.Join("; ", PassFailLines(output))}]");
            if (!ok)
            {
                foreach (var line in ImplementStation.FirstErrorLines(output))
                    result.Evidence.Add($"iteration {iter} error: {line}");
                repairFeedback =
                    "the self-checks failed to compile or pass. Output (tail):\n" +
                    Tail(output, 3000) +
                    "\nFix the checks (not the component) and resubmit the FULL " +
                    "proposal as JSON only. Do not weaken assertions to pass.";
                continue;
            }
            // Mutation sanity: flip one comparison in the component and
            // re-run. Killed = checks actually bite; survived = named
            // evidence and a repair iteration when budget remains.
            var (mutation, mutationEvidence) =
                await RunMutationAsync(sandbox, patchFiles, ct);
            result.Mutation = mutation;
            result.Evidence.Add($"iteration {iter}: mutation {mutation} — {mutationEvidence}");
            if (mutation == "survived" && iter < maxIters)
            {
                repairFeedback =
                    "self-checks pass but a mutated component also passes " +
                    $"({mutationEvidence}). Strengthen boundary/negative " +
                    "assertions so the mutant fails, and resubmit the FULL " +
                    "proposal as JSON only.";
                continue;
            }
            green = true;
            break;
        }
        LoopDone:

        result.Applied = proposal is not null && originals.Count > 0;
        if (proposal is not null)
        {
            result.Assertions = proposal.Files.Sum(f => CountAssertions(f.Content ?? ""));
            result.TestMethods = proposal.Files.Sum(f =>
                Regex.Matches(f.Content ?? "", @"public\s+static\s+void\s+Check_\w+").Count);
        }
        WriteTestPatch(workspace, sandbox, originals, result);
        var budget = new BudgetConsumed
        {
            ModelCalls = result.ModelCalls,
            Tokens = result.ModelCalls * 6000,
            WallSeconds = started.Elapsed.TotalSeconds,
            SandboxMinutes = started.Elapsed.TotalMinutes,
        };

        if (green && proposal is not null)
        {
            ticket = store.Load(ticketId)!;
            foreach (var check in ticket.AcceptanceChecks)
            {
                var mapped = proposal.Files.Where(f => f.AcceptanceCheckIds.Any(id =>
                    string.Equals(id, check.Id, StringComparison.OrdinalIgnoreCase))).ToList();
                check.Status = AcceptanceStatus.Pass;
                check.Evidence =
                    $"test-generation: {mapped.Sum(f => CountAssertions(f.Content ?? ""))} assertions in " +
                    $"[{string.Join(", ", mapped.Select(f => f.Path))}], self-checks PASS, " +
                    $"mutation {result.Mutation}";
            }
            result.PassedChecks = ticket.AcceptanceChecks.Select(c => c.Id).ToList();
            ticket.RecordDecision($"model:{modelName}",
                $"test-generation: {proposal.Summary}",
                $"sandbox {result.SandboxMode}, iterations {result.Iterations}, " +
                $"{result.TestMethods} check methods, {result.Assertions} assertions, " +
                $"mutation {result.Mutation}, test patch {result.TestPatchRef}",
                result.Evidence);
            store.Save(ticket);

            // Build-break-repair entry criteria is a failing build; the
            // implement build passed and self-checks compile green, so it
            // is skipped-verified with that evidence, never invisible.
            var bbr = ticket.Station("build-break-repair");
            if (bbr is { State: StationState.Pending })
            {
                store.Checkpoint(ticketId, "build-break-repair",
                    StationState.SkippedVerified,
                    ["implement build PASS + test-generation self-checks PASS; " +
                     "no build break to repair"],
                    skipJustification: "entry criteria (build fails) not met; " +
                                       "green build evidence from implement packet");
                result.Evidence.Add("build-break-repair skipped-verified: " +
                                    "implement build PASS, no break to repair");
            }

            var next = ticket.StationPlan
                .SkipWhile(s => s.Station != "test-generation").Skip(1)
                .FirstOrDefault()?.Station ?? "verify";
            var packetOut = new HandoffPacket
            {
                TicketId = ticketId, FromStation = "test-generation", ToStation = next,
                ArtifactRef = result.TestPatchRef,
                ArtifactHash = result.ChangedFilesHash,
                VerifierResults =
                [
                    new() { Name = "self-checks", Passed = true,
                            EvidenceRef = $"{result.TestMethods} Check_* methods, {result.Assertions} assertions green in {result.SandboxRef}" },
                    new() { Name = "mutation-sanity", Passed = result.Mutation != "survived",
                            EvidenceRef = $"mutation {result.Mutation}" },
                    new() { Name = "implement-hash", Passed = true,
                            EvidenceRef = $"implement patch hash {packet.ArtifactHash[..12]} re-verified in sandbox" },
                    new() { Name = "path-jail", Passed = true,
                            EvidenceRef = "model files jailed to scaffold *Checks.cs; working tree untouched" },
                ],
                AcceptanceChecks = ticket.AcceptanceChecks,
                OpenRisks = result.Mutation == "survived"
                    ? ["mutation survived: checks may be weak at the mutated boundary"]
                    : proposal.Assumptions,
                Budget = budget,
                TraceId = $"testgen-{ticketId}",
                Review = new ReviewState { GateType = "async-notify" },
            };
            var packetPath = Path.Combine(workspace, PacketRefFor(ticketId));
            Directory.CreateDirectory(Path.GetDirectoryName(packetPath)!);
            File.WriteAllText(packetPath,
                JsonSerializer.Serialize(packetOut, TicketStore.JsonOptions));
            result.Status = "completed";
            var updated = store.Checkpoint(ticketId, "test-generation",
                StationState.Completed, result.Evidence, budget,
                handoffPacketRef: PacketRefFor(ticketId));
            result.NextStation = updated.NextStation()?.Station;
            result.HandoffPacketRef = PacketRefFor(ticketId);
            return result;
        }

        result.Status = "failed";
        result.ManualChecks = ticket.AcceptanceChecks.Select(c => c.Id).ToList();
        result.Evidence.Add("test-generation failed: self-checks not green within " +
                            $"{maxIters} iteration(s); checks stay Manual, sandbox + " +
                            "test patch kept for inspection");
        if (runOutput.Length > 0)
            result.Evidence.Add("last output tail: " +
                ImplementStation.SanitizeForEvidence(Tail(runOutput, 400)));
        var failed = store.Checkpoint(ticketId, "test-generation",
            StationState.Failed, result.Evidence, budget);
        result.NextStation = failed.NextStation()?.Station;
        return result;
    }

    /// Entry gate: implement Completed + packet + patch on disk.
    public static (HandoffPacket Packet, Dictionary<string, string> PatchFiles)
        VerifyImplementEntry(string workspace, TicketWorkOrder ticket)
    {
        var impl = ticket.Station("implement");
        if (impl is not null && impl.State is not
                (StationState.Completed or StationState.SkippedVerified))
            throw new InvalidOperationException(
                $"test-generation entry criteria not met: implement is {impl.State}; " +
                "run ticket implement first");
        var packetPath = Path.Combine(workspace, ImplementStation.PacketRefFor(ticket.Id));
        if (!File.Exists(packetPath))
            throw new InvalidOperationException(
                "test-generation entry criteria not met: no implement handoff packet");
        var packet = JsonSerializer.Deserialize<HandoffPacket>(
            File.ReadAllText(packetPath), TicketStore.JsonOptions)
            ?? throw new InvalidOperationException("implement packet unreadable");
        if (packet.Superseded)
            throw new InvalidOperationException(
                "implement packet superseded; rerun implement before test-generation");
        var patchPath = Path.Combine(workspace, ImplementStation.PatchRefFor(ticket.Id));
        if (!File.Exists(patchPath))
            throw new InvalidOperationException(
                $"implement patch missing: {ImplementStation.PatchRefFor(ticket.Id)}");
        var files = ParsePatch(File.ReadAllText(patchPath));
        if (files.Count == 0)
            throw new InvalidOperationException("implement patch has no files");
        foreach (var rel in files.Keys)
            if (ImplementStation.JailViolation(rel) is { } violation)
                throw new InvalidOperationException(
                    $"implement patch path refused: {violation}");
        return (packet, files);
    }

    /// Reconstruct final file contents from a whole-file-hunk unified
    /// patch (the only shape ImplementStation.BuildPatch emits).
    public static Dictionary<string, string> ParsePatch(string patch)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        var lines = new List<string>();
        void Flush()
        {
            if (current is not null)
                files[current] = string.Join("\n", lines) +
                                 (lines.Count > 0 ? "\n" : "");
            lines = new List<string>();
        }
        foreach (var raw in patch.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.StartsWith("diff --git a/", StringComparison.Ordinal))
            {
                Flush();
                var rest = raw["diff --git a/".Length..];
                var sep = rest.IndexOf(" b/", StringComparison.Ordinal);
                current = sep > 0 ? rest[..sep] : rest;
            }
            else if (current is not null &&
                     (raw.StartsWith('+') && !raw.StartsWith("+++")) ||
                     (current is not null && raw.StartsWith(' ')))
                lines.Add(raw[1..]);
        }
        Flush();
        return files;
    }

    public static string ChangedFilesHash(IReadOnlyDictionary<string, string> files) =>
        SpecStation.ChangedFilesHash(files);

    private static void WriteScaffold(string sandbox,
        List<string> componentFiles,
        Dictionary<string, string?> originals)
    {
        var dir = Path.Combine(sandbox, ScaffoldDir);
        Directory.CreateDirectory(dir);
        var owner = componentFiles
            .Select(p => ImplementGuards.OwningProject(sandbox, p.Split('/')))
            .FirstOrDefault(o => o is not null);
        var componentCsproj = owner?.Csproj
            ?? throw new InvalidOperationException(
                "component file has no owning project in sandbox");
        var relRef = Path.GetRelativePath(dir,
            Path.Combine(sandbox, componentCsproj)).Replace('\\', '/');
        var tfm = "net10.0";
        var csprojText = File.ReadAllText(Path.Combine(sandbox, componentCsproj));
        var m = Regex.Match(csprojText, @"<TargetFramework>([^<]+)</TargetFramework>");
        if (m.Success) tfm = m.Groups[1].Value.Trim();
        // ProjectReference is the normal path (library component, scaffold
        // outside its directory). When the scaffold sits under the
        // component project (root project) SDK globbing would pull the
        // scaffold Program.cs into the component build (CS8802), and an
        // Exe component cannot be referenced cleanly either: then the
        // scaffold compiles the patch component files directly.
        var ownerDir = owner!.Value.Dir;
        var scaffoldUnderOwner = ownerDir.Length == 0 ||
            ScaffoldDir.StartsWith(ownerDir + "/", StringComparison.OrdinalIgnoreCase);
        var isExe = csprojText.Contains("<OutputType>Exe</OutputType>",
            StringComparison.OrdinalIgnoreCase);
        var itemGroup = scaffoldUnderOwner || isExe
            ? "  <ItemGroup>\n" + string.Join("\n", componentFiles.Select(f =>
                $"    <Compile Include=\"{Path.GetRelativePath(dir, Path.Combine(sandbox, f)).Replace('\\', '/')}\" Link=\"{Path.GetFileName(f)}\" />")) +
              "\n  </ItemGroup>"
            : $"  <ItemGroup>\n    <ProjectReference Include=\"{relRef}\" />\n  </ItemGroup>";
        var files = new Dictionary<string, string>
        {
            [$"{ScaffoldDir}/SpindleHarness.SelfChecks.csproj"] = $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>{tfm}</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                    <Nullable>enable</Nullable>
                  </PropertyGroup>
                {itemGroup}
                </Project>
                """ + "\n",
            [$"{ScaffoldDir}/Check.cs"] = """
                namespace SpindleHarness.SelfChecks;

                /// Station-generated plain assertions. The model proposes
                /// *Checks.cs files only; this file is never model-edited.
                public static class Check
                {
                    public static void That(bool condition, string message)
                    {
                        if (!condition)
                            throw new InvalidOperationException("check failed: " + message);
                    }

                    public static void Equal<T>(T expected, T actual, string message)
                    {
                        if (!EqualityComparer<T>.Default.Equals(expected, actual))
                            throw new InvalidOperationException(
                                $"check failed: {message} (expected {expected}, got {actual})");
                    }

                    public static void Throws<TException>(Action action, string message)
                        where TException : Exception
                    {
                        try { action(); }
                        catch (TException) { return; }
                        throw new InvalidOperationException(
                            "check failed (no " + typeof(TException).Name + "): " + message);
                    }
                }
                """ + "\n",
            [$"{ScaffoldDir}/Program.cs"] = """
                using System.Reflection;

                // Station-generated runner: discovers public static void
                // Check_*() methods in *Checks classes, runs each, prints
                // PASS/FAIL per method, exit 1 on any failure or zero checks.
                var methods = Assembly.GetExecutingAssembly().GetTypes()
                    .Where(t => t.Name.EndsWith("Checks") && t.IsClass)
                    .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .Where(m => m.Name.StartsWith("Check_") &&
                                    m.ReturnType == typeof(void) &&
                                    m.GetParameters().Length == 0)
                        .Select(m => (Type: t, Method: m)))
                    .OrderBy(x => x.Type.Name).ThenBy(x => x.Method.Name).ToList();
                var failed = 0;
                foreach (var (type, method) in methods)
                {
                    try
                    {
                        method.Invoke(null, null);
                        Console.WriteLine($"PASS {type.Name}.{method.Name}");
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        var inner = ex.InnerException ?? ex;
                        Console.WriteLine($"FAIL {type.Name}.{method.Name}: {inner.Message}");
                    }
                }
                Console.WriteLine($"SELFCHECKS {(failed == 0 && methods.Count > 0 ? "PASS" : "FAIL")} " +
                                  $"{methods.Count - failed}/{methods.Count}");
                return failed == 0 && methods.Count > 0 ? 0 : 1;
                """ + "\n",
        };
        foreach (var (rel, content) in files)
        {
            var target = Path.Combine(sandbox, rel);
            if (!originals.ContainsKey(rel))
                originals[rel] = File.Exists(target) ? File.ReadAllText(target) : null;
            File.WriteAllText(target, content);
        }
    }

    private static async Task<(bool Ok, string Output)> RunSelfChecksAsync(
        string sandbox, CancellationToken ct)
    {
        var csproj = Path.Combine(sandbox, ScaffoldDir,
            "SpindleHarness.SelfChecks.csproj");
        return await ImplementStation.RunDotnetAsync(
            $"run --project \"{csproj}\" --nologo", sandbox, ct);
    }

    private static List<string> PassFailLines(string output) =>
        output.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("PASS ") || l.StartsWith("FAIL ") ||
                        l.StartsWith("SELFCHECKS"))
            .Take(12).ToList();

    /// One-operator mutation in a component file; checks must fail.
    private static async Task<(string Mutation, string Evidence)> RunMutationAsync(
        string sandbox, Dictionary<string, string> patchFiles, CancellationToken ct)
    {
        (string From, string To)[] mutations =
            [(">=", ">"), ("<=", "<"), ("==", "!="), ("!=", "=="), ("&&", "||")];
        foreach (var rel in patchFiles.Keys
                     .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(p => p))
        {
            var original = patchFiles[rel];
            foreach (var (from, to) in mutations)
            {
                var idx = original.IndexOf(from, StringComparison.Ordinal);
                if (idx < 0) continue;
                var mutated = original[..idx] + to + original[(idx + from.Length)..];
                var target = Path.Combine(sandbox, rel);
                File.WriteAllText(target, mutated);
                try
                {
                    var (ok, _) = await RunSelfChecksAsync(sandbox, ct);
                    return ok
                        ? ("survived", $"{rel}: '{from}' -> '{to}' still passes")
                        : ("killed", $"{rel}: '{from}' -> '{to}' fails checks");
                }
                finally { File.WriteAllText(target, original); }
            }
        }
        return ("not-applicable", "no comparison operator to mutate in component");
    }

    private static void WriteTestPatch(string workspace, string sandbox,
        Dictionary<string, string?> originals, TestGenResult result)
    {
        if (originals.Count == 0) return;
        var (patch, ins, del, changed) =
            ImplementStation.BuildPatch(sandbox, originals);
        result.Insertions = ins; result.Deletions = del;
        result.ChangedFiles = changed;
        result.ChangedFilesHash = SpecStation.ChangedFilesHash(
            changed.ToDictionary(c => c, c =>
                File.Exists(Path.Combine(sandbox, c))
                    ? File.ReadAllText(Path.Combine(sandbox, c)) : ""));
        var patchPath = Path.Combine(workspace, result.TestPatchRef);
        Directory.CreateDirectory(Path.GetDirectoryName(patchPath)!);
        File.WriteAllText(patchPath, patch);
        result.Evidence.Add($"test patch {result.TestPatchRef}: {changed.Count} file(s), " +
                            $"+{ins}/-{del}, changed-files hash {result.ChangedFilesHash[..12]}");
    }

    private static string BuildPrompt(TicketWorkOrder ticket, string specMarkdown,
        Dictionary<string, string> patchFiles, List<string> componentTypes,
        List<string> componentNamespaces, string? repairFeedback)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Ticket: {ticket.Goal} (risk {ticket.RiskTier})");
        sb.AppendLine("Acceptance checks (map EVERY one):");
        foreach (var c in ticket.AcceptanceChecks)
            sb.AppendLine($"- {c.Id}: {c.Description}");
        if (specMarkdown.Length > 0)
            sb.AppendLine("\nApproved spec:\n" + Truncate(specMarkdown, 2500));
        sb.AppendLine("\nComponent under test (already implemented, do not rewrite):");
        foreach (var (rel, content) in patchFiles
                     .Where(kv => kv.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(kv => kv.Key))
            sb.AppendLine($"--- {rel} ---\n" + Truncate(content, 4000));
        sb.AppendLine($"\nComponent types: {string.Join(", ", componentTypes)}; " +
                      $"namespaces: {string.Join(", ", componentNamespaces)}");
        sb.AppendLine("Scaffold contract: namespace SpindleHarness.SelfChecks; " +
                      "public static class <Component>Checks; public static void " +
                      "Check_<Name>() methods; assert via Check.That / Check.Equal / " +
                      "Check.Throws<T>. At least 2 assertions and 1 negative/boundary " +
                      "assertion per acceptance check. Deterministic, BCL only.");
        if (repairFeedback is not null)
            sb.AppendLine("\nREPAIR FEEDBACK:\n" + Truncate(repairFeedback, 3000));
        sb.AppendLine("\nReturn ONLY the JSON proposal now (no fences, no prose). " +
                      $"Budgets: <={MaxFiles} files, <={MaxFileChars} chars/file, " +
                      "one *Checks.cs file preferred.");
        return Truncate(sb.ToString(), MaxPromptChars);
    }

    private static string WriteRawTrace(string workspace, string ticketId,
        int iter, int attempt, string raw, int promptChars)
    {
        var refPath = $".spindle/traces/{ticketId}-testgen-iter{iter}-attempt{attempt}.json";
        var full = Path.Combine(workspace, refPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var payload = new
        {
            ticketId, station = "test-generation", iteration = iter, attempt,
            promptChars, maxOutputTokens = MaxOutputTokens,
            rawLength = raw.Length,
            rawHead = ImplementStation.SanitizeForEvidence(raw[..Math.Min(1000, raw.Length)]),
            rawTail = ImplementStation.SanitizeForEvidence(raw[^Math.Min(1000, raw.Length)..]),
            rawSanitizedTruncated = ImplementStation.SanitizeForEvidence(Truncate(raw, 20000)),
        };
        File.WriteAllText(full,
            JsonSerializer.Serialize(payload, TicketStore.JsonOptions));
        return refPath;
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "\n…[truncated]";
    private static string Tail(string text, int max) =>
        text.Length <= max ? text : "…[tail]\n" + text[^max..];
}
