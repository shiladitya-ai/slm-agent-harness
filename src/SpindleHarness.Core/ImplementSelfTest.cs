using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4i implement self-test + golden eval runner. Self-test uses fake
// model gateways (zero network) against temp workspaces with a real tiny
// dotnet project: sandbox build is the deterministic verifier, so a fake
// patch must actually compile. Covers: approved-spec entry (hash mismatch
// refuses), path jail escapes, dry-run writes nothing, working tree
// untouched, build-fail -> repair loop -> green, no-model scaffold never
// completes, patch + handoff packet written.
// Golden eval (lab/phase4/implement-golden.jsonl): 10 small synthetic
// tasks, each in a fresh temp project with an approved spec; scores
// build-green first-pass vs after-repair. Held out from prompt examples.

public static class ImplementSelfTest
{
    private sealed class FakeGateway(params string[] responses) : IModelGateway
    {
        public int Calls;
        public Task<string> CompleteStructuredAsync(string systemPrompt,
            string userPrompt, JsonElement schema, int maxTokens, CancellationToken ct)
        {
            var r = responses[Math.Min(Calls, responses.Length - 1)];
            Calls++;
            return Task.FromResult(r);
        }
    }

    private const string Csproj = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
        </Project>
        """;

    private static string Proposal(string path, string content) =>
        JsonSerializer.Serialize(new
        {
            summary = "Add retry helper with bounded attempts and jitter",
            assumptions = new[] { "Assumed no existing payment client; new component created" },
            files = new[]
            {
                new
                {
                    path, content,
                    rationale = "Implements bounded retry per approved spec",
                    acceptanceCheckIds = new[] { "ac-1", "ac-2" },
                },
            },
            checkEvidence = new[]
            {
                new { checkId = "ac-1", evidence = "RetryHelper.MaxAttempts=3, jittered delay", manual = true },
                new { checkId = "ac-2", evidence = "IsTransient covers 408/429/5xx only", manual = true },
            },
        });

    private const string GoodCode = """
        namespace Demo;
        public static class RetryHelper
        {
            public const int MaxAttempts = 3;
            public static bool IsTransient(int status) =>
                status == 408 || status == 429 || status >= 500;
            public static TimeSpan DelayFor(int attempt, Random rng) =>
                TimeSpan.FromMilliseconds(Math.Pow(2, attempt) * 100 + rng.Next(0, 50));
        }
        """;

    private const string BrokenCode = """
        namespace Demo;
        public static class RetryHelper
        {
            public const int MaxAttempts = 3
            public static bool IsTransient(int status) => status >= 500;
        }
        """;

    private static string MakeWorkspace(out TicketStore store, out TicketWorkOrder ticket)
    {
        var ws = Path.Combine(Path.GetTempPath(),
            "spindle-implement-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        File.WriteAllText(Path.Combine(ws, "Demo.csproj"), Csproj);
        File.WriteAllText(Path.Combine(ws, "Program.cs"),
            "Console.WriteLine(\"demo\");\n");
        File.WriteAllText(Path.Combine(ws, "RetryHelperTests.cs"),
            "namespace Demo;\npublic static class RetryHelperTests { }\n");
        store = new TicketStore(ws);
        ticket = TicketWorkOrder.Create("Add retry with jitter to payment client", RiskTier.High);
        ticket.AcceptanceChecks =
        [
            new() { Id = "ac-1", Description = "Exponential backoff with jitter, max 3 attempts" },
            new() { Id = "ac-2", Description = "Retry only on transient errors (408/429/5xx)" },
        ];
        store.Save(ticket);
        foreach (var s in new[] { "triage", "readiness" })
            store.Checkpoint(ticket.Id, s, StationState.Completed, ["selftest"]);
        ApproveSpec(ws, ticket.Id);
        store.Checkpoint(ticket.Id, "spec", StationState.Completed,
            ["plan approval: human approved spec hash (selftest)"]);
        ticket = store.Load(ticket.Id)!;
        return ws;
    }

    private static void ApproveSpec(string ws, string ticketId)
    {
        var spec = "# Spec\n\nChosen: bounded retry with jitter.\n";
        var specPath = Path.Combine(ws, SpecStation.SpecRefFor(ticketId));
        Directory.CreateDirectory(Path.GetDirectoryName(specPath)!);
        File.WriteAllText(specPath, spec);
        var hash = SpecStation.HashOf(spec);
        var packet = new HandoffPacket
        {
            TicketId = ticketId, FromStation = "spec", ToStation = "implement",
            ArtifactRef = SpecStation.SpecRefFor(ticketId), ArtifactHash = hash,
            Review = new ReviewState { GateType = "blocking", Approver = "human", ApprovedHash = hash },
        };
        var packetPath = Path.Combine(ws, SpecStation.PacketRefFor(ticketId));
        Directory.CreateDirectory(Path.GetDirectoryName(packetPath)!);
        File.WriteAllText(packetPath,
            JsonSerializer.Serialize(packet, TicketStore.JsonOptions));
    }

    public static int Run()
    {
        var checks = new List<(string Name, bool Ok)>();
        void Check(string name, bool ok) => checks.Add((name, ok));
        var roots = new List<string>();
        try
        {
            // Jail unit checks: every escape form refused, normal path passes.
            Check("jail: ../, absolute, drive, UNC, .spindle, workflows, .env refused",
                ImplementStation.JailViolation("../evil.cs") is not null &&
                ImplementStation.JailViolation("/etc/evil.cs") is not null &&
                ImplementStation.JailViolation("C:\\evil.cs") is not null &&
                ImplementStation.JailViolation("//server/share/evil.cs") is not null &&
                ImplementStation.JailViolation(".spindle/tickets/x.cs") is not null &&
                ImplementStation.JailViolation(".github/workflows/ci.yml") is not null &&
                ImplementStation.JailViolation(".env") is not null &&
                ImplementStation.JailViolation("src/RetryHelper.cs") is null);
            Check("jail: build/CI definition files refused (Exec/verifier tampering)",
                ImplementStation.JailViolation("Demo.csproj") is not null &&
                ImplementStation.JailViolation("Directory.Build.props") is not null &&
                ImplementStation.JailViolation("Directory.Build.targets") is not null &&
                ImplementStation.JailViolation("azure-pipelines.yml") is not null &&
                ImplementStation.JailViolation("global.json") is not null);

            // Dry-run plan writes nothing.
            var ws1 = MakeWorkspace(out var store1, out var t1); roots.Add(ws1);
            var dry = ImplementStation.RunAsync(ws1, t1.Id,
                new FakeGateway(Proposal("RetryHelper.cs", GoodCode)),
                "fake-model", dryRun: true, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("dry-run: plan only, no sandbox, ticket unchanged",
                dry.Status == "dry-run-plan" &&
                !Directory.Exists(Path.Combine(ws1, dry.SandboxRef)) &&
                store1.Load(t1.Id)!.Station("implement")!.State == StationState.Pending);

            // Happy path: fake patch builds in sandbox, tree untouched.
            var fake = new FakeGateway(Proposal("RetryHelper.cs", GoodCode));
            var r1 = ImplementStation.RunAsync(ws1, t1.Id, fake, "fake-model",
                dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            var after1 = store1.Load(t1.Id)!;
            Check("implement: build green, station Completed, next advances",
                r1.Status == "completed" && r1.BuildPassed &&
                after1.Station("implement")!.State == StationState.Completed &&
                r1.NextStation == "build-break-repair");
            Check("sandbox only: working tree has no RetryHelper.cs, sandbox does",
                !File.Exists(Path.Combine(ws1, "RetryHelper.cs")) &&
                File.Exists(Path.Combine(ws1, r1.SandboxRef, "RetryHelper.cs")));
            Check("patch + packet written, changed-files hash present",
                File.Exists(Path.Combine(ws1, r1.PatchRef)) &&
                File.ReadAllText(Path.Combine(ws1, r1.PatchRef)).Contains("RetryHelper.cs") &&
                File.Exists(Path.Combine(ws1, r1.HandoffPacketRef ?? "none")) &&
                r1.ChangedFilesHash.Length == 64 && r1.Insertions > 0 &&
                File.ReadAllText(Path.Combine(ws1, r1.PatchRef))
                    .Contains("@@ -0,0 +1,"));
            Check("acceptance checks Manual without test project (no overclaim)",
                after1.AcceptanceChecks.All(c => c.Status == AcceptanceStatus.Manual));

            // Idempotent: already-completed, zero extra model calls.
            var again = ImplementStation.RunAsync(ws1, t1.Id, fake, "fake-model",
                dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("idempotent: already-completed, zero extra model calls",
                again.Status == "already-completed" && fake.Calls == 1);

            // Spec hash mismatch refuses entry.
            var ws2 = MakeWorkspace(out _, out var t2); roots.Add(ws2);
            File.AppendAllText(Path.Combine(ws2, SpecStation.SpecRefFor(t2.Id)),
                "\nedited after approval\n");
            var refused = false;
            try
            {
                ImplementStation.RunAsync(ws2, t2.Id,
                    new FakeGateway(Proposal("RetryHelper.cs", GoodCode)),
                    "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                    .GetAwaiter().GetResult();
            }
            catch (InvalidOperationException) { refused = true; }
            Check("entry: spec edited after approval refuses (hash mismatch)", refused);

            // Jail escape proposal rejected, repair feedback, then good patch.
            var ws3 = MakeWorkspace(out var store3, out var t3); roots.Add(ws3);
            var escapeThenGood = new FakeGateway(
                Proposal("../evil.cs", GoodCode),
                Proposal("RetryHelper.cs", GoodCode));
            var r3 = ImplementStation.RunAsync(ws3, t3.Id, escapeThenGood,
                "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("jail: escape rejected unwritten, repair iteration completes",
                r3.Status == "completed" && r3.Iterations == 2 &&
                !File.Exists(Path.Combine(Path.GetDirectoryName(ws3)!, "evil.cs")));

            // Build fail -> compiler feedback -> repaired patch green.
            var ws4 = MakeWorkspace(out _, out var t4); roots.Add(ws4);
            var brokenThenGood = new FakeGateway(
                Proposal("RetryHelper.cs", BrokenCode),
                Proposal("RetryHelper.cs", GoodCode));
            var r4 = ImplementStation.RunAsync(ws4, t4.Id, brokenThenGood,
                "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("repair loop: broken build repaired within budget",
                r4.Status == "completed" && r4.Iterations == 2 && r4.BuildPassed);

            // Persistent build failure checkpoints Failed, resumable.
            var ws5 = MakeWorkspace(out var store5, out var t5); roots.Add(ws5);
            var alwaysBroken = new FakeGateway(Proposal("RetryHelper.cs", BrokenCode));
            var r5 = ImplementStation.RunAsync(ws5, t5.Id, alwaysBroken,
                "fake-model", dryRun: false, maxIters: 2, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("failure: Failed checkpoint, sandbox+patch kept, resumable",
                r5.Status == "failed" &&
                store5.Load(t5.Id)!.Station("implement")!.State == StationState.Failed &&
                store5.Resume(t5.Id).NextStation == "implement");

            // No-model scaffold never completes.
            var ws6 = MakeWorkspace(out var store6, out var t6); roots.Add(ws6);
            var r6 = ImplementStation.RunAsync(ws6, t6.Id, null, "rule-scaffold",
                dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("no-model: labelled scaffold only, station not completed",
                r6.Status == "scaffold-only" && r6.UsedFallback &&
                store6.Load(t6.Id)!.Station("implement")!.State == StationState.Failed);
            // Repair reconciliation: dropped broken file cannot poison build.
            var ws7 = MakeWorkspace(out _, out var t7); roots.Add(ws7);
            var dropBroken = new FakeGateway(
                Proposal("BrokenHelper.cs", BrokenCode.Replace("RetryHelper", "BrokenHelper")),
                Proposal("RetryHelper.cs", GoodCode));
            var r7 = ImplementStation.RunAsync(ws7, t7.Id, dropBroken,
                "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("reconcile: file dropped in repair iteration removed from sandbox+patch",
                r7.Status == "completed" &&
                !File.Exists(Path.Combine(ws7, r7.SandboxRef, "BrokenHelper.cs")) &&
                !r7.ChangedFiles.Contains("BrokenHelper.cs"));

            // Fresh sandbox per run: failed attempt is not the patch baseline.
            var ws8 = MakeWorkspace(out var store8, out var t8); roots.Add(ws8);
            var failFirst = ImplementStation.RunAsync(ws8, t8.Id,
                new FakeGateway(Proposal("BrokenHelper.cs",
                    BrokenCode.Replace("RetryHelper", "BrokenHelper"))),
                "fake-model", dryRun: false, maxIters: 1, CancellationToken.None)
                .GetAwaiter().GetResult();
            var rerun = ImplementStation.RunAsync(ws8, t8.Id,
                new FakeGateway(Proposal("RetryHelper.cs", GoodCode)),
                "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("fresh sandbox: re-run after failure starts pristine, patch vs baseline",
                failFirst.Status == "failed" && rerun.Status == "completed" &&
                !File.Exists(Path.Combine(ws8, rerun.SandboxRef, "BrokenHelper.cs")) &&
                rerun.ChangedFiles.SequenceEqual(new[] { "RetryHelper.cs" }));

            // Existing test file overwrite refused; repair with new file wins.
            var ws9 = MakeWorkspace(out _, out var t9); roots.Add(ws9);
            var tamperThenGood = new FakeGateway(
                Proposal("RetryHelperTests.cs", GoodCode),
                Proposal("RetryHelper.cs", GoodCode));
            var r9 = ImplementStation.RunAsync(ws9, t9.Id, tamperThenGood,
                "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("verifier: overwriting existing test file refused, repair completes",
                r9.Status == "completed" && r9.Iterations == 2 &&
                File.ReadAllText(Path.Combine(ws9, r9.SandboxRef, "RetryHelperTests.cs"))
                    .Contains("RetryHelperTests"));

            // Code outside any project would never compile: vacuous build refused.
            var orphan = new ImplementProposal
            {
                Summary = "orphan code outside project",
                Files = [new ImplementFile
                {
                    Path = "src/Payment/RetryHelper.cs", Content = GoodCode,
                    Rationale = "x", AcceptanceCheckIds = ["ac-1"],
                }],
            };
            var bareSandbox = Path.Combine(Path.GetTempPath(),
                "spindle-orphan-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(Path.Combine(bareSandbox, "src", "App"));
            File.WriteAllText(Path.Combine(bareSandbox, "src", "App", "App.csproj"), Csproj);
            roots.Add(bareSandbox);
            Check("verifier: .cs outside any existing project refused (no vacuous green)",
                ImplementStation.ValidateAgainstSandbox(orphan, bareSandbox)
                    .Any(e => e.Contains("never compile")));
        }
        finally
        {
            foreach (var root in roots)
            {
                try { Directory.Delete(root, recursive: true); } catch { /* temp */ }
            }
        }
        foreach (var (name, ok) in checks)
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
        var passed = checks.Count(c => c.Ok);
        Console.WriteLine($"Implement self-test: {(passed == checks.Count ? "ALL PASS" : "FAILURES")} ({passed}/{checks.Count})");
        return passed == checks.Count ? 0 : 1;
    }

    private sealed class GoldenItem
    {
        public string Id { get; set; } = "";
        public string Goal { get; set; } = "";
        public List<string> Checks { get; set; } = new();
        public string StarterFile { get; set; } = "Program.cs";
        public string StarterCode { get; set; } = "Console.WriteLine(\"demo\");\n";
    }

    /// Golden eval: each item gets a fresh temp project + approved spec;
    /// the station must produce a sandbox-green build. Scores first-pass
    /// (iteration 1) vs after-repair separately — repair is a feature,
    /// but first-pass rate is the model-quality signal.
    public static async Task<int> EvalAsync(string workspace,
        IModelGateway? gateway, string modelName, CancellationToken ct)
    {
        var goldenPath = Path.Combine(workspace, "lab", "phase4", "implement-golden.jsonl");
        if (!File.Exists(goldenPath))
        {
            Console.WriteLine($"golden set not found: {goldenPath}");
            return 1;
        }
        var items = File.ReadAllLines(goldenPath)
            .Where(l => l.Trim().Length > 0)
            .Select(l => JsonSerializer.Deserialize<GoldenItem>(l,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!)
            .ToList();
        var firstPass = 0; var afterRepair = 0;
        foreach (var item in items)
        {
            var ws = Path.Combine(Path.GetTempPath(),
                "spindle-implement-eval-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(ws);
            try
            {
                File.WriteAllText(Path.Combine(ws, "Demo.csproj"), Csproj);
                var starter = Path.Combine(ws, item.StarterFile);
                Directory.CreateDirectory(Path.GetDirectoryName(starter)!);
                File.WriteAllText(starter, item.StarterCode);
                var store = new TicketStore(ws);
                var ticket = TicketWorkOrder.Create(item.Goal, RiskTier.Medium);
                ticket.AcceptanceChecks = item.Checks
                    .Select((c, i) => new AcceptanceCheck
                        { Id = $"ac-{i + 1}", Description = c }).ToList();
                store.Save(ticket);
                foreach (var s in new[] { "triage", "readiness" })
                    store.Checkpoint(ticket.Id, s, StationState.Completed, ["eval"]);
                ApproveSpec(ws, ticket.Id);
                store.Checkpoint(ticket.Id, "spec", StationState.Completed, ["eval approved"]);
                var r = await ImplementStation.RunAsync(ws, ticket.Id, gateway,
                    modelName, dryRun: false, maxIters: 3, ct);
                var green = r.Status == "completed";
                if (green && r.Iterations == 1) firstPass++;
                if (green) afterRepair++;
                Console.WriteLine($"{item.Id}  {(green ? "green" : "FAILED")} " +
                    $"iterations={r.Iterations} files={r.ChangedFiles.Count} " +
                    $"+{r.Insertions}/-{r.Deletions}");
            }
            finally
            {
                try { Directory.Delete(ws, recursive: true); } catch { /* temp */ }
            }
        }
        Console.WriteLine($"Implement golden eval ({(gateway is null ? "no-model scaffold" : modelName)}, " +
            $"n={items.Count}): build-green first-pass {firstPass}/{items.Count}, " +
            $"after-repair {afterRepair}/{items.Count}");
        Console.WriteLine("Catalog gate: checks pass, diff within declared scope; " +
            "this set is the first measure, not the gate itself.");
        return 0;
    }
}
