using System.Net.Http.Json;
using System.Text.Json;

namespace SpindleHarness.Core;

/// Model gateway contract: providers are replaceable behind this interface.
/// Phase 0 defaults baked in: thinking off, 16K context, token cap,
/// schema-constrained structured output (tool JSON 3/3 only with schema).
public interface IModelGateway
{
    Task<string> CompleteStructuredAsync(string systemPrompt, string userPrompt, JsonElement schema, int maxTokens, CancellationToken ct);
}

public sealed class OllamaGateway(string baseUrl = "http://localhost:11434", string model = "qwen3:4b") : IModelGateway
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public async Task<string> CompleteStructuredAsync(string systemPrompt, string userPrompt, JsonElement schema, int maxTokens, CancellationToken ct)
    {
        var payload = new
        {
            model,
            stream = false,
            think = false,
            format = schema,
            options = new { num_ctx = 16384, temperature = 0.2, num_predict = maxTokens },
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
        };
        using var resp = await Http.PostAsJsonAsync($"{baseUrl}/api/chat", payload, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("message").GetProperty("content").GetString()
               ?? throw new InvalidOperationException("Empty model response");
    }
}
