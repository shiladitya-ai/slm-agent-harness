namespace SpindleHarness.Core;

/// Phase 4b gate self-test: catalog completeness + readiness fixtures.
public static class ReadinessSelfTest
{
    public static int Run()
    {
        int pass = 0, fail = 0;
        void Check(string name, bool ok)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
            if (ok) pass++; else fail++;
        }

        Check("catalog: 14 stations", StationCatalog.All.Count == 14);
        Check("catalog: unique ids", StationCatalog.All.Select(s => s.Id).Distinct().Count() == 14);
        Check("catalog: every station has gate + verifier",
            StationCatalog.All.All(s => s.Gate.Length > 0 && s.DeterministicVerifier.Length > 0));
        Check("catalog: built stations carry measured scores",
            StationCatalog.All.Where(s => s.Status.StartsWith("Built"))
                              .All(s => s.MeasuredScore is { Length: > 0 }));
        Check("catalog: ticket default plan ids all known",
            StationCatalog.ValidatePlan(TicketWorkOrder.DefaultStations).Count == 0);
        Check("catalog: unknown plan id rejected",
            StationCatalog.ValidatePlan(["nope"]).Count == 1);

        var bare = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "spindle-bare-" + Guid.NewGuid().ToString("N"))).FullName;
        var equipped = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "spindle-equipped-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            File.WriteAllText(Path.Combine(bare, "Program.cs"), "class P{}");
            var bareReport = ReadinessStation.Scan(bare);
            Check("readiness: bare repo scores low (<30)", bareReport.OverallScore < 30);
            Check("readiness: bare repo gaps severity-sorted, high first",
                bareReport.Gaps.Count > 0 && bareReport.Gaps[0].Severity == "high");
            Check("readiness: gaps carry fix suggestions",
                bareReport.Gaps.All(g => g.Fix.Length > 0 && g.Evidence.Length > 0));

            Directory.CreateDirectory(Path.Combine(equipped, ".github", "workflows"));
            Directory.CreateDirectory(Path.Combine(equipped, "tests"));
            Directory.CreateDirectory(Path.Combine(equipped, "docs"));
            Directory.CreateDirectory(Path.Combine(equipped, ".git"));
            Directory.CreateDirectory(Path.Combine(equipped, "config"));
            File.WriteAllText(Path.Combine(equipped, "AGENTS.md"), new string('x', 1200));
            File.WriteAllText(Path.Combine(equipped, "README.md"), new string('y', 900));
            File.WriteAllText(Path.Combine(equipped, ".github", "workflows", "ci.yml"), "name: ci");
            File.WriteAllText(Path.Combine(equipped, "tests", "FooTests.cs"), "class T{}");
            File.WriteAllText(Path.Combine(equipped, ".editorconfig"), "root=true");
            File.WriteAllText(Path.Combine(equipped, "LICENSE"), "MIT");
            File.WriteAllText(Path.Combine(equipped, ".gitignore"), "bin/");
            File.WriteAllText(Path.Combine(equipped, "config", "model-registry.json"), "{}");
            var eqReport = ReadinessStation.Scan(equipped);
            Check("readiness: equipped repo scores high (>=85)", eqReport.OverallScore >= 85);
            Check("readiness: equipped >> bare", eqReport.OverallScore > bareReport.OverallScore + 50);

            var again = ReadinessStation.Scan(equipped);
            Check("readiness: deterministic (same input, same score)",
                again.OverallScore == eqReport.OverallScore && again.Gaps.Count == eqReport.Gaps.Count);
            Check("readiness: scan writes nothing to repo",
                !Directory.Exists(Path.Combine(equipped, ".spindle")));
        }
        finally
        {
            try { Directory.Delete(bare, true); Directory.Delete(equipped, true); } catch { }
        }

        Console.WriteLine(fail == 0
            ? $"Readiness self-test: ALL PASS ({pass}/{pass})"
            : $"Readiness self-test: {fail} FAILED ({pass} passed)");
        return fail == 0 ? 0 : 1;
    }
}
