using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4i — Implement station (catalog: code from approved spec).
// Safety contract, enforced deterministically — never prompt advice alone:
//   - entry only with a plan-approved spec whose hash re-computes from disk
//     and matches the spec handoff packet's approved hash;
//   - the model proposes full file contents schema-constrained; every path
//     is jailed (relative, no .., no .spindle/.git/workflows, no secret
//     files, extension allowlist, file/byte budgets) before anything writes;
//   - writes land ONLY in an isolated sandbox under
//     .spindle/sandboxes/<ticket>/ (git worktree when the workspace is a
//     repo, else a copy excluding .git/bin/obj/node_modules/.spindle).
//     The user's working tree is never edited; no commit/push/merge exists
//     in this station — branch name spindle/<ticket-short> is recorded for
//     the downstream draft-PR step;
//   - deterministic verifier: dotnet build (and dotnet test when a test
//     project exists) inside the sandbox. Build failure feeds compiler
//     errors back to the model for at most MaxIters repair iterations.
//     Station completes only on a green build (+ green tests when present);
//     otherwise it checkpoints Failed with evidence and stays resumable.
//   - output: patch file .spindle/patches/<ticket>.patch, diff stat,
//     changed-files hash, per-acceptance-check evidence, handoff packet to
//     the next station in the ticket plan.
// --no-model produces a labelled scaffold proposal only and never completes
// the station: a template is not an implementation.

public sealed class ImplementFile
{
    public string Path { get; set; } = "";
    public string Content { get; set; } = "";
    public string Rationale { get; set; } = "";
    public List<string> AcceptanceCheckIds { get; set; } = new();
}

public sealed class ImplementCheckEvidence
{
    public string CheckId { get; set; } = "";
    public string Evidence { get; set; } = "";
    public bool Manual { get; set; }
}

public sealed class ImplementProposal
{
    public string Summary { get; set; } = "";
    public List<string> Assumptions { get; set; } = new();
    public List<ImplementFile> Files { get; set; } = new();
    public List<ImplementCheckEvidence> CheckEvidence { get; set; } = new();
}

public sealed class ImplementResult
{
    public string TicketId { get; set; } = "";
    public string Status { get; set; } = ""; // completed|completed-manual-checks|failed|dry-run-plan|already-completed|scaffold-only
    public List<string> BuiltProjects { get; set; } = new();
    public List<string> ManualChecks { get; set; } = new();
    public string SpecHash { get; set; } = "";
    public string SandboxRef { get; set; } = "";
    public string SandboxMode { get; set; } = ""; // git-worktree|copy|none(dry-run)
    public string Branch { get; set; } = "";
    public string PatchRef { get; set; } = "";
    public string ChangedFilesHash { get; set; } = "";
    public List<string> ChangedFiles { get; set; } = new();
    public int Insertions { get; set; }
    public int Deletions { get; set; }
    public bool BuildPassed { get; set; }
    public bool? TestsPassed { get; set; }
    public int Iterations { get; set; }
    public int ModelCalls { get; set; }
    public bool UsedFallback { get; set; }
    public string Model { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
    public List<string> RawTraceRefs { get; set; } = new();
    public List<string> ValidationErrors { get; set; } = new();
    public string BuildOutputTail { get; set; } = "";
    public bool Applied { get; set; }
    public string? NextStation { get; set; }
    public string? HandoffPacketRef { get; set; }
}

public static class ImplementStation
{
    // Small-file proposal budgets (2027-01-01 force run): the model
    // rewrote AgentLoop.cs as one 34-38K-char full-file content, the
    // JSON truncated mid-string, and the surviving patch was +37/-98
    // destructive. Full-file proposals must stay small enough to close
    // the JSON well inside the output cap: at most 3 files, 8000 chars
    // each, 16000 total, 200 lines each. Bigger work is a new small
    // component file, not a rewrite of an existing large file.
    public const int MaxFiles = 3;
    public const int MaxFileChars = 8000;
    public const int MaxTotalChars = 16000;
    public const int MaxFileLines = 200;
    // Implement emits full file contents, so it needs a larger output
    // budget than classification stations (512-2048). 8192 output tokens
    // only fits the 16K context because BuildPrompt is hard-capped below;
    // the 2027-01-01 force run sent ~50K chars of context, leaving no
    // room to finish the JSON (3x unparseable, likely truncation).
    public const int MaxOutputTokens = 8192;
    public const int MaxParseRetries = 2;
    public const int MaxPromptChars = 14000;

    // Proposal allowlist deliberately excludes build/CI definition files
    // (.csproj/.props/.targets/.yml/.yaml): MSBuild Exec targets and
    // pipeline YAML are code execution outside the sandbox, and editing
    // them can also weaken the verifier (Compile Remove, test exclusion).
    // A new component must compile inside an existing project; adding a
    // project is a human-reviewed step, not a model proposal.
    private static readonly string[] AllowedExtensions =
        [".cs", ".json", ".md", ".txt", ".xml"];

    // Wider list only for showing the model what exists in the repo.
    private static readonly string[] RepoContextExtensions =
        [".cs", ".csproj", ".json", ".md", ".txt", ".yml", ".yaml", ".xml"];

    public static string SandboxRefFor(string ticketId) =>
        $".spindle/sandboxes/{ticketId}";
    public static string PatchRefFor(string ticketId) =>
        $".spindle/patches/{ticketId}.patch";
    public static string PacketRefFor(string ticketId) =>
        $".spindle/handoffs/{ticketId}-implement.json";
    public static string BranchFor(string ticketId) =>
        "spindle/" + (ticketId.Length > 24 ? ticketId[^12..] : ticketId);

