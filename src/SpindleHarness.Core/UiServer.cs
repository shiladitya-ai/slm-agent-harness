using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

/// Interface v1: market-standard dashboard (sidebar, Dashboard / Tasks /
/// Terminal / Results / Memory / Stations views) served by the harness.
/// Page lives in ui/index.html (editable, hot-reloaded per request);
/// APIs are the contract the React control plane will consume later.
/// Terminal is a whitelist of harness commands, never arbitrary shell.
public static class UiServer
{
    public sealed record Handlers(
        Func<string, Task<string>> RunAgent,
        Func<string, Task<object>> RagSearch,
        Func<Task<int>> RagIndex);

    public static async Task RunAsync(string workspace, int port, Handlers handlers, CancellationToken ct)
    {
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        Console.WriteLine($"SpindleHarness UI: http://localhost:{port}/  (Ctrl+C to stop)");
        while (!ct.IsCancellationRequested)
        {
            var ctx = await listener.GetContextAsync();
            _ = Task.Run(async () =>
            {
                try { await HandleAsync(ctx, workspace, port, handlers, ct); }
                catch (Exception ex) { try { await WriteAsync(ctx, 500, "application/json",
                    JsonSerializer.Serialize(new { error = ex.Message })); } catch { } }
            }, ct);
        }
    }

    private static async Task HandleAsync(HttpListenerContext ctx, string workspace, int port, Handlers h, CancellationToken ct)
    {
        var path = ctx.Request.Url!.AbsolutePath;
        if (ctx.Request.HttpMethod == "POST")
        {
            var origin = ctx.Request.Headers["Origin"];
            var originOk = origin is null || origin == $"http://localhost:{port}" || origin == $"http://127.0.0.1:{port}";
            var typeOk = (ctx.Request.ContentType ?? "").StartsWith("application/json");
            if (!originOk || !typeOk)
            {
                await WriteAsync(ctx, 403, "application/json", "{\"error\":\"forbidden origin or content type\"}");
                return;
            }
        }
        switch (path)
        {
            case "/api/status":
                await JsonAsync(ctx, new
                {
                    baselines = new { repair = "45/50", review = "5/10", toolJson = "3/3" },
                    stations = new[]
                    {
                        new { name = "Build-break repair", detail = "Patch behind hash-bound approval; dotnet build verifies.", state = "45/50" },
                        new { name = "Code review", detail = "Severity-rubric findings, schema-constrained.", state = "5/10" },
                        new { name = "Agent loop", detail = "Model chooses MCP tools; loop guard + force-final.", state = "guarded" },
                        new { name = "Memory / RAG", detail = "Embeddings + cosine search over docs.", state = "v0" },
                    },
                    traces = TraceNames(workspace),
                });
                break;
            case "/api/agent" when ctx.Request.HttpMethod == "POST":
                await JsonAsync(ctx, new { answer = await h.RunAgent(await BodyFieldAsync(ctx, "task", ct)) });
                break;
            case "/api/rag" when ctx.Request.HttpMethod == "POST":
                await JsonAsync(ctx, await h.RagSearch(await BodyFieldAsync(ctx, "query", ct)));
                break;
            case "/api/terminal" when ctx.Request.HttpMethod == "POST":
                await JsonAsync(ctx, new { output = await TerminalAsync(
                    await BodyFieldAsync(ctx, "command", ct), workspace, h, ct) });
                break;
            case "/api/trace":
                var name = Path.GetFileName(ctx.Request.QueryString["name"] ?? "");
                var file = Path.Combine(workspace, ".spindle", name);
                var lines = File.Exists(file) ? await File.ReadAllLinesAsync(file, ct) : ["trace not found"];
                await JsonAsync(ctx, new { lines });
                break;
            default:
                var pagePath = Path.Combine(workspace, "ui", "index.html");
                await WriteAsync(ctx, 200, "text/html", File.Exists(pagePath)
                    ? await File.ReadAllTextAsync(pagePath, ct) : "<h1>ui/index.html missing</h1>");
                break;
        }
    }

    private static string[] TraceNames(string workspace)
    {
        var dir = Path.Combine(workspace, ".spindle");
        return Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.jsonl").Select(f => Path.GetFileName(f)!)
                .OrderByDescending(x => x).Take(30).ToArray()
            : [];
    }

    private static async Task<string> TerminalAsync(string command, string workspace, Handlers h, CancellationToken ct)
    {
        var selfDll = System.Reflection.Assembly.GetEntryAssembly()!.Location;
        return command switch
        {
            "status" => $"repair 45/50 · review 5/10 · tool JSON 3/3\ntraces: {string.Join(", ", TraceNames(workspace).Take(5))}",
            "build" => await ShellAsync("dotnet", "build src/SpindleHarness.Cli", workspace, ct),
            "mcp-list" => await ShellAsync("dotnet", $"\"{selfDll}\" mcp-list dotnet \"{selfDll}\" mcp-server .", workspace, ct),
            "rag-index" => $"Indexed {await h.RagIndex()} chunks.",
            _ => $"command not allowed: {command}",
        };
    }

    private static async Task<string> ShellAsync(string exe, string args, string cwd, CancellationToken ct)
    {
        using var proc = Process.Start(new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = cwd, RedirectStandardOutput = true,
            RedirectStandardError = true, UseShellExecute = false,
        })!;
        var stdout = proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (await stdout) + (await stderr);
    }

    private static async Task<string> BodyFieldAsync(HttpListenerContext ctx, string field, CancellationToken ct)
    {
        using var reader = new StreamReader(ctx.Request.InputStream);
        using var doc = JsonDocument.Parse(await reader.ReadToEndAsync(ct));
        return doc.RootElement.TryGetProperty(field, out var v) ? v.GetString() ?? "" : "";
    }

    private static Task JsonAsync(HttpListenerContext ctx, object value) =>
        WriteAsync(ctx, 200, "application/json",
            JsonSerializer.Serialize(value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

    private static async Task WriteAsync(HttpListenerContext ctx, int status, string type, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = type + "; charset=utf-8";
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }
}
