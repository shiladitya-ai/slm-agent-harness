using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

public sealed record MemoryChunk(string Source, string Text, float[] Vector);
public sealed record MemoryHit(string Source, string Text, double Score);

/// Phase 2 memory/RAG v0: Ollama embeddings (nomic-embed-text), JSON-file
/// vector store, cosine search. Qdrant/SQLite replace the store later
/// behind this same interface; CPU-friendly, zero external dependencies.
public sealed class MemoryStore(string indexPath, string ollamaBase = "http://localhost:11434",
    string embedModel = "nomic-embed-text")
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private List<MemoryChunk> _chunks = [];

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { model = embedModel, prompt = text });
        using var resp = await _http.PostAsync($"{ollamaBase}/api/embeddings",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("embedding").EnumerateArray().Select(e => e.GetSingle()).ToArray();
    }

    public async Task<int> IndexDirectoryAsync(string root, CancellationToken ct)
    {
        _chunks = [];
        foreach (var file in Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(".git")))
        {
            var text = await File.ReadAllTextAsync(file, ct);
            foreach (var chunk in Chunk(text, 1200))
                _chunks.Add(new MemoryChunk(Path.GetRelativePath(root, file), chunk,
                    await EmbedAsync(chunk, ct)));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
        await File.WriteAllTextAsync(indexPath, JsonSerializer.Serialize(_chunks), ct);
        return _chunks.Count;
    }

    public async Task<List<MemoryHit>> SearchAsync(string query, int topK, CancellationToken ct)
    {
        if (_chunks.Count == 0)
        {
            if (!File.Exists(indexPath))
                throw new InvalidOperationException(
                    "Memory index is empty. Click 'Index docs' (or run: spindle rag-index .) first.");
            _chunks = JsonSerializer.Deserialize<List<MemoryChunk>>(
                await File.ReadAllTextAsync(indexPath, ct)) ?? [];
        }
        var q = await EmbedAsync(query, ct);
        return _chunks.Select(c => new MemoryHit(c.Source, c.Text, Cosine(q, c.Vector)))
            .OrderByDescending(h => h.Score).Take(topK).ToList();
    }

    private static IEnumerable<string> Chunk(string text, int size)
    {
        for (var i = 0; i < text.Length; i += size)
            yield return text.Substring(i, Math.Min(size, text.Length - i));
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length && i < b.Length; i++)
        { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb) + 1e-9);
    }
}
