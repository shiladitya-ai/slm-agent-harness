using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4j test-generation self-test + golden eval. Fake gateways (zero
// network) against temp workspaces: implement patch re-applied in a fresh
// sandbox, station scaffold, model *Checks.cs actually compiled and run.
// Covers entry refusal, dry-run, tautology/external/csproj guards, repair
// loop, mutation killed, checks Pass only on green, build-break-repair
// skipped-verified, idempotence, force invalidation, no-model scaffold.
// Golden eval (lab/phase4/testgen-golden.jsonl): 10 components with
// acceptance checks; scores checks-pass first-pass vs after-repair.

public static class TestGenSelfTest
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

    private const string Component = """
        using System;

        namespace Demo
        {
            public class PaymentRetry
            {
                public TimeSpan GetBackoff(int attempt)
                {
                    if (attempt == 1)
                        return TimeSpan.FromMilliseconds(100);
                    var baseDelay = TimeSpan.FromMilliseconds(Math.Pow(2, attempt) * 100);
                    var jitter = TimeSpan.FromMilliseconds(new Random().Next(1, 100));
                    return baseDelay + jitter;
                }

                public bool ShouldRetry(int statusCode)
                {
                    return statusCode == 408 || statusCode == 429 || statusCode >= 500;
                }
            }
        }
        """ + "\n";

    private const string GoodChecks = """
        using System;
        using Demo;

        namespace SpindleHarness.SelfChecks;

        public static class PaymentRetryChecks
        {
            public static void Check_BackoffGrowsWithJitter()
            {
                var retry = new PaymentRetry();
                Check.Equal(TimeSpan.FromMilliseconds(100), retry.GetBackoff(1),
                    "first attempt backoff is 100ms");
                Check.That(retry.GetBackoff(2) > TimeSpan.FromMilliseconds(300),
                    "second attempt backoff grows beyond base");
                Check.That(retry.GetBackoff(3) > retry.GetBackoff(1),
                    "later attempts back off longer, bounded growth");
            }

            public static void Check_OnlyTransientStatusesRetry()
            {
                var retry = new PaymentRetry();
                Check.That(retry.ShouldRetry(408), "408 is transient");
                Check.That(retry.ShouldRetry(429), "429 is transient");
                Check.That(retry.ShouldRetry(500), "500 boundary is transient");
                Check.That(retry.ShouldRetry(503), "503 is transient");
                Check.That(retry.ShouldRetry(404) == false, "404 must not retry");
                Check.That(retry.ShouldRetry(200) == false, "200 must not retry");
                Check.That(retry.ShouldRetry(0) == false, "0 boundary must not retry");
            }
        }
        """;

    private static string Proposal(string content,
        string path = "tests/SpindleHarness.SelfChecks/PaymentRetryChecks.cs") =>
        JsonSerializer.Serialize(new
        {
            summary = "Self-checks for PaymentRetry backoff and transient rules",
            files = new[]
            {
                new
                {
                    path, content,
                    rationale = "Covers ac-1 backoff, ac-2 transient, ac-3 tests",
                    acceptanceCheckIds = new[] { "ac-1", "ac-2", "ac-3" },
                },
            },
        });

    private static string MakeWorkspace(out TicketStore store,
        out TicketWorkOrder ticket, bool implementDone = true)
    {
        var ws = Path.Combine(Path.GetTempPath(),
            "spindle-testgen-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ws);
        File.WriteAllText(Path.Combine(ws, "Demo.csproj"), Csproj);
        File.WriteAllText(Path.Combine(ws, "Program.cs"),
            "Console.WriteLine(\"demo\");\n");
        store = new TicketStore(ws);
        ticket = TicketWorkOrder.Create(
            "Add retry with jitter to payment client", RiskTier.High);
        ticket.AcceptanceChecks =
        [
            new() { Id = "ac-1", Description = "Exponential backoff with jitter, max 3 attempts",
                    Status = AcceptanceStatus.Manual },
            new() { Id = "ac-2", Description = "Retry only on transient errors (408/429/5xx)",
                    Status = AcceptanceStatus.Manual },
            new() { Id = "ac-3", Description = "Unit tests cover backoff timing",
                    Status = AcceptanceStatus.Manual },
        ];
        store.Save(ticket);
        foreach (var s in new[] { "triage", "readiness", "spec" })
            store.Checkpoint(ticket.Id, s, StationState.Completed, ["selftest"]);
        // Implement patch + packet exactly as ImplementStation emits them.
        var patchFiles = new Dictionary<string, string>
            { ["PaymentRetry.cs"] = Component };
        var patchPath = Path.Combine(ws, ImplementStation.PatchRefFor(ticket.Id));
        Directory.CreateDirectory(Path.GetDirectoryName(patchPath)!);
        var lines = Component.Replace("\r\n", "\n").Split('\n');
        var body = string.Join("\n", lines[..^1].Select(l => "+" + l));
        File.WriteAllText(patchPath,
            "diff --git a/PaymentRetry.cs b/PaymentRetry.cs\n" +
            "new file mode 100644\n--- /dev/null\n+++ b/PaymentRetry.cs\n" +
            $"@@ -0,0 +1,{lines.Length - 1} @@\n{body}\n");
        var packet = new HandoffPacket
        {
            TicketId = ticket.Id, FromStation = "implement",
            ToStation = "build-break-repair",
            ArtifactRef = ImplementStation.PatchRefFor(ticket.Id),
            ArtifactHash = TestGenStation.ChangedFilesHash(patchFiles),
            VerifierResults =
            [
                new() { Name = "sandbox-build", Passed = true,
                        EvidenceRef = "build PASS (selftest)" },
            ],
            AcceptanceChecks = ticket.AcceptanceChecks,
            Review = new ReviewState { GateType = "async-notify" },
        };
        var packetPath = Path.Combine(ws, ImplementStation.PacketRefFor(ticket.Id));
        Directory.CreateDirectory(Path.GetDirectoryName(packetPath)!);
        File.WriteAllText(packetPath,
            JsonSerializer.Serialize(packet, TicketStore.JsonOptions));
        if (implementDone)
            store.Checkpoint(ticket.Id, "implement", StationState.Completed,
                ["build PASS (selftest)"],
                handoffPacketRef: ImplementStation.PacketRefFor(ticket.Id));
        ticket = store.Load(ticket.Id)!;
        return ws;
    }

    public static int Run()
    {
        var checks = new List<(string Name, bool Ok)>();
        void Check(string name, bool ok) => checks.Add((name, ok));
        var roots = new List<string>();
        try
        {
            // Windows line endings: CRLF fixture/packet vs LF patch
            // reconstruction must hash identically; a pre-normalization
            // packet hash (raw CRLF bytes) is accepted as legacy variant;
            // real content change still mismatches.
            var lfFiles = new Dictionary<string, string>
                { ["PaymentRetry.cs"] = Component.Replace("\r\n", "\n") };
            var crlfFiles = new Dictionary<string, string>
                { ["PaymentRetry.cs"] = lfFiles["PaymentRetry.cs"]
                    .Replace("\n", "\r\n") };
            var noTrailing = new Dictionary<string, string>
                { ["PaymentRetry.cs"] = lfFiles["PaymentRetry.cs"]
                    .TrimEnd('\n') };
            var legacyPacketHash = SpecStation.HashOf(
                "PaymentRetry.cs:" + SpecStation.HashOf(
                    crlfFiles["PaymentRetry.cs"]));
            var tampered = new Dictionary<string, string>
                { ["PaymentRetry.cs"] = lfFiles["PaymentRetry.cs"]
                    .Replace(">= 500", "> 500") };
            Check("hash: CRLF/LF/trailing-newline canonical, legacy packet " +
                  "accepted, tamper refused",
                TestGenStation.ChangedFilesHash(crlfFiles) ==
                    TestGenStation.ChangedFilesHash(lfFiles) &&
                TestGenStation.ChangedFilesHash(noTrailing) ==
                    TestGenStation.ChangedFilesHash(lfFiles) &&
                SpecStation.ChangedFilesHashMatches(
                    lfFiles, legacyPacketHash, out var legacy) && legacy &&
                !SpecStation.ChangedFilesHashMatches(
                    tampered, legacyPacketHash, out _));

            // Validation guards: tautology, external framework, csproj edit.
            var ws0 = MakeWorkspace(out _, out var t0); roots.Add(ws0);
            ImplementProposal P(string content, string path =
                "tests/SpindleHarness.SelfChecks/PaymentRetryChecks.cs") => new()
            {
                Summary = "checks for payment retry component behavior",
                Files =
                [
                    new ImplementFile
                    {
                        Path = path, Content = content,
                        AcceptanceCheckIds = ["ac-1", "ac-2", "ac-3"],
                    },
                ],
            };
            var tautology = TestGenStation.Validate(
                P(GoodChecks.Replace("Check.That(retry.ShouldRetry(408), \"408 is transient\");",
                                     "Check.That(true, \"always\");")),
                t0, ["PaymentRetry"], ["Demo"]);
            var external = TestGenStation.Validate(
                P("using Xunit;\n" + GoodChecks), t0, ["PaymentRetry"], ["Demo"]);
            var csprojEdit = TestGenStation.Validate(
                P("<Project></Project>",
                  "tests/SpindleHarness.SelfChecks/SpindleHarness.SelfChecks.csproj"),
                t0, ["PaymentRetry"], ["Demo"]);
            var unmapped = TestGenStation.Validate(
                new ImplementProposal
                {
                    Summary = "checks for payment retry component behavior",
                    Files =
                    [
                        new ImplementFile
                        {
                            Path = "tests/SpindleHarness.SelfChecks/PaymentRetryChecks.cs",
                            Content = GoodChecks, AcceptanceCheckIds = ["ac-1"],
                        },
                    ],
                }, t0, ["PaymentRetry"], ["Demo"]);
            Check("guards: tautology/external/csproj/unmapped refused",
                tautology.Any(e => e.Contains("tautology")) &&
                external.Any(e => e.Contains("external using")) &&
                csprojEdit.Count > 0 &&
                unmapped.Any(e => e.Contains("ac-2") && e.Contains("not mapped")));

            // Dry-run writes nothing.
            var ws1 = MakeWorkspace(out var store1, out var t1); roots.Add(ws1);
            var dry = TestGenStation.RunAsync(ws1, t1.Id,
                new FakeGateway(Proposal(GoodChecks)), "fake-model",
                dryRun: true, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("dry-run: plan only, no sandbox, ticket unchanged",
                dry.Status == "dry-run-plan" &&
                !Directory.Exists(Path.Combine(ws1, dry.SandboxRef)) &&
                store1.Load(t1.Id)!.Station("test-generation")!.State ==
                    StationState.Pending);

            // Happy path: checks compile+run green, mutation killed.
            var fake = new FakeGateway(Proposal(GoodChecks));
            var r1 = TestGenStation.RunAsync(ws1, t1.Id, fake, "fake-model",
                dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            var after1 = store1.Load(t1.Id)!;
            Check("testgen: completed, checks Pass, mutation killed, next code-review",
                r1.Status == "completed" && r1.Mutation == "killed" &&
                r1.PassedChecks.Count == 3 && r1.Assertions >= 6 &&
                after1.AcceptanceChecks.All(c => c.Status == AcceptanceStatus.Pass) &&
                after1.Station("test-generation")!.State == StationState.Completed &&
                r1.NextStation == "code-review");
            Check("build-break-repair skipped-verified with green evidence",
                after1.Station("build-break-repair")!.State ==
                    StationState.SkippedVerified &&
                after1.Station("build-break-repair")!.SkipJustification is not null);
            Check("sandbox only: working tree untouched, test patch has scaffold+checks",
                !Directory.Exists(Path.Combine(ws1, "tests")) &&
                !File.Exists(Path.Combine(ws1, "PaymentRetry.cs")) &&
                File.Exists(Path.Combine(ws1, r1.TestPatchRef)) &&
                File.ReadAllText(Path.Combine(ws1, r1.TestPatchRef))
                    .Contains("PaymentRetryChecks.cs") &&
                File.ReadAllText(Path.Combine(ws1, r1.TestPatchRef))
                    .Contains("SpindleHarness.SelfChecks.csproj") &&
                File.Exists(Path.Combine(ws1, r1.HandoffPacketRef ?? "none")));

            // Idempotent.
            var again = TestGenStation.RunAsync(ws1, t1.Id, fake, "fake-model",
                dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("idempotent: already-completed, zero extra model calls",
                again.Status == "already-completed" && fake.Calls == 1);

            // Entry refusal: implement not completed.
            var ws2 = MakeWorkspace(out _, out var t2, implementDone: false);
            roots.Add(ws2);
            var refused = false;
            try
            {
                TestGenStation.RunAsync(ws2, t2.Id,
                    new FakeGateway(Proposal(GoodChecks)), "fake-model",
                    dryRun: false, maxIters: 3, CancellationToken.None)
                    .GetAwaiter().GetResult();
            }
            catch (InvalidOperationException) { refused = true; }
            Check("entry: implement not completed refuses", refused);

            // Tautology proposal rejected, repair completes.
            var ws3 = MakeWorkspace(out _, out var t3); roots.Add(ws3);
            var tautologyThenGood = new FakeGateway(
                Proposal(GoodChecks.Replace(
                    "Check.That(retry.ShouldRetry(408), \"408 is transient\");",
                    "Check.That(true, \"always\");")),
                Proposal(GoodChecks));
            var r3 = TestGenStation.RunAsync(ws3, t3.Id, tautologyThenGood,
                "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("repair: tautology rejected unwritten, good checks complete",
                r3.Status == "completed" && r3.Iterations == 2 &&
                r3.Evidence.Any(e => e.Contains("tautology")));

            // Broken checks compile-fail, repair completes.
            var ws4 = MakeWorkspace(out _, out var t4); roots.Add(ws4);
            var brokenThenGood = new FakeGateway(
                Proposal(GoodChecks.Replace("retry.ShouldRetry(408)",
                                            "retry.ShouldRetryy(408)")),
                Proposal(GoodChecks));
            var r4 = TestGenStation.RunAsync(ws4, t4.Id, brokenThenGood,
                "fake-model", dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("repair: compile failure fed back, fixed checks complete",
                r4.Status == "completed" && r4.Iterations == 2 &&
                r4.Evidence.Any(e => e.Contains("self-checks FAIL")));

            // No-model scaffold never completes, checks stay Manual.
            var ws5 = MakeWorkspace(out var store5, out var t5); roots.Add(ws5);
            var r5 = TestGenStation.RunAsync(ws5, t5.Id, null, "rule-scaffold",
                dryRun: false, maxIters: 3, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check("no-model: labelled scaffold only, station not completed",
                r5.Status == "scaffold-only" && r5.UsedFallback &&
                store5.Load(t5.Id)!.Station("test-generation")!.State ==
                    StationState.Failed &&
                store5.Load(t5.Id)!.AcceptanceChecks
                    .All(c => c.Status == AcceptanceStatus.Manual));

            // Force rerun invalidates downstream.
            store1.Checkpoint(t1.Id, "code-review", StationState.Completed,
                ["selftest"]);
            var forced = TestGenStation.RunAsync(ws1, t1.Id,
                new FakeGateway(Proposal(GoodChecks)), "fake-model",
                dryRun: false, maxIters: 3, CancellationToken.None, force: true)
                .GetAwaiter().GetResult();
            var afterForce = store1.Load(t1.Id)!;
            Check("force: rerun supersedes, downstream invalidated to Pending",
                forced.Status == "completed" &&
                afterForce.Station("code-review")!.State == StationState.Pending &&
                afterForce.AcceptanceChecks
                    .All(c => c.Status == AcceptanceStatus.Pass));
        }
        catch (Exception ex)
        {
            // A station exception is a FAIL line, never an unhandled crash
            // that hides which checks already ran.
            Check($"selftest completed without exception ({ex.GetType().Name}: " +
                  $"{ex.Message})", false);
        }
        finally
        {
            foreach (var root in roots)
                try { Directory.Delete(root, recursive: true); } catch { }
        }
        var failed = 0;
        foreach (var (name, ok) in checks)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
            if (!ok) failed++;
        }
        Console.WriteLine(failed == 0
            ? $"TestGen self-test: ALL PASS ({checks.Count}/{checks.Count})"
            : $"TestGen self-test: {failed} FAILED ({checks.Count - failed}/{checks.Count})");
        return failed == 0 ? 0 : 1;
    }

    private sealed class GoldenItem
    {
        public string Id { get; set; } = "";
        public string Goal { get; set; } = "";
        public List<string> Checks { get; set; } = new();
        public string ComponentFile { get; set; } = "";
        public string ComponentCode { get; set; } = "";
    }

    /// Golden eval: fresh temp workspace per item, component delivered as
    /// an implement patch, station must produce green checks. Scores
    /// first-pass vs after-repair; no-model scores 0 by design.
    public static async Task<int> EvalAsync(string workspace,
        IModelGateway? gateway, string modelName, CancellationToken ct)
    {
        var goldenPath = Path.Combine(workspace, "lab", "phase4",
            "testgen-golden.jsonl");
        if (!File.Exists(goldenPath))
        {
            Console.WriteLine($"golden set not found: {goldenPath}");
            return 2;
        }
        var items = File.ReadAllLines(goldenPath)
            .Where(l => l.Trim().Length > 0)
            .Select(l => JsonSerializer.Deserialize<GoldenItem>(l,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!)
            .ToList();
        var firstPass = 0; var afterRepair = 0; var checksPassed = 0;
        var checksTotal = 0;
        foreach (var item in items)
        {
            var ws = Path.Combine(Path.GetTempPath(),
                "spindle-testgen-eval-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Directory.CreateDirectory(ws);
                File.WriteAllText(Path.Combine(ws, "Demo.csproj"), Csproj);
                File.WriteAllText(Path.Combine(ws, "Program.cs"),
                    "Console.WriteLine(\"demo\");\n");
                var store = new TicketStore(ws);
                var ticket = TicketWorkOrder.Create(item.Goal, RiskTier.Medium);
                ticket.AcceptanceChecks = item.Checks.Select((c, i) =>
                    new AcceptanceCheck
                    {
                        Id = $"ac-{i + 1}", Description = c,
                        Status = AcceptanceStatus.Manual,
                    }).ToList();
                store.Save(ticket);
                foreach (var s in new[] { "triage", "readiness", "spec" })
                    store.Checkpoint(ticket.Id, s, StationState.Completed, ["eval"]);
                var patchFiles = new Dictionary<string, string>
                    { [item.ComponentFile] = item.ComponentCode };
                var patchPath = Path.Combine(ws,
                    ImplementStation.PatchRefFor(ticket.Id));
                Directory.CreateDirectory(Path.GetDirectoryName(patchPath)!);
                var lines = item.ComponentCode.Replace("\r\n", "\n").Split('\n');
                var bodyLines = lines[^1].Length == 0 ? lines[..^1] : lines;
                File.WriteAllText(patchPath,
                    $"diff --git a/{item.ComponentFile} b/{item.ComponentFile}\n" +
                    "new file mode 100644\n--- /dev/null\n" +
                    $"+++ b/{item.ComponentFile}\n" +
                    $"@@ -0,0 +1,{bodyLines.Length} @@\n" +
                    string.Join("\n", bodyLines.Select(l => "+" + l)) + "\n");
                var packet = new HandoffPacket
                {
                    TicketId = ticket.Id, FromStation = "implement",
                    ToStation = "build-break-repair",
                    ArtifactRef = ImplementStation.PatchRefFor(ticket.Id),
                    ArtifactHash = TestGenStation.ChangedFilesHash(patchFiles),
                    AcceptanceChecks = ticket.AcceptanceChecks,
                    Review = new ReviewState { GateType = "async-notify" },
                };
                var packetPath = Path.Combine(ws,
                    ImplementStation.PacketRefFor(ticket.Id));
                Directory.CreateDirectory(Path.GetDirectoryName(packetPath)!);
                File.WriteAllText(packetPath,
                    JsonSerializer.Serialize(packet, TicketStore.JsonOptions));
                store.Checkpoint(ticket.Id, "implement",
                    StationState.Completed, ["eval"],
                    handoffPacketRef: ImplementStation.PacketRefFor(ticket.Id));
                var r = await TestGenStation.RunAsync(ws, ticket.Id, gateway,
                    modelName, dryRun: false, maxIters: 3, ct);
                var green = r.Status == "completed";
                if (green && r.Iterations == 1 && r.ModelCalls == 1) firstPass++;
                if (green) afterRepair++;
                checksPassed += r.PassedChecks.Count;
                checksTotal += item.Checks.Count;
                Console.WriteLine(
                    $"{item.Id}  {(green ? "green" : "FAILED")} " +
                    $"iterations={r.Iterations} assertions={r.Assertions} " +
                    $"mutation={r.Mutation} checks={r.PassedChecks.Count}/{item.Checks.Count}");
            }
            catch (Exception ex)
            {
                checksTotal += item.Checks.Count;
                Console.WriteLine($"{item.Id}  FAILED error={ex.Message}");
            }
            finally
            {
                try { Directory.Delete(ws, recursive: true); } catch { }
            }
        }
        Console.WriteLine(
            $"TestGen golden eval ({(gateway is null ? "no-model" : modelName)}, n={items.Count}): " +
            $"checks-pass first-pass {firstPass}/{items.Count}, " +
            $"after-repair {afterRepair}/{items.Count}, " +
            $"acceptance checks {checksPassed}/{checksTotal}");
        Console.WriteLine("Catalog gate: kill >=70% seeded mutants (set after " +
                          "pilot); this set is the first measure, not the gate itself.");
        return 0;
    }
}