    /// Path jail. Returns null when the path may be written inside the
    /// sandbox, else the refusal reason. Every escape form is refused:
    /// absolute, drive-letter, UNC, .. segments, harness/VCS/workflow
    /// directories, secret-looking filenames, non-allowlisted extensions.
    public static string? JailViolation(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "empty path";
        var p = path.Trim().Replace('\\', '/');
        if (p.StartsWith('/')) return $"absolute path refused: {path}";
        if (p.Length >= 2 && char.IsLetter(p[0]) && p[1] == ':')
            return $"drive-letter path refused: {path}";
        if (p.StartsWith("//")) return $"UNC path refused: {path}";
        var segments = p.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s == "..")) return $"parent traversal refused: {path}";
        if (segments.Any(s => s == ".")) return $"dot segment refused: {path}";
        var lower = segments.Select(s => s.ToLowerInvariant()).ToArray();
        if (lower.Contains(".spindle")) return $"harness state refused: {path}";
        if (lower.Contains(".git")) return $"VCS internals refused: {path}";
        if (lower.Length >= 2 && lower[0] == ".github" && lower[1] == "workflows")
            return $"workflow files refused (connector/human step): {path}";
        if (lower.Contains("bin") || lower.Contains("obj") || lower.Contains("node_modules"))
            return $"build output directory refused: {path}";
        var file = lower[^1];
        if (file == ".env" || file.StartsWith(".env.") ||
            file.EndsWith(".pem") || file.EndsWith(".key") ||
            file.EndsWith(".pfx") || file.EndsWith(".p12") ||
            file.Contains("credential") || file.Contains("secret") ||
            file == "id_rsa" || file.StartsWith("id_rsa."))
            return $"secret-looking file refused: {path}";
        if (file is "global.json" or "nuget.config" ||
            file.StartsWith("directory.build.") ||
            file.EndsWith(".deps.json") || file.EndsWith(".runtimeconfig.json"))
            return $"build/SDK configuration refused: {path}";
        var ext = Path.GetExtension(file);
        if (!AllowedExtensions.Contains(ext))
            return $"extension not allowlisted ({ext}): {path}";
        return null;
    }

    public static List<string> Validate(ImplementProposal proposal, TicketWorkOrder ticket)
    {
        var errors = new List<string>();
        if (proposal.Summary.Trim().Length < 10) errors.Add("summary missing or too thin");
        if (proposal.Files.Count == 0) errors.Add("no files proposed");
        if (proposal.Files.Count > MaxFiles)
            errors.Add($"too many files: {proposal.Files.Count} > {MaxFiles}; " +
                       "create ONE NEW small component file instead");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var f in proposal.Files)
        {
            var jail = JailViolation(f.Path);
            if (jail is not null) { errors.Add(jail); continue; }
            var scope = ImplementGuards.ScopeViolation(f.Path, ticket);
            if (scope is not null) errors.Add(scope);
            errors.AddRange(ImplementGuards.PlaceholderViolations(f));
            var norm = f.Path.Trim().Replace('\\', '/');
            if (!seen.Add(norm)) errors.Add($"duplicate file path: {norm}");
            var chars = (f.Content ?? "").Length;
            total += chars;
            if (chars == 0) errors.Add($"empty content: {norm}");
            if (chars > MaxFileChars)
                errors.Add($"file too large ({chars} chars > {MaxFileChars}): {norm}; " +
                           "do not rewrite an existing large file — create ONE NEW " +
                           "small component file (e.g. PaymentRetry.cs) under the " +
                           "same project, under 150 lines");
            var lines = (f.Content ?? "").Count(c => c == '\n') + 1;
            if (lines > MaxFileLines)
                errors.Add($"file too long ({lines} lines > {MaxFileLines}): {norm}; " +
                           "keep the new component compact, under 150 lines");
            if (f.Rationale.Trim().Length == 0) f.Rationale = "mapped to acceptance checks";
            foreach (var id in f.AcceptanceCheckIds)
                if (!ticket.AcceptanceChecks.Any(c =>
                        string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)))
                    errors.Add($"unknown acceptance check id {id} on {norm}");
        }
        if (total > MaxTotalChars)
            errors.Add($"total proposal too large: {total} > {MaxTotalChars} chars; " +
                       "create ONE NEW small component file instead");
        foreach (var check in ticket.AcceptanceChecks)
        {
            var mapped = proposal.Files.Any(f => f.AcceptanceCheckIds.Any(id =>
                    string.Equals(id, check.Id, StringComparison.OrdinalIgnoreCase)))
                || proposal.CheckEvidence.Any(e =>
                    string.Equals(e.CheckId, check.Id, StringComparison.OrdinalIgnoreCase));
            // Test/manual checks are not implement's to satisfy: tests
            // belong to test-generation, and this station refuses test
            // files. An unmapped unit-test check (ac-3 in the 2027-01-01
            // gate) stays Manual pending test-generation instead of
            // burning a repair iteration on a mapping it cannot make.
            if (!mapped && !IsTestOrManualCheck(check))
                errors.Add($"acceptance check {check.Id} not mapped to any file/evidence");
        }
        foreach (var e in proposal.CheckEvidence)
        {
            if (!ticket.AcceptanceChecks.Any(c =>
                    string.Equals(c.Id, e.CheckId, StringComparison.OrdinalIgnoreCase)))
                errors.Add($"check evidence for unknown check id {e.CheckId}");
            if (e.Evidence.Trim().Length == 0)
                errors.Add($"check evidence empty for {e.CheckId}");
        }
        return errors;
    }


    /// Checks whose satisfaction is a test suite or manual verification:
    /// implement may map them to the component file, but leaving them
    /// unmapped is honest Manual state for test-generation/verify, not
    /// a validation failure.
    public static bool IsTestOrManualCheck(AcceptanceCheck check)
    {
        var d = check.Description.ToLowerInvariant();
        return d.Contains("unit test") || d.Contains("tests cover") ||
               d.Contains("test coverage") || d.Contains("add tests") ||
               d.Contains("write tests") || d.Contains("manual");
    }

    /// Sandbox-aware validation, run before anything writes:
    /// - a changed .cs file must sit under an existing .csproj ancestor,
    ///   else SDK globbing never compiles it and a green build is vacuous;
    /// - overwriting an existing test/self-test file is verifier tampering
    ///   (new test files are welcome, rewriting the grader is not);
    /// - no existing path component may be a symlink/junction, else the
    ///   lexical jail is bypassed and writes escape the sandbox.
    public static List<string> ValidateAgainstSandbox(
        ImplementProposal proposal, string sandbox, TicketWorkOrder? ticket = null,
        IReadOnlyDictionary<string, string?>? baselineOriginals = null)
    {
        var errors = new List<string>();
        foreach (var f in proposal.Files)
        {
            if (JailViolation(f.Path) is not null) continue; // already reported
            var norm = f.Path.Trim().Replace('\\', '/');
            var segments = norm.Split('/');
            var current = sandbox;
            foreach (var seg in segments)
            {
                current = Path.Combine(current, seg);
                if ((Directory.Exists(current) || File.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    errors.Add($"symlink/junction in path refused: {norm}");
                    break;
                }
            }
            var scope = ImplementGuards.ScopeViolation(norm, ticket);
            if (scope is not null) errors.Add(scope);
            var target = Path.Combine(sandbox, norm);
            // Rewrite guard baseline is the PRISTINE sandbox, not the
            // current one: a file the model created earlier this run
            // (baseline entry null) is its own work to repair — refusing
            // a >30% line deletion against its own broken first draft
            // self-blocks the repair loop (RetryWithJitter.cs, CS0019,
            // 2027-01-01 gate). Baseline files stay protected, compared
            // against their pristine content.
            var createdThisRun = baselineOriginals is not null &&
                baselineOriginals.TryGetValue(norm, out var baseline) &&
                baseline is null;
            if (File.Exists(target) && IsTestLike(norm) && !createdThisRun)
                errors.Add($"overwriting existing test file refused: {norm}");
            if (File.Exists(target) && !createdThisRun)
            {
                var pristine = baselineOriginals is not null &&
                    baselineOriginals.TryGetValue(norm, out var b) && b is not null
                    ? b : File.ReadAllText(target);
                errors.AddRange(ImplementGuards.RewriteViolations(
                    norm, pristine, f.Content ?? "", ticket));
            }
            if (norm.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                // Compilation coverage (2027-01-01 gate): the owning
                // project is what the verifier builds. No owner, an owner
                // outside src/ (lab golden tasks carry their own projects
                // the main build never touches), or an owner excluding
                // the file all make a green build vacuous: reject pre-write.
                var owner = ImplementGuards.OwningProject(sandbox, segments);
                if (owner is null)
                    errors.Add($"code file outside any existing project would " +
                               $"never compile (vacuous build): {norm}; " +
                               "put it under src/<ExistingProject>/");
                else if (!ImplementGuards.ProjectDirInScope(owner.Value.Dir, ticket, norm))
                    errors.Add($"compilation coverage refused: {norm} belongs to " +
                               $"{owner.Value.Csproj}, outside src/; put new code " +
                               "under src/<ExistingProject>/");
                else if (!ImplementGuards.ProjectIncludesFile(sandbox, owner.Value, segments))
                    errors.Add($"compilation coverage refused: {owner.Value.Csproj} " +
                               $"excludes {norm} (Compile Remove / default items " +
                               "off); the file would never compile");
                // BCL-only scope: tests belong to test-generation, and
                // external packages the owner does not reference cannot
                // compile. Both named pre-write with specific repair
                // feedback instead of a burned build iteration.
                if (ImplementGuards.IsTestFileName(norm) &&
                    (owner is null || !ImplementGuards.IsTestProject(sandbox, owner.Value.Csproj)))
                    errors.Add($"test file refused in implement: {norm} — tests " +
                               "are the test-generation station's job; remove " +
                               "the test file and implement the component only, " +
                               "BCL only (acceptance checks stay Manual until " +
                               "test-generation creates real tests)");
                errors.AddRange(ImplementGuards.ExternalPackageViolations(
                    f, sandbox, owner));
            }
        }
        return errors;
    }

    private static bool IsTestLike(string norm)
    {
        var segments = norm.Split('/');
        var file = segments[^1];
        return segments.Any(s => s.Equals("test", StringComparison.OrdinalIgnoreCase) ||
                                 s.Equals("tests", StringComparison.OrdinalIgnoreCase)) ||
               file.Contains("Test", StringComparison.OrdinalIgnoreCase) ||
               file.Contains("SelfTest", StringComparison.OrdinalIgnoreCase);
    }

    // Minimal schema: only summary + files are required. assumptions,
    // rationale and checkEvidence are optional — every required field is
    // output tokens a 4B model must spend before closing the JSON, and
    // truncation mid-object is the dominant parse failure. Deterministic
    // validation still enforces mapping/coverage on what is present.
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
        "You are the Implement station of a software factory. You write code " +
        "from a human-approved spec. Output ONLY the JSON object matching the " +
        "schema: full file contents (not diffs), paths relative to the repo " +
        "root. JSON ONLY: no markdown fences, no prose before or after. " +
        "HARD BUDGETS: at most 3 files, at most 8000 chars per file, " +
        "16000 chars total, under 150 lines per file — oversize proposals " +
        "are refused and truncate the JSON. Prefer ONE NEW small file " +
        "named after the component (e.g. PaymentRetry.cs); keep " +
        "summary/rationale/evidence terse. " +
        "NEVER rewrite an existing large file and never modify " +
        "AgentLoop.cs or other core infrastructure files unless the " +
        "ticket explicitly names that exact path; add a new component " +
        "file under the same project instead. " +
        "Each file mapped to the acceptance check ids it satisfies. " +
        "Never touch .spindle, .git, .github/workflows, secret files, or " +
        "build output. Build/CI definition files (.csproj, .props, " +
        ".targets, YAML) are refused: code must compile inside an " +
        "existing project under src/<ExistingProject>/, under its directory. " +
        "Never write under lab/, docs/diagrams, golden/fixture paths, or " +
        "eval-results files. No TODO/placeholder/stub code: implement the " +
        "behavior fully. Do not overwrite existing test files, and do " +
        "NOT create test files (*Test.cs/*Tests.cs) at all: tests belong " +
        "to the test-generation station; implement the component only. " +
        "BCL ONLY: using directives must be System.* or namespaces the " +
        "existing project already declares/references — no Moq, Xunit, " +
        "NUnit, Newtonsoft or any external package; you cannot add " +
        "packages and unreferenced usings are refused pre-write. " +
        "Prefer the smallest change that satisfies the spec. " +
        "If the component named in the spec does not exist in the repo file " +
        "list, create it as ONE new component file that compiles in the " +
        "existing project, and label that an assumption; acceptance " +
        "checks stay Manual until test-generation. Code must compile " +
        "with implicit usings and nullable enabled.";

    public static async Task<ImplementResult> RunAsync(
        string workspace, string ticketId, IModelGateway? gateway,
        string modelName, bool dryRun, int maxIters, CancellationToken ct,
        bool force = false)
    {
        var started = Stopwatch.StartNew();
        maxIters = Math.Clamp(maxIters, 1, 5);
        var store = new TicketStore(workspace);
        var ticket = store.Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var entry = ticket.Station("implement")
            ?? throw new InvalidOperationException("ticket plan has no implement station");

        // Entry: approved spec, hash verified from disk against the packet.
        var specHash = VerifyApprovedSpec(workspace, ticket);
        var branch = BranchFor(ticketId);
        var sandboxRef = SandboxRefFor(ticketId);
        var result = new ImplementResult
        {
            TicketId = ticketId, SpecHash = specHash, Branch = branch,
            SandboxRef = sandboxRef, PatchRef = PatchRefFor(ticketId),
            Model = gateway is null ? "rule-scaffold" : modelName,
            UsedFallback = gateway is null,
        };

        if (entry.State == StationState.Completed && force && !dryRun)
        {
            // Force rerun (e.g. verifier holes fixed after a vacuous
            // completion): downstream stations built on the old patch are
            // invalidated back to Pending, acceptance checks reset, and
            // the rerun is recorded. Nothing downstream keeps credit for
            // a superseded implementation.
            var invalidated = new List<string>();
            var pastImplement = false;
            foreach (var st in ticket.StationPlan)
            {
                if (st.Station == "implement") { pastImplement = true; continue; }
                if (!pastImplement) continue;
                if (st.State is StationState.Completed or StationState.SkippedVerified
                        or StationState.Running or StationState.Failed)
                {
                    st.State = StationState.Pending;
                    st.HandoffPacketRef = null;
                    st.SkipJustification = null;
                    st.Evidence.Add("invalidated by implement --force rerun");
                    invalidated.Add(st.Station);
                }
            }
            foreach (var check in ticket.AcceptanceChecks)
            {
                check.Status = AcceptanceStatus.Pending;
                check.Evidence = null;
            }
            ticket.RecordDecision("human",
                "implement --force rerun",
                "supersede prior implementation; downstream invalidated: " +
                (invalidated.Count == 0 ? "none" : string.Join(", ", invalidated)));
            entry.State = StationState.Pending;
            entry.HandoffPacketRef = null;
            store.Save(ticket);
            result.Evidence.Add("force rerun: prior implement completion superseded; " +
                "downstream invalidated [" +
                (invalidated.Count == 0 ? "none" : string.Join(", ", invalidated)) +
                "]; acceptance checks reset to Pending");
            entry = ticket.Station("implement")!;
        }

        if (entry.State == StationState.Completed)
        {
            result.Status = "already-completed";
            result.NextStation = ticket.NextStation()?.Station;
            result.HandoffPacketRef = entry.HandoffPacketRef;
            result.Evidence.Add("implement already Completed; verified-not-repeated");
            return result;
        }

        var specMarkdown = File.ReadAllText(
            Path.Combine(workspace, SpecStation.SpecRefFor(ticketId)));
        var repoFiles = ListRepoFiles(workspace);

        if (dryRun)
        {
            result.Status = "dry-run-plan";
            result.SandboxMode = "none(dry-run)";
            result.NextStation = ticket.NextStation()?.Station;
            result.Evidence.AddRange(
            [
                $"plan: verify approved spec hash {specHash[..12]} (done, from disk)",
                $"plan: sandbox {sandboxRef} (git worktree if repo, else copy; working tree untouched)",
                $"plan: branch {branch} recorded; no commit/push/merge in this station",
                $"plan: model {(gateway is null ? "none (scaffold only, cannot complete)" : modelName)} proposes <= {MaxFiles} jailed files, <={MaxFileChars} chars/file, <={MaxTotalChars} chars total",
                $"plan: deterministic dotnet build (+test if test project) in sandbox; repair loop max {maxIters} iterations",
                $"plan: patch -> {PatchRefFor(ticketId)}; checks: {string.Join(", ", ticket.AcceptanceChecks.Select(c => c.Id))}",
                $"repo context: {repoFiles.Count} source files indexed; prompt capped at {MaxPromptChars} chars (project list + relevant names only)",
                $"plan: output cap {MaxOutputTokens} tokens; up to {MaxParseRetries} parse retries do not consume build iterations; raw traces -> .spindle/traces/",
                $"in-scope projects for new code: {string.Join(", ", ImplementGuards.ListInScopeProjects(workspace))}",
                force && entry.State == StationState.Completed
                    ? "plan: --force will supersede the completed implement and invalidate downstream stations"
                    : "plan: scope/compilation-coverage/placeholder guards run pre-write",
            ]);
            return result;
        }

        store.Checkpoint(ticketId, "implement", StationState.Running);
        ticket = store.Load(ticketId)!;

        var sandbox = Path.Combine(workspace, sandboxRef);
        result.SandboxMode = PrepareSandbox(workspace, sandbox);
        result.Evidence.Add($"sandbox {sandboxRef} via {result.SandboxMode}; " +
                            $"branch {branch} recorded, no commit/push/merge");

        if (gateway is null)
        {
            result.Status = "scaffold-only";
            result.Evidence.Add("no model: scaffold proposal only, labelled; " +
                                "a template is not an implementation, station not completed");
            store.Checkpoint(ticketId, "implement", StationState.Failed,
                result.Evidence,
                new BudgetConsumed { WallSeconds = started.Elapsed.TotalSeconds });
            result.NextStation = store.Load(ticketId)!.NextStation()?.Station;
            return result;
        }

        var originals = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? repairFeedback = null;
        ImplementProposal? proposal = null;
        var buildOutput = "";
        var buildPassed = false;
        bool? testsPassed = null;

        // Build/validation iterations are the scarce budget; parse
        // failures get up to MaxParseRetries extra attempts that do not
        // consume them (a truncated JSON object is a transport failure,
        // not a code-quality signal).
        var parseRetriesUsed = 0;
        var attempt = 0;
        for (var iter = 1; iter <= maxIters; iter++)
        {
            result.Iterations = iter;
            ImplementProposal? parsed = null;
            while (parsed is null)
            {
                attempt++;
                var userPrompt = BuildPrompt(ticket, specMarkdown, repoFiles,
                    sandbox, proposal, repairFeedback);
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
                if (TryParseProposal(raw, out parsed, out var parseError))
                    break;
                var head = SanitizeForEvidence(raw[..Math.Min(240, raw.Length)]);
                var tail = SanitizeForEvidence(raw[^Math.Min(240, raw.Length)..]);
                result.Evidence.Add(
                    $"iteration {iter} attempt {attempt}: unparseable proposal " +
                    $"(raw {raw.Length} chars, parse error: {parseError}); " +
                    $"head: {head} | tail: {tail} | raw trace {traceRef}");
                if (parseRetriesUsed >= MaxParseRetries)
                {
                    result.Evidence.Add(
                        $"parse retries exhausted ({MaxParseRetries}); " +
                        "see raw traces under .spindle/traces/");
                    goto LoopDone;
                }
                parseRetriesUsed++;
                repairFeedback =
                    "previous output was not valid proposal JSON. Exact parse error: " +
                    parseError + "\nReply with JSON ONLY (no markdown fences, no prose). " +
                    "Minimal shape: {\"summary\":\"...\",\"files\":[{\"path\":\"src/<Project>/File.cs\"," +
                    "\"content\":\"...\",\"acceptanceCheckIds\":[\"ac-1\"]}]}. " +
                    "Prefer ONE small file and terse text so the JSON closes " +
                    "well inside the output budget. Resubmit the full proposal.";
            }
            proposal = parsed!;
            var errors = Validate(proposal, ticket);
            errors.AddRange(ValidateAgainstSandbox(proposal, sandbox, ticket, originals));
            result.ValidationErrors = errors;
            if (errors.Count > 0)
            {
                repairFeedback = "proposal rejected by deterministic validation:\n- " +
                                 string.Join("\n- ", errors) +
                                 "\nFix every item and resubmit the full proposal as JSON only, preferably one small file.";
                result.Evidence.Add($"iteration {iter}: validation rejected " +
                                    $"({errors.Count} error(s)); nothing written");
                // Error messages, not counts only: the operator (and the
                // next repair) must see exactly what was refused.
                foreach (var error in errors)
                    result.Evidence.Add($"iteration {iter} validation error: {error}");
                continue;
            }

            ApplyProposal(sandbox, proposal, originals);
            var (ok, output, testOk, builtProjects) = await BuildAndTestAsync(sandbox, proposal, ct);
            result.BuiltProjects = builtProjects;
            buildOutput = output;
            buildPassed = ok;
            testsPassed = testOk;
            result.Evidence.Add($"iteration {iter}: build {(ok ? "PASS" : "FAIL")} " +
                $"[{string.Join(", ", builtProjects)}]" +
                (testOk is null ? "; no test project found"
                 : $" ; tests {(testOk.Value ? "PASS" : "FAIL")}"));
            if (!ok || testOk == false)
                // First compiler/test errors in evidence, not a bare FAIL:
                // a Moq/Xunit reference failure must be diagnosable from
                // the CLI output alone.
                foreach (var line in FirstErrorLines(output))
                    result.Evidence.Add($"iteration {iter} build error: {line}");
            if (ok && testOk != false) break;
            repairFeedback =
                "the sandbox build/test failed. Compiler/test output (tail):\n" +
                Tail(output, 3000) +
                "\nFix the code and resubmit the FULL proposal as JSON only " +
                "(all files, complete contents, preferably one small file). " +
                "Do not weaken acceptance checks.";
        }
        LoopDone:

        result.BuildPassed = buildPassed;
        result.TestsPassed = testsPassed;
        result.BuildOutputTail = Tail(buildOutput, 3000);
        result.Applied = proposal is not null && originals.Count > 0;

        if (proposal is not null && originals.Count > 0)
        {
            var (patch, ins, del, changed) = BuildPatch(sandbox, originals);
            result.Insertions = ins; result.Deletions = del;
            result.ChangedFiles = changed;
            result.ChangedFilesHash = SpecStation.HashOf(
                string.Join("\n", changed.Select(c =>
                    c + ":" + SpecStation.HashOf(
                        File.Exists(Path.Combine(sandbox, c))
                            ? File.ReadAllText(Path.Combine(sandbox, c)) : ""))));
            var patchPath = Path.Combine(workspace, PatchRefFor(ticketId));
            Directory.CreateDirectory(Path.GetDirectoryName(patchPath)!);
            File.WriteAllText(patchPath, patch);
            result.Evidence.Add($"patch {PatchRefFor(ticketId)}: {changed.Count} file(s), " +
                                $"+{ins}/-{del}, changed-files hash {result.ChangedFilesHash[..12]}");
            foreach (var a in proposal.Assumptions)
                result.Evidence.Add($"assumption: {a}");
        }

        var budget = new BudgetConsumed
        {
            ModelCalls = result.ModelCalls,
            Tokens = result.ModelCalls * 6000, // estimated; gateway returns text only
            WallSeconds = started.Elapsed.TotalSeconds,
            SandboxMinutes = started.Elapsed.TotalMinutes,
        };

        if (buildPassed && testsPassed != false && proposal is not null)
        {
            // Acceptance evidence: mapped + green build; Pass only when tests
            // actually ran green or evidence is non-manual executable proof,
            // otherwise Manual — build-green alone does not overclaim.
            ticket = store.Load(ticketId)!;
            foreach (var check in ticket.AcceptanceChecks)
            {
                var ev = proposal.CheckEvidence.FirstOrDefault(e =>
                    string.Equals(e.CheckId, check.Id, StringComparison.OrdinalIgnoreCase));
                var mappedFiles = proposal.Files
                    .Where(f => f.AcceptanceCheckIds.Any(id =>
                        string.Equals(id, check.Id, StringComparison.OrdinalIgnoreCase)))
                    .Select(f => f.Path).ToList();
                check.Status = testsPassed == true && ev is { Manual: false } && mappedFiles.Count > 0
                    ? AcceptanceStatus.Pass : AcceptanceStatus.Manual;
                check.Evidence =
                    (IsTestOrManualCheck(check) && mappedFiles.Count == 0
                        ? "implement: Manual pending test-generation; build PASS"
                        : $"implement: files [{string.Join(", ", mappedFiles)}]; build PASS") +
                    (testsPassed == true ? "; tests PASS" : "; no test project — verify at test-generation/verify") +
                    (ev is null ? "" : $"; {ev.Evidence}");
            }
            ticket.RecordDecision($"model:{modelName}",
                $"implement: {proposal.Summary}",
                $"sandbox {result.SandboxMode}, iterations {result.Iterations}, " +
                $"build PASS, patch {PatchRefFor(ticketId)}",
                result.Evidence);
            store.Save(ticket);

            var next = ticket.StationPlan
                .SkipWhile(s => s.Station != "implement").Skip(1)
                .FirstOrDefault()?.Station ?? "verify";
            var packet = new HandoffPacket
            {
                TicketId = ticketId, FromStation = "implement", ToStation = next,
                ArtifactRef = PatchRefFor(ticketId),
                ArtifactHash = result.ChangedFilesHash,
                VerifierResults =
                [
                    new() { Name = "sandbox-build", Passed = true,
                            EvidenceRef = $"dotnet build green in {sandboxRef} after {result.Iterations} iteration(s)" },
                    new() { Name = "sandbox-tests", Passed = testsPassed != false,
                            EvidenceRef = testsPassed is null
                                ? "no test project; acceptance checks Manual pending test-generation"
                                : "dotnet test green in sandbox" },
                    new() { Name = "compilation-coverage", Passed = true,
                            EvidenceRef = "changed .cs owned by built project(s): " +
                                          string.Join(", ", result.BuiltProjects) },
                    new() { Name = "path-jail", Passed = true,
                            EvidenceRef = $"{result.ChangedFiles.Count} changed file(s) inside sandbox; working tree untouched" },
                    new() { Name = "spec-hash", Passed = true,
                            EvidenceRef = $"approved spec hash {specHash[..12]} verified from disk" },
                ],
                AcceptanceChecks = ticket.AcceptanceChecks,
                OpenRisks = proposal.Assumptions,
                Budget = budget,
                TraceId = $"implement-{ticketId}",
                Review = new ReviewState { GateType = "async-notify" },
            };
            var packetPath = Path.Combine(workspace, PacketRefFor(ticketId));
            Directory.CreateDirectory(Path.GetDirectoryName(packetPath)!);
            File.WriteAllText(packetPath,
                JsonSerializer.Serialize(packet, TicketStore.JsonOptions));

            result.ManualChecks = ticket.AcceptanceChecks
                .Where(c => c.Status == AcceptanceStatus.Manual)
                .Select(c => c.Id).ToList();
            // Honest completion: build-green with no test evidence is
            // completed-manual-checks, never plain completed. The checks
            // stay Manual and test-generation must create real tests;
            // scope/placeholder/coverage failures already blocked above.
            result.Status = result.ManualChecks.Count > 0
                ? "completed-manual-checks" : "completed";
            if (result.ManualChecks.Count > 0)
                result.Evidence.Add("acceptance checks Manual (no test evidence): " +
                    string.Join(", ", result.ManualChecks) +
                    "; test-generation must create tests before verify can pass them");
            var updated = store.Checkpoint(ticketId, "implement",
                StationState.Completed, result.Evidence, budget,
                handoffPacketRef: PacketRefFor(ticketId));
            result.NextStation = updated.NextStation()?.Station;
            result.HandoffPacketRef = PacketRefFor(ticketId);
            return result;
        }

        result.Status = "failed";
        result.Evidence.Add("implement failed: build/tests not green within " +
                            $"{maxIters} iteration(s); sandbox + patch kept for inspection " +
                            "until next run, which starts from a pristine sandbox");
        var failed = store.Checkpoint(ticketId, "implement", StationState.Failed,
            result.Evidence, budget);
        result.NextStation = failed.NextStation()?.Station;
        return result;
    }

    /// Entry gate: spec station Completed, packet present, not superseded,
    /// approved hash == packet artifact hash == hash re-computed from disk.
    public static string VerifyApprovedSpec(string workspace, TicketWorkOrder ticket)
    {
        var spec = ticket.Station("spec");
        if (spec is not null && spec.State is not
                (StationState.Completed or StationState.SkippedVerified))
            throw new InvalidOperationException(
                $"implement entry criteria not met: spec is {spec.State}; " +
                "draft + hash-bound plan approval required first");
        var packetPath = Path.Combine(workspace, SpecStation.PacketRefFor(ticket.Id));
        if (!File.Exists(packetPath))
            throw new InvalidOperationException(
                "implement entry criteria not met: no spec handoff packet; run ticket spec + spec-approve first");
        var packet = JsonSerializer.Deserialize<HandoffPacket>(
            File.ReadAllText(packetPath), TicketStore.JsonOptions)
            ?? throw new InvalidOperationException("spec packet unreadable");
        if (packet.Superseded)
            throw new InvalidOperationException(
                "spec packet superseded by send-back; redraft + re-approve before implement");
        var specPath = Path.Combine(workspace, SpecStation.SpecRefFor(ticket.Id));
        if (!File.Exists(specPath))
            throw new InvalidOperationException(
                $"approved spec file missing: {SpecStation.SpecRefFor(ticket.Id)}");
        var hash = SpecStation.HashOf(File.ReadAllText(specPath));
        if (hash != packet.ArtifactHash)
            throw new InvalidOperationException(
                $"spec hash mismatch: file {hash[..12]} != packet {packet.ArtifactHash[..12]}; " +
                "spec edited after approval — redraft + re-approve");
        if (packet.Review.ApprovedHash != hash)
            throw new InvalidOperationException(
                "spec not plan-approved at current hash; run ticket spec-approve first");
        return hash;
    }

    private static List<string> ListRepoFiles(string workspace)
    {
        var skip = new[] { ".git", ".spindle", "bin", "obj", "node_modules" };
        return Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(workspace, f).Replace('\\', '/'))
            .Where(p => !p.Split('/').Any(s => skip.Contains(s)))
            .Where(p => RepoContextExtensions.Contains(Path.GetExtension(p).ToLowerInvariant()))
            .Where(p => !ImplementGuards.IsContextNoise(p))
            .OrderBy(p => p.StartsWith("src/", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p).Take(200).ToList();
    }

    internal static string PrepareSandbox(string workspace, string sandbox)
    {
        if (Directory.Exists(sandbox))
        {
            // Fresh sandbox per run: a kept sandbox makes the prior
            // attempt the patch baseline, so a re-run patch silently
            // omits earlier changes and stale files poison the build.
            // The failed sandbox stays inspectable until the next run;
            // the patch + evidence are the durable record.
            RemoveSandbox(workspace, sandbox);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(sandbox)!);
        var isRepo = Directory.Exists(Path.Combine(workspace, ".git")) ||
                     File.Exists(Path.Combine(workspace, ".git"));
        if (isRepo && TryGitWorktree(workspace, sandbox))
            return "git-worktree";
        CopyTree(workspace, sandbox);
        return "copy";
    }

    private static void RemoveSandbox(string workspace, string sandbox)
    {
        // Only ever delete under <workspace>/.spindle/sandboxes/.
        var allowedRoot = Path.GetFullPath(
            Path.Combine(workspace, ".spindle", "sandboxes")) +
            Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(sandbox);
        if (!full.StartsWith(allowedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"refusing to remove sandbox outside .spindle/sandboxes: {sandbox}");
        if (File.Exists(Path.Combine(sandbox, ".git")))
        {
            try
            {
                var psi = new ProcessStartInfo("git",
                    $"-C \"{workspace}\" worktree remove --force \"{sandbox}\"")
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                using var proc = Process.Start(psi)!;
                proc.WaitForExit(60_000);
            }
            catch { /* fall through to tree removal + prune */ }
        }
        if (Directory.Exists(sandbox)) RemoveTreeNoFollow(sandbox);
        try
        {
            var psi = new ProcessStartInfo("git",
                $"-C \"{workspace}\" worktree prune")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var proc = Process.Start(psi)!;
            proc.WaitForExit(30_000);
        }
        catch { /* not a repo; nothing to prune */ }
    }

    /// Recursive delete that unlinks symlinks/junctions instead of
    /// following them into their target.
    private static void RemoveTreeNoFollow(string dir)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            var attrs = File.GetAttributes(entry);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                if ((attrs & FileAttributes.Directory) != 0)
                    Directory.Delete(entry, recursive: false);
                else File.Delete(entry);
            }
            else if ((attrs & FileAttributes.Directory) != 0)
                RemoveTreeNoFollow(entry);
            else
            {
                File.SetAttributes(entry, FileAttributes.Normal);
                File.Delete(entry);
            }
        }
        Directory.Delete(dir, recursive: false);
    }

    private static bool TryGitWorktree(string workspace, string sandbox)
    {
        try
        {
            var psi = new ProcessStartInfo("git",
                $"-C \"{workspace}\" worktree add --detach \"{sandbox}\" HEAD")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var proc = Process.Start(psi)!;
            if (!proc.WaitForExit(60_000)) { proc.Kill(entireProcessTree: true); return false; }
            return proc.ExitCode == 0 && Directory.Exists(sandbox);
        }
        catch { return false; }
    }

    private static void CopyTree(string src, string dst)
    {
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".git", ".spindle", "bin", "obj", "node_modules" };
        foreach (var dir in Directory.EnumerateDirectories(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, dir);
            if (rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   .Any(s => skip.Contains(s))) continue;
            Directory.CreateDirectory(Path.Combine(dst, rel));
        }
        foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, file);
            if (rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   .Any(s => skip.Contains(s))) continue;
            var info = new FileInfo(file);
            if (info.Length > 5 * 1024 * 1024) continue; // datasets/binaries stay out
            var target = Path.Combine(dst, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static string BuildPrompt(TicketWorkOrder ticket, string specMarkdown,
        List<string> repoFiles, string sandbox, ImplementProposal? prior,
        string? repairFeedback)
    {
        // Hard context budget: 16K-token context must hold system + this
        // prompt + up to MaxOutputTokens of JSON. The pre-fix prompt
        // (spec 8K + 120 filenames + 6 source files up to 6K each)
        // could exceed 50K chars and starve the output into truncation.
        var sb = new StringBuilder();
        sb.AppendLine($"Ticket: {ticket.Goal} (risk {ticket.RiskTier})");
        sb.AppendLine("Acceptance checks:");
        foreach (var c in ticket.AcceptanceChecks)
            sb.AppendLine($"- {c.Id}: {c.Description}");
        sb.AppendLine("Unit-test/manual checks may stay unmapped: they remain " +
                      "Manual pending the test-generation station; do not add test files.");
        if (ticket.Constraints.Count > 0)
            sb.AppendLine("Constraints: " + Truncate(string.Join("; ", ticket.Constraints), 600));
        sb.AppendLine("\nApproved spec:\n" + Truncate(specMarkdown, 4000));
        sb.AppendLine("\nExisting in-scope projects (new code MUST go under " +
                      "one of these directories; lab/golden paths are refused):\n" +
                      string.Join("\n", ImplementGuards.ListInScopeProjects(sandbox)));
        // Relevant names only: src/ sources + project files, capped.
        var names = repoFiles
            .Where(p => p.StartsWith("src/", StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Take(40).ToList();
        sb.AppendLine("\nRelevant repo files:\n" +
                      Truncate(string.Join("\n", names), 2500));
        // At most two small existing sources (project file first), capped
        // in total — enough to match conventions, not a repo dump.
        var shownChars = 0; var shown = 0;
        foreach (var rel in names
                     .OrderBy(p => p.EndsWith(".csproj") ? 0 : 1)
                     .Where(p => p.EndsWith(".cs") || p.EndsWith(".csproj")))
        {
            if (shown >= 2 || shownChars >= 3000) break;
            var path = Path.Combine(sandbox, rel);
            if (!File.Exists(path) || new FileInfo(path).Length > 4000) continue;
            var text = Truncate(File.ReadAllText(path), 3000 - shownChars);
            sb.AppendLine($"\n--- {rel} ---\n" + text);
            shownChars += text.Length; shown++;
        }
        if (prior is not null)
            sb.AppendLine("\nYour previous proposal files: " +
                          string.Join(", ", prior.Files.Select(f => f.Path)));
        if (repairFeedback is not null)
            sb.AppendLine("\nREPAIR FEEDBACK:\n" + Truncate(repairFeedback, 3000));
        sb.AppendLine("\nReturn ONLY the JSON proposal now (no fences, no prose). " +
                          $"Budgets: <={MaxFiles} files, <={MaxFileChars} chars/file, " +
                          $"<={MaxTotalChars} chars total, under 150 lines/file. " +
                          "Create ONE NEW small component file; do not rewrite " +
                          "existing large or core infrastructure files. " +
                          "Component only, BCL only (System.* usings): no test " +
                          "files, no Moq/Xunit/external packages.");
        return Truncate(sb.ToString(), MaxPromptChars);
    }

    /// Tolerant proposal parser: strips markdown fences / surrounding
    /// prose and extracts the outermost balanced JSON object before
    /// deserializing. Schema-constrained decoding should already return
    /// bare JSON; when it does not, recovering the object beats burning
    /// a repair iteration. Truncated JSON still fails — with the exact
    /// error surfaced for evidence and repair feedback.
    public static bool TryParseProposal(string raw,
        out ImplementProposal? proposal, out string error)
    {
        proposal = null; error = "";
        if (string.IsNullOrWhiteSpace(raw)) { error = "empty output"; return false; }
        var candidates = new List<string> { raw.Trim().TrimStart('\uFEFF') };
        var fenced = ExtractFenced(raw);
        if (fenced is not null) candidates.Add(fenced);
        var extracted = ExtractJsonObject(raw);
        if (extracted is not null) candidates.Add(extracted);
        JsonException? last = null;
        foreach (var candidate in candidates.Distinct())
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<ImplementProposal>(candidate,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed is null) continue;
                parsed.Summary ??= "";
                parsed.Assumptions ??= new();
                parsed.Files ??= new();
                parsed.CheckEvidence ??= new();
                foreach (var f in parsed.Files)
                {
                    f.Path ??= ""; f.Content ??= ""; f.Rationale ??= "";
                    f.AcceptanceCheckIds ??= new();
                }
                proposal = parsed!;
                return true;
            }
            catch (JsonException ex) { last = ex; }
        }
        error = last is null ? "no JSON object found in output"
            : $"{last.Message} (line {last.LineNumber}, byte {last.BytePositionInLine})";
        return false;
    }

    private static string? ExtractFenced(string raw)
    {
        var start = raw.IndexOf("```", StringComparison.Ordinal);
        if (start < 0) return null;
        var bodyStart = raw.IndexOf('\n', start);
        if (bodyStart < 0) return null;
        var end = raw.IndexOf("```", bodyStart, StringComparison.Ordinal);
        return end < 0 ? raw[(bodyStart + 1)..] : raw[(bodyStart + 1)..end];
    }

    /// Outermost balanced {...} respecting JSON strings/escapes.
    /// Returns null when braces never balance (truncated output).
    private static string? ExtractJsonObject(string raw)
    {
        var start = raw.IndexOf('{');
        if (start < 0) return null;
        var depth = 0; var inString = false; var escaped = false;
        for (var i = start; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (ch == '\\') escaped = true;
                else if (ch == '"') inString = false;
                continue;
            }
            if (ch == '"') inString = true;
            else if (ch == '{') depth++;
            else if (ch == '}' && --depth == 0)
                return raw[start..(i + 1)];
        }
        return null;
    }

    /// Raw-output diagnostics: every model attempt is traced under
    /// .spindle/traces/ (sanitized, truncated) so an unparseable run is
    /// diagnosable after the fact instead of a bare evidence line.
    private static string WriteRawTrace(string workspace, string ticketId,
        int iter, int attempt, string raw, int promptChars)
    {
        var refPath = $".spindle/traces/{ticketId}-implement-iter{iter}-attempt{attempt}.json";
        var full = Path.Combine(workspace, refPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var payload = new
        {
            ticketId, station = "implement", iteration = iter, attempt,
            promptChars, maxOutputTokens = MaxOutputTokens,
            rawLength = raw.Length,
            rawHead = SanitizeForEvidence(raw[..Math.Min(1000, raw.Length)]),
            rawTail = SanitizeForEvidence(raw[^Math.Min(1000, raw.Length)..]),
            rawSanitizedTruncated = SanitizeForEvidence(Truncate(raw, 20000)),
        };
        File.WriteAllText(full,
            JsonSerializer.Serialize(payload, TicketStore.JsonOptions));
        return refPath;
    }

    /// Single-line, secret-redacted snippet safe for evidence/traces.
    public static string SanitizeForEvidence(string text)
    {
        var oneLine = text.Replace("\r", " ").Replace("\n", " ");
        foreach (var marker in new[] { "token", "password", "secret", "api_key", "apikey" })
        {
            var idx = 0;
            while ((idx = oneLine.IndexOf(marker, idx,
                       StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var end = Math.Min(oneLine.Length, idx + marker.Length + 40);
                oneLine = oneLine[..idx] + marker + "=[redacted]" + oneLine[end..];
                idx += marker.Length + 11;
            }
        }
        return oneLine.Length <= 600 ? oneLine : oneLine[..600] + "…";
    }

    internal static void ApplyProposal(string sandbox, ImplementProposal proposal,
        Dictionary<string, string?> originals)
    {
        // Reconcile: files applied by an earlier repair iteration but
        // dropped from this proposal are restored/removed, so sandbox
        // state always equals the current proposal — a dropped broken
        // file cannot keep failing the build, and a dropped helper
        // cannot make a green build the patch cannot reproduce.
        var wanted = proposal.Files
            .Select(f => f.Path.Trim().Replace('\\', '/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, original) in originals)
        {
            if (wanted.Contains(rel)) continue;
            var stale = Path.Combine(sandbox, rel);
            if (original is null)
            {
                if (File.Exists(stale)) File.Delete(stale);
            }
            else File.WriteAllText(stale, original);
        }
        foreach (var f in proposal.Files)
        {
            var norm = f.Path.Trim().Replace('\\', '/');
            var target = Path.GetFullPath(Path.Combine(sandbox, norm));
            var root = Path.GetFullPath(sandbox) + Path.DirectorySeparatorChar;
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"jail escape at apply: {f.Path}");
            if (!originals.ContainsKey(norm))
                originals[norm] = File.Exists(target) ? File.ReadAllText(target) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, f.Content);
        }
    }

    private static async Task<(bool BuildOk, string Output, bool? TestsOk,
        List<string> BuiltProjects)> BuildAndTestAsync(
        string sandbox, ImplementProposal proposal, CancellationToken ct)
    {
        // Build every project that owns a changed .cs file, specifically —
        // building some other project green proves nothing about the patch.
        var owners = proposal.Files
            .Select(f => f.Path.Trim().Replace('\\', '/'))
            .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(p => ImplementGuards.OwningProject(sandbox, p.Split('/')))
            .Where(o => o is not null).Select(o => o!.Value.Csproj)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var targets = owners.Count > 0 ? owners
            : FindBuildTarget(sandbox) is { } fallback
                ? new List<string> { Path.GetRelativePath(sandbox, fallback).Replace('\\', '/') }
                : new List<string>();
        if (targets.Count == 0)
            return (false, "no .sln/.csproj found in sandbox; nothing to build",
                    null, targets);
        var output = "";
        foreach (var target in targets)
        {
            var (ok, buildOutput) = await RunDotnetAsync(
                $"build \"{Path.Combine(sandbox, target)}\" --nologo -v q",
                sandbox, ct);
            output += $"[{target}]\n" + buildOutput + "\n";
            if (!ok) return (false, output, null, targets);
        }
        var testProject = FindTestProject(sandbox);
        if (testProject is null) return (true, output, null, targets);
        var (testOk, testOutput) = await RunDotnetAsync(
            $"test \"{testProject}\" --nologo -v q", sandbox, ct);
        return (true, output + "\n" + testOutput, testOk, targets);
    }

    private static string? FindBuildTarget(string sandbox)
    {
        var sln = Directory.EnumerateFiles(sandbox, "*.sln", SearchOption.AllDirectories)
            .Where(p => !IsBuildOutput(p)).OrderBy(p => p.Length).FirstOrDefault();
        if (sln is not null) return sln;
        var projects = Directory.EnumerateFiles(sandbox, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !IsBuildOutput(p)).ToList();
        return projects.FirstOrDefault(p =>
                   File.ReadAllText(p).Contains("<OutputType>Exe</OutputType>"))
               ?? projects.OrderBy(p => p.Length).FirstOrDefault();
    }

    private static string? FindTestProject(string sandbox) =>
        Directory.EnumerateFiles(sandbox, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !IsBuildOutput(p))
            .FirstOrDefault(p =>
            {
                var name = Path.GetFileNameWithoutExtension(p);
                var text = File.ReadAllText(p);
                return name.Contains("Test", StringComparison.OrdinalIgnoreCase) ||
                       text.Contains("xunit", StringComparison.OrdinalIgnoreCase) ||
                       text.Contains("nunit", StringComparison.OrdinalIgnoreCase) ||
                       text.Contains("MSTest", StringComparison.OrdinalIgnoreCase) ||
                       text.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase);
            });

    // Note: sandbox itself lives under .spindle/, so only bin/obj segments
    // mark build output here — excluding .spindle would exclude everything.
    private static bool IsBuildOutput(string path) =>
        path.Replace('\\', '/').Split('/').Any(s => s is "bin" or "obj");

    internal static async Task<(bool Ok, string Output)> RunDotnetAsync(
        string arguments, string workingDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false,
        };
        Process proc;
        try { proc = Process.Start(psi)!; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception
                                       or InvalidOperationException)
        {
            return (false, $"dotnet not runnable: {ex.Message}");
        }
        using var procScope = proc;
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try { await proc.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
            return (false, "dotnet timed out after 5 minutes; process tree killed");
        }
        return (proc.ExitCode == 0, await stdoutTask + await stderrTask);
    }

    /// Unified patch vs first-seen originals. Line diff via LCS, capped —
    /// proposals are byte-budgeted so this stays small.
    internal static (string Patch, int Ins, int Del, List<string> Changed)
        BuildPatch(string sandbox, Dictionary<string, string?> originals)
    {
        var sb = new StringBuilder();
        var ins = 0; var del = 0;
        var changed = new List<string>();
        foreach (var (rel, original) in originals.OrderBy(kv => kv.Key))
        {
            var currentPath = Path.Combine(sandbox, rel);
            // Reconciled-away new file: no longer in sandbox, not in patch.
            if (!File.Exists(currentPath) && original is null) continue;
            var current = File.Exists(currentPath)
                ? File.ReadAllText(currentPath) : "";
            if (original == current) continue;
            changed.Add(rel);
            sb.AppendLine($"diff --git a/{rel} b/{rel}");
            if (original is null) sb.AppendLine("new file mode 100644");
            sb.AppendLine(original is null ? "--- /dev/null" : $"--- a/{rel}");
            sb.AppendLine($"+++ b/{rel}");
            var oldLines = SplitLines(original ?? "");
            var newLines = SplitLines(current);
            // Single whole-file hunk with real counts, so the patch is
            // git-applyable, not just human-readable.
            sb.AppendLine($"@@ -{(oldLines.Length == 0 ? 0 : 1)},{oldLines.Length} " +
                          $"+{(newLines.Length == 0 ? 0 : 1)},{newLines.Length} @@");
            foreach (var (tag, line) in DiffLines(oldLines, newLines))
            {
                sb.AppendLine(tag + line);
                if (tag == '+') ins++;
                if (tag == '-') del++;
            }
        }
        return (sb.ToString(), ins, del, changed);
    }

    private static string[] SplitLines(string text)
    {
        if (text.Length == 0) return [];
        var lines = text.Replace("\r\n", "\n").Split('\n');
        // Trailing newline terminates the last line; it is not an extra
        // empty line (hunk counts must match what git apply expects).
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    private static IEnumerable<(char Tag, string Line)> DiffLines(
        string[] oldLines, string[] newLines)
    {
        var n = oldLines.Length; var m = newLines.Length;
        if ((long)n * m > 4_000_000)
        {
            foreach (var l in oldLines) yield return ('-', l);
            foreach (var l in newLines) yield return ('+', l);
            yield break;
        }
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = oldLines[i] == newLines[j]
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (oldLines[x] == newLines[y]) { yield return (' ', oldLines[x]); x++; y++; }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) { yield return ('-', oldLines[x]); x++; }
            else { yield return ('+', newLines[y]); y++; }
        }
        while (x < n) yield return ('-', oldLines[x++]);
        while (y < m) yield return ('+', newLines[y++]);
    }

    /// First compiler/test error lines from dotnet output, deduped and
    /// capped — evidence shows the actual failure (e.g. CS0246 Moq not
    /// found), not just build FAIL.
    public static List<string> FirstErrorLines(string output, int max = 8)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var errors = lines.Where(l =>
                l.Contains(": error", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("error CS", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("error MSB", StringComparison.OrdinalIgnoreCase) ||
                l.StartsWith("Failed ", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("FAIL]", StringComparison.OrdinalIgnoreCase))
            .Select(l => SanitizeForEvidence(Truncate(l, 300)))
            .Distinct().Take(max).ToList();
        if (errors.Count > 0) return errors;
        return lines.TakeLast(3)
            .Select(l => SanitizeForEvidence(Truncate(l, 300))).ToList();
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "\n…[truncated]";
    private static string Tail(string text, int max) =>
        text.Length <= max ? text : "…[tail]\n" + text[^max..];
}
