using System.Text.Json;

namespace SpindleHarness.Core;

public sealed record ReviewFinding(string Severity, string Category, string Title, string Evidence, string Fix, string Test);
public sealed record ReviewResult(RunState FinalState, IReadOnlyList<ReviewFinding> Findings, string Detail);

/// Station 2: principal code review. Read-only: the model proposes
/// severity-ranked findings in a schema; the harness validates shape and
/// severity vocabulary, traces everything, writes nothing.
public sealed class CodeReviewStation(IModelGateway model, TraceWriter trace, Budget budget)
{
    private const string SystemPrompt =
        "You are a principal engineer doing a code review in an agent harness. " +
        "Reply ONLY with the JSON object matching the schema. Findings ranked by severity: " +
        "critical (security/data-loss/correctness), high (reliability/performance/concurrency), " +
        "medium (maintainability/API misuse), low (style/naming). Categories: security, correctness, " +
        "concurrency, performance, reliability, maintainability. Each finding: one-line title, " +
        "evidence quoting the code, concrete fix, and a test that would catch it. " +
        "Report only real defects; do not invent issues. No explanations outside the JSON.";

    private static readonly JsonElement Schema = JsonDocument.Parse("""
        {"type":"object","properties":{"findings":{"type":"array","items":{
          "type":"object","properties":{
            "severity":{"type":"string","enum":["critical","high","medium","low"]},
            "category":{"type":"string","enum":["security","correctness","concurrency","performance","reliability","maintainability"]},
            "title":{"type":"string"},"evidence":{"type":"string"},
            "fix":{"type":"string"},"test":{"type":"string"}},
          "required":["severity","category","title","evidence","fix","test"]}}},
         "required":["findings"]}
        """).RootElement.Clone();

    public async Task<ReviewResult> RunAsync(string filePath, CancellationToken ct)
    {
        trace.Event("review_started", new { filePath });
        var source = await File.ReadAllTextAsync(filePath, ct);
        var prompt = $"Review this C# file ({Path.GetFileName(filePath)}):\n```csharp\n{source}\n```";
        string raw;
        try
        {
            budget.ConsumeModelCall();
            raw = await model.CompleteStructuredAsync(SystemPrompt, prompt, Schema, budget.MaxOutputTokensPerCall, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or BudgetExceededException)
        {
            trace.Event("review_failed", new { error = ex.Message });
            return new ReviewResult(RunState.Failed, [], $"Model call failed: {ex.Message} (is Ollama running?)");
        }
        var findings = new List<ReviewFinding>();
        try
        {
            using var doc = JsonDocument.Parse(raw);
            foreach (var f in doc.RootElement.GetProperty("findings").EnumerateArray())
                findings.Add(new ReviewFinding(
                    f.GetProperty("severity").GetString() ?? "low",
                    f.GetProperty("category").GetString() ?? "maintainability",
                    f.GetProperty("title").GetString() ?? "",
                    f.GetProperty("evidence").GetString() ?? "",
                    f.GetProperty("fix").GetString() ?? "",
                    f.GetProperty("test").GetString() ?? ""));
        }
        catch (Exception ex)
        {
            trace.Event("review_parse_failed", new { error = ex.Message });
            return new ReviewResult(RunState.Failed, [], $"Unparseable review: {ex.Message}");
        }
        var rank = new Dictionary<string, int> { ["critical"] = 0, ["high"] = 1, ["medium"] = 2, ["low"] = 3 };
        findings.Sort((a, b) => rank.GetValueOrDefault(a.Severity, 9).CompareTo(rank.GetValueOrDefault(b.Severity, 9)));
        trace.Event("review_finished", new { count = findings.Count, findings });
        return new ReviewResult(RunState.Completed, findings, $"{findings.Count} finding(s)");
    }
}
