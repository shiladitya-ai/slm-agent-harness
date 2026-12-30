namespace SpindleHarness.Core;

public sealed record ReadinessGap(string Severity, string Category, string Finding, string Evidence, string Fix);
public sealed record CategoryScore(string Category, int Score, string Evidence);

public sealed record ReadinessReport(
    string RepoPath, int OverallScore,
    List<CategoryScore> Categories, List<ReadinessGap> Gaps);

/// Readiness station (Phase 4b): read-only, deterministic, no model call,
/// no writes to the scanned repo. Same input -> same score, always.
public static class ReadinessStation
{
    public static ReadinessReport Scan(string repoPath)
    {
        var root = Path.GetFullPath(repoPath);
        var gaps = new List<ReadinessGap>();
        var cats = new List<CategoryScore>();

        bool Exists(params string[] rel) => rel.Any(r =>
            File.Exists(Path.Combine(root, r)) || Directory.Exists(Path.Combine(root, r)));
        string? ReadFirst(params string[] rel)
        {
            foreach (var r in rel)
            {
                var p = Path.Combine(root, r);
                if (File.Exists(p)) { try { return File.ReadAllText(p); } catch { return ""; } }
            }
            return null;
        }
        bool AnyFile(string pattern, int maxDepth = 3)
        {
            try
            {
                return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
                    .Any(f => f.Split(Path.DirectorySeparatorChar).Length
                              - root.Split(Path.DirectorySeparatorChar).Length <= maxDepth
                              && !f.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}"));
            }
            catch { return false; }
        }
        void Gap(string sev, string cat, string find, string ev, string fix) =>
            gaps.Add(new ReadinessGap(sev, cat, find, ev, fix));

        // Agent instructions (20)
        var agents = ReadFirst("AGENTS.md", ".github/muse-instructions.md", "CLAUDE.md");
        int agentScore = agents is null ? 0 : agents.Length > 800 ? 100 : agents.Length > 200 ? 70 : 40;
        if (agents is null) Gap("high","agent-instructions","No AGENTS.md","not found at repo root",
            "Add AGENTS.md: build/test commands, conventions, boundaries agents must not cross");
        else if (agentScore < 100) Gap("medium","agent-instructions","AGENTS.md is thin",
            $"{agents.Length} chars","Expand: commands, architecture map, do-not-touch areas, verification steps");
        cats.Add(new("agent-instructions", agentScore, agents is null ? "missing" : $"{agents.Length} chars"));

        // Tests (20)
        bool tests = Exists("tests","test") || AnyFile("*Test*.cs") || AnyFile("*test*.py")
                     || AnyFile("*_test.go") || AnyFile("*.test.ts") || AnyFile("*Tests.csproj");
        bool evals = Exists("lab") && (AnyFile("eval-results*.json",4) || AnyFile("*eval*.py",4));
        int testScore = (tests ? 70 : 0) + (evals ? 30 : 0);
        if (!tests) Gap("high","tests","No discoverable tests","no tests/ dir or test files found",
            "Add a test project agents can run as the deterministic verifier");
        if (!evals) Gap("medium","tests","No eval results/suites found","no eval artifacts under lab/",
            "Record held-out eval suites + results so station gates are measurable");
        cats.Add(new("tests", testScore, $"tests={tests} evals={evals}"));

        // CI (20)
        bool ci = Exists(".github/workflows","azure-pipelines.yml",".azure-pipelines","Jenkinsfile",".gitlab-ci.yml");
        if (!ci) Gap("high","ci","No CI configuration","no workflows/azure-pipelines/Jenkinsfile",
            "Add CI that builds + tests on PR; harness posts evidence, CI decides");
        cats.Add(new("ci", ci ? 100 : 0, ci ? "CI config present" : "missing"));

        // Lint/format (10)
        bool lint = Exists(".editorconfig",".eslintrc.json","eslint.config.js",".prettierrc",
                           "pyproject.toml",".golangci.yml","Directory.Build.props");
        if (!lint) Gap("medium","lint-format","No lint/format config","none found",
            "Add .editorconfig / linter config so mechanical fixes are deterministic");
        cats.Add(new("lint-format", lint ? 100 : 0, lint ? "present" : "missing"));

        // Docs (10)
        var readme = ReadFirst("README.md");
        bool docsDir = Exists("docs");
        int docScore = (readme is { Length: > 500 } ? 60 : readme is not null ? 30 : 0) + (docsDir ? 40 : 0);
        if (readme is null) Gap("medium","docs","No README.md","missing","Add README: what, build, test, architecture");
        if (!docsDir) Gap("low","docs","No docs/ directory","missing","Add docs/ for design + phase results");
        cats.Add(new("docs", docScore, $"readme={(readme?.Length ?? 0)} chars docsDir={docsDir}"));

        // Repo hygiene (10)
        bool git = Exists(".git");
        bool license = Exists("LICENSE","LICENSE.md","LICENSE.txt");
        bool gitignore = Exists(".gitignore");
        int hyg = (git ? 50 : 0) + (license ? 25 : 0) + (gitignore ? 25 : 0);
        if (!git) Gap("high","hygiene","Not a git repository","no .git","git init; harness diffs/approvals bind to commit hashes");
        if (!license) Gap("low","hygiene","No LICENSE","missing","Add a license; required before publishing model/code");
        if (!gitignore) Gap("low","hygiene","No .gitignore","missing","Add .gitignore for build outputs/secrets");
        cats.Add(new("hygiene", hyg, $"git={git} license={license} gitignore={gitignore}"));

        // Harness config (10)
        bool spindle = Exists(".spindle/config.json","config/provider-registry.json","config/model-registry.json");
        if (!spindle) Gap("medium","harness-config","No harness config","no .spindle/config.json or config registries",
            "Run setup wizard: provider registry, model registry, project profile");
        cats.Add(new("harness-config", spindle ? 100 : 0, spindle ? "present" : "missing"));

        // Weighted overall: agent 20, tests 20, ci 20, lint 10, docs 10, hygiene 10, harness 10
        var weights = new Dictionary<string,int>
        { ["agent-instructions"]=20,["tests"]=20,["ci"]=20,["lint-format"]=10,
          ["docs"]=10,["hygiene"]=10,["harness-config"]=10 };
        int overall = (int)Math.Round(cats.Sum(c => c.Score * weights[c.Category]) / 100.0);

        var sevRank = new Dictionary<string,int>{{"high",0},{"medium",1},{"low",2}};
        gaps = gaps.OrderBy(g => sevRank[g.Severity]).ThenBy(g => g.Category).ToList();
        return new ReadinessReport(root, overall, cats, gaps);
    }
}
