using System.Text.Json;

namespace SpindleHarness.Core;

/// Append-only JSONL trace: every run replayable from its trace file.
public sealed class TraceWriter(string path)
{
    private readonly string _runId = Guid.NewGuid().ToString("n")[..12];
    public string RunId => _runId;
    public void Event(string kind, object data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var line = JsonSerializer.Serialize(new { ts = DateTimeOffset.UtcNow, run = _runId, kind, data });
        File.AppendAllText(path, line + "\n");
    }
}
