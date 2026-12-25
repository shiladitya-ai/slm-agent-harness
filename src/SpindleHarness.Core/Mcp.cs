using System.Diagnostics;
using System.Text.Json;

namespace SpindleHarness.Core;

/// Minimal MCP (Model Context Protocol) over stdio JSON-RPC 2.0, no external
/// dependencies. Server exposes harness tools; client spawns any MCP server.
/// Protocol: initialize -> notifications/initialized -> tools/list -> tools/call.
public static class McpServer
{
    public static async Task RunAsync(string workspaceRoot, CancellationToken ct)
    {
        string? line;
        while ((line = await Console.In.ReadLineAsync(ct)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var method = root.GetProperty("method").GetString();
            var hasId = root.TryGetProperty("id", out var id);
            object? result = method switch
            {
                "initialize" => new
                {
                    protocolVersion = "2024-11-05",
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "spindle-harness", version = "0.1.0" },
                },
                "tools/list" => new { tools = Tools() },
                "tools/call" => await CallToolAsync(root.GetProperty("params"), workspaceRoot, ct),
                _ => null,
            };
            if (!hasId) continue; // notification
            var response = result is null
                ? JsonSerializer.Serialize(new { jsonrpc = "2.0", id = id.Clone(), error = new { code = -32601, message = $"Method not found: {method}" } })
                : JsonSerializer.Serialize(new { jsonrpc = "2.0", id = id.Clone(), result });
            Console.Out.WriteLine(response);
            Console.Out.Flush();
        }
    }

    private static object[] Tools() =>
    [
        Tool("read_file", "Read a text file inside the workspace (read-only).", "path"),
        Tool("list_dir", "List entries in a workspace directory (read-only).", "path"),
        Tool("run_build", "Run dotnet build on a project inside the workspace; returns success + output.", "project"),
        Tool("search_memory", "Semantic search over indexed workspace docs (RAG). Use for questions about docs, scores, architecture.", "query"),
    ];

    private static object Tool(string name, string description, string arg) => new
    {
        name, description,
        inputSchema = new
        {
            type = "object",
            properties = new Dictionary<string, object> { [arg] = new { type = "string" } },
            required = new[] { arg },
        },
    };

    private static async Task<object> CallToolAsync(JsonElement @params, string workspaceRoot, CancellationToken ct)
    {
        var name = @params.GetProperty("name").GetString();
        var args = @params.GetProperty("arguments");
        try
        {
            var text = name switch
            {
                "read_file" => await File.ReadAllTextAsync(SafePath(workspaceRoot, args.GetProperty("path").GetString()!), ct),
                "list_dir" => string.Join("\n", Directory.EnumerateFileSystemEntries(
                    SafePath(workspaceRoot, args.GetProperty("path").GetString()!)).Select(Path.GetFileName)),
                "run_build" => await BuildTextAsync(SafePath(workspaceRoot, args.GetProperty("project").GetString()!), ct),
                "search_memory" => await SearchMemoryTextAsync(workspaceRoot, args.GetProperty("query").GetString()!, ct),
                _ => throw new InvalidOperationException($"Unknown tool: {name}"),
            };
            return new { content = new[] { new { type = "text", text } }, isError = false };
        }
        catch (Exception ex)
        {
            return new { content = new[] { new { type = "text", text = ex.Message } }, isError = true };
        }
    }

    private static async Task<string> SearchMemoryTextAsync(string workspaceRoot, string query, CancellationToken ct)
    {
        var store = new MemoryStore(Path.Combine(workspaceRoot, ".spindle", "memory-index.json"));
        var hits = await store.SearchAsync(query, 5, ct);
        return string.Join("\n---\n", hits.Select(h =>
            $"[{h.Score:F3}] {h.Source}\n{h.Text[..Math.Min(600, h.Text.Length)]}"));
    }

    private static async Task<string> BuildTextAsync(string project, CancellationToken ct)
    {
        var r = await Verifier.DotnetBuildAsync(project, ct);
        return $"success={r.Success}\n{r.Output}";
    }

    /// Workspace jail: resolved path must stay under the root.
    private static string SafePath(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Path escapes workspace root");
        return full;
    }
}

public sealed class McpClient(string command, string arguments) : IDisposable
{
    private Process? _proc;
    private int _nextId;

    public async Task<JsonElement> RequestAsync(string method, object? @params, CancellationToken ct)
    {
        _proc ??= Start();
        var id = ++_nextId;
        var payload = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params });
        await _proc.StandardInput.WriteLineAsync(payload.AsMemory(), ct);
        await _proc.StandardInput.FlushAsync(ct);
        while (true)
        {
            var line = await _proc.StandardOutput.ReadLineAsync(ct)
                ?? throw new InvalidOperationException("MCP server closed stdout");
            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.TryGetProperty("id", out var rid) && rid.GetInt32() == id)
            {
                if (doc.RootElement.TryGetProperty("error", out var err))
                    throw new InvalidOperationException($"MCP error: {err}");
                return doc.RootElement.GetProperty("result").Clone();
            }
        }
    }

    public async Task NotifyAsync(string method, CancellationToken ct)
    {
        _proc ??= Start();
        await _proc.StandardInput.WriteLineAsync(
            JsonSerializer.Serialize(new { jsonrpc = "2.0", method }).AsMemory(), ct);
        await _proc.StandardInput.FlushAsync(ct);
    }

    public async Task<JsonElement> InitializeAsync(CancellationToken ct)
    {
        var result = await RequestAsync("initialize", new
        {
            protocolVersion = "2024-11-05",
            capabilities = new { },
            clientInfo = new { name = "spindle-harness", version = "0.1.0" },
        }, ct);
        await NotifyAsync("notifications/initialized", ct);
        return result;
    }

    private Process Start()
    {
        // Windows: npx/uvx are .cmd shims; Process.Start needs the extension
        // or cmd.exe. Resolve explicitly and fail with an actionable message.
        var exe = command;
        if (OperatingSystem.IsWindows() && !Path.HasExtension(exe))
        {
            foreach (var ext in new[] { ".cmd", ".exe", ".bat" })
            {
                var found = (Environment.GetEnvironmentVariable("PATH") ?? "")
                    .Split(';').Select(d => Path.Combine(d.Trim(), exe + ext))
                    .FirstOrDefault(File.Exists);
                if (found is not null) { exe = found; break; }
            }
        }
        try
        {
            return Process.Start(new ProcessStartInfo(exe, arguments)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, UseShellExecute = false,
            })!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException(
                $"'{command}' not found on PATH. Marketplace MCP servers need their runtime: " +
                "npx servers need Node.js (winget install OpenJS.NodeJS.LTS), uvx servers need uv " +
                "(winget install astral-sh.uv). The built-in spindle server needs neither.");
        }
    }

    public void Dispose()
    {
        try { _proc?.Kill(entireProcessTree: true); } catch { /* already gone */ }
        _proc?.Dispose();
    }
}
