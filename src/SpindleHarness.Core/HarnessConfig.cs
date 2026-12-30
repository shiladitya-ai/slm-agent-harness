using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

/// Control-plane configuration: one place for SLM, router, cloud, MCP.
/// Stored at .spindle/config.json (secrets never stored: cloud key is an
/// environment-variable NAME, resolved at call time).
public sealed class HarnessConfig
{
    /// Phase 3 gate passed 2026-12-28: tuned model is the Brain default.
    public string LocalModel { get; set; } = StorySummary.DefaultLocalModel;
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public int ContextTokens { get; set; } = 16384;
    public string EmbedModel { get; set; } = "nomic-embed-text";
    /// local-only | local-first | cloud-first | shadow
    public string RouterMode { get; set; } = "local-only";
    public string CloudBaseUrl { get; set; } = "https://api.openai.com/v1";
    public string CloudModel { get; set; } = "";
    public string CloudKeyEnv { get; set; } = "OPENAI_API_KEY";
    public List<McpServerConfig> McpServers { get; set; } = [];
    public sealed class McpServerConfig
    {
        public string Name { get; set; } = "";
        public string Command { get; set; } = "";
        public string Args { get; set; } = "";
        public bool Enabled { get; set; } = true;
    }

    public static string PathFor(string workspace) => Path.Combine(workspace, ".spindle", "config.json");
    public static HarnessConfig Load(string workspace)
    {
        var path = PathFor(workspace);
        if (!File.Exists(path)) return new HarnessConfig();
        return JsonSerializer.Deserialize<HarnessConfig>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new HarnessConfig();
    }
    public void Save(string workspace)
    {
        Directory.CreateDirectory(Path.Combine(workspace, ".spindle"));
        File.WriteAllText(PathFor(workspace), JsonSerializer.Serialize(this,
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
    public IModelGateway BuildGateway() => RouterMode switch
    {
        "cloud-first" => new RouterGateway(Cloud(), Local(), cloudFirst: true),
        "local-first" or "shadow" => new RouterGateway(Local(), Cloud(), cloudFirst: false),
        _ => Local(),
    };
    private IModelGateway Local() => new OllamaGateway(OllamaUrl, LocalModel);
    private IModelGateway Cloud() => new OpenAiCompatibleGateway(CloudBaseUrl, CloudModel,
        Environment.GetEnvironmentVariable(CloudKeyEnv) ?? "");
}

/// Any OpenAI-compatible cloud endpoint (OpenAI, Azure OpenAI gateway,
/// OpenRouter, LM Studio...). Structured output via response_format schema.
public sealed class OpenAiCompatibleGateway(string baseUrl, string model, string apiKey) : IModelGateway
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    public async Task<string> CompleteStructuredAsync(string systemPrompt, string userPrompt,
        JsonElement schema, int maxTokens, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException("Cloud model not configured");
        if (string.IsNullOrWhiteSpace(apiKey)) throw new InvalidOperationException("Cloud API key env var not set");
        var body = JsonSerializer.Serialize(new
        {
            model, max_tokens = maxTokens,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
            response_format = new { type = "json_schema",
                json_schema = new { name = "action", schema = schema.Clone() } },
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/chat/completions")
        { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        using var resp = await Http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message")
            .GetProperty("content").GetString() ?? "";
    }
}

/// Router: primary tries first; on failure the secondary escalates.
/// local-first = SLM first, cloud on failure. cloud-first = reverse.
/// Secret-class data must stay local-only (enforced by mode choice).
public sealed class RouterGateway(IModelGateway primary, IModelGateway secondary, bool cloudFirst) : IModelGateway
{
    public async Task<string> CompleteStructuredAsync(string systemPrompt, string userPrompt,
        JsonElement schema, int maxTokens, CancellationToken ct)
    {
        try { return await primary.CompleteStructuredAsync(systemPrompt, userPrompt, schema, maxTokens, ct); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return await secondary.CompleteStructuredAsync(systemPrompt, userPrompt, schema, maxTokens, ct);
        }
    }
}
