using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

/// Control plane with story navigation (Phase 4e): Home / Work / Factory /
/// Brain / Connect, detail behind the story item that owns it.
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
        if (ctx.Request.HttpMethod == "POST" &&
            !IsPostAllowed(ctx.Request.Headers["Origin"], ctx.Request.ContentType, port))
        {
            await WriteAsync(ctx, 403, "application/json", "{\"error\":\"forbidden origin or content type\"}");
            return;
        }
        switch (path)
        {
            case "/api/status":
                await JsonAsync(ctx, new
                {
                    baselines = new { repair = "50/50", review = "9/10", toolJson = "3/3" },
                    stations = new[]
                    {
                        new { name = "Build-break repair", detail = "Patch behind hash-bound approval; dotnet build verifies.", state = "50/50 tuned" },
                        new { name = "Code review", detail = "Severity-rubric findings, schema-constrained.", state = "9/10 tuned" },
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
            case "/api/config" when ctx.Request.HttpMethod == "GET":
                await JsonAsync(ctx, HarnessConfig.Load(workspace));
                break;
            case "/api/config" when ctx.Request.HttpMethod == "POST":
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                var cfg = JsonSerializer.Deserialize<HarnessConfig>(await reader.ReadToEndAsync(ct),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new HarnessConfig();
                cfg.Save(workspace);
                await JsonAsync(ctx, new { saved = true, routerMode = cfg.RouterMode, localModel = cfg.LocalModel });
                break;
            }
            case "/api/commands":
                await JsonAsync(ctx, new { commands = Commands });
                break;
            case "/api/mcp/marketplace":
                await JsonAsync(ctx, new { servers = Marketplace });
                break;
            case "/api/mcp/test" when ctx.Request.HttpMethod == "POST":
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                using var doc = JsonDocument.Parse(await reader.ReadToEndAsync(ct));
                var cmd = doc.RootElement.GetProperty("command").GetString() ?? "";
                var args = doc.RootElement.TryGetProperty("args", out var a) ? a.GetString() ?? "" : "";
                using var client = new McpClient(cmd, args);
                var init = await client.InitializeAsync(ct);
                var tools = await client.RequestAsync("tools/list", null, ct);
                await JsonAsync(ctx, new { server = init.GetRawText(), tools = tools.GetRawText() });
                break;
            }
            case "/api/memory/status":
            {
                var index = Path.Combine(workspace, ".spindle", "memory-index.json");
                var cfg = HarnessConfig.Load(workspace);
                int chunks = 0; string[] sources = [];
                if (File.Exists(index))
                {
                    using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(index, ct));
                    chunks = doc.RootElement.GetArrayLength();
                    sources = doc.RootElement.EnumerateArray()
                        .Select(e => e.GetProperty("Source").GetString() ?? "")
                        .Distinct().OrderBy(x => x).ToArray();
                }
                await JsonAsync(ctx, new
                {
                    indexed = File.Exists(index), chunks, sources,
                    embedModel = cfg.EmbedModel, store = ".spindle/memory-index.json",
                    episodicTraces = TraceNames(workspace).Length,
                });
                break;
            }
            case "/api/memory/clear" when ctx.Request.HttpMethod == "POST":
            {
                var index = Path.Combine(workspace, ".spindle", "memory-index.json");
                if (File.Exists(index)) File.Delete(index);
                await JsonAsync(ctx, new { cleared = true });
                break;
            }
            case "/api/trace":
                var name = Path.GetFileName(ctx.Request.QueryString["name"] ?? "");
                var file = Path.Combine(workspace, ".spindle", name);
                var lines = File.Exists(file) ? await File.ReadAllLinesAsync(file, ct) : ["trace not found"];
                await JsonAsync(ctx, new { lines });
                break;
            case "/api/home" when ctx.Request.HttpMethod == "GET":
                await JsonAsync(ctx, StorySummary.Home(workspace));
                break;
            case "/api/stations" when ctx.Request.HttpMethod == "GET":
                await JsonAsync(ctx, StorySummary.Stations());
                break;
            case "/api/connect" when ctx.Request.HttpMethod == "GET":
                await JsonAsync(ctx, StorySummary.Connect(workspace));
                break;
            case "/api/tickets" when ctx.Request.HttpMethod == "GET":
                await JsonAsync(ctx, WorkQueue.List(workspace));
                break;
            case var _ when path.StartsWith("/api/tickets/", StringComparison.Ordinal):
                await TicketRouteAsync(ctx, workspace, path, ct);
                break;
            default:
                var pagePath = Path.Combine(workspace, "ui", "index.html");
                await WriteAsync(ctx, 200, "text/html", File.Exists(pagePath)
                    ? await File.ReadAllTextAsync(pagePath, ct) : "<h1>ui/index.html missing</h1>");
                break;
        }
    }

    /// POST guard from the UI security audit: loopback same-origin (or no
    /// Origin, e.g. curl) and JSON content type only. Foreign-origin or
    /// non-JSON POSTs are rejected before any handler runs.
    public static bool IsPostAllowed(string? origin, string? contentType, int port)
    {
        var originOk = origin is null
            || origin == $"http://localhost:{port}"
            || origin == $"http://127.0.0.1:{port}";
        var typeOk = (contentType ?? "").StartsWith("application/json");
        return originOk && typeOk;
    }

    /// Phase 4d Work queue API over durable tickets:
    /// GET  /api/tickets                  list + bucket counts
    /// GET  /api/tickets/<id>             full ticket + ribbon + packets
    /// POST /api/tickets/<id>/assess      deterministic entry assessment
    /// POST /api/tickets/<id>/resume      resume report from ticket alone
    /// POST /api/tickets/<id>/triage      triage station (Phase 4g)
    /// POST /api/tickets/<id>/spec        spec draft (Phase 4h)
    /// GET  /api/tickets/<id>/spec        view spec markdown + hash
    /// POST /api/tickets/<id>/spec-approve  hash-bound plan approval
    /// POST /api/tickets/<id>/spec-sendback send-back, packet superseded
    /// POST /api/tickets/<id>/implement   implement in sandbox (Phase 4i)
    /// POST /api/tickets/<id>/testgen     test generation in sandbox (Phase 4j)
    private static async Task TicketRouteAsync(
        HttpListenerContext ctx, string workspace, string path, CancellationToken ct)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // parts: ["api", "tickets", "<id>", ("assess"|"resume")?]
        if (parts.Length is < 3 or > 4)
        {
            await WriteAsync(ctx, 404, "application/json", "{\"error\":\"not found\"}");
            return;
        }
        var id = Uri.UnescapeDataString(parts[2]);
        var action = parts.Length == 4 ? parts[3] : null;
        try
        {
            if (action is null && ctx.Request.HttpMethod == "GET")
            {
                var detail = WorkQueue.Detail(workspace, id);
                if (detail is null) await NotFoundTicket(ctx, id);
                else await JsonAsync(ctx, detail);
            }
            else if (action == "assess" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                using var doc = JsonDocument.Parse(await reader.ReadToEndAsync(ct));
                var r = doc.RootElement;
                bool Flag(string name) =>
                    r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
                string? Str(string name) =>
                    r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                        ? v.GetString() : null;
                var result = WorkQueue.Assess(workspace, id, new WorkQueue.AssessRequest(
                    Flag("branchDiff"), Flag("ciGreen"), Flag("approvedSpec"),
                    Flag("trivial"), Flag("apply"),
                    Str("diffHash"), Str("specHash"), Str("ciHash")));
                if (result is null) await NotFoundTicket(ctx, id);
                else await JsonAsync(ctx, result);
            }
            else if (action == "triage" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                var body = await reader.ReadToEndAsync(ct);
                var dryRun = false; var force = false;
                if (body.Trim().Length > 0)
                {
                    using var doc = JsonDocument.Parse(body);
                    var r = doc.RootElement;
                    dryRun = r.TryGetProperty("dryRun", out var d) &&
                             d.ValueKind == JsonValueKind.True;
                    force = r.TryGetProperty("force", out var f) &&
                            f.ValueKind == JsonValueKind.True;
                }
                var result = await WorkQueue.Triage(workspace, id, dryRun, force, ct);
                if (result is null) await NotFoundTicket(ctx, id);
                else await JsonAsync(ctx, result);
            }
            else if (action == "spec" && ctx.Request.HttpMethod == "GET")
            {
                var view = WorkQueue.SpecView(workspace, id);
                if (view is null) await NotFoundTicket(ctx, id);
                else await JsonAsync(ctx, view);
            }
            else if (action is "spec" or "spec-approve" or "spec-sendback"
                     && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                var body = await reader.ReadToEndAsync(ct);
                var dryRun = false; var force = false;
                string confirm = "", reason = "sent back for revision";
                if (body.Trim().Length > 0)
                {
                    using var doc = JsonDocument.Parse(body);
                    var r = doc.RootElement;
                    dryRun = r.TryGetProperty("dryRun", out var d) &&
                             d.ValueKind == JsonValueKind.True;
                    force = r.TryGetProperty("force", out var f) &&
                            f.ValueKind == JsonValueKind.True;
                    if (r.TryGetProperty("confirm", out var c) &&
                        c.ValueKind == JsonValueKind.String)
                        confirm = c.GetString() ?? "";
                    if (r.TryGetProperty("reason", out var rs) &&
                        rs.ValueKind == JsonValueKind.String)
                        reason = rs.GetString() ?? reason;
                }
                try
                {
                    var result = action switch
                    {
                        "spec" => await WorkQueue.Spec(workspace, id, dryRun, force, ct),
                        "spec-approve" => WorkQueue.SpecApprove(workspace, id, confirm),
                        _ => WorkQueue.SpecSendBack(workspace, id, reason),
                    };
                    if (result is null) await NotFoundTicket(ctx, id);
                    else await JsonAsync(ctx, result);
                }
                catch (InvalidOperationException ex)
                {
                    await JsonAsync(ctx, new { error = ex.Message });
                }
            }
            else if (action == "implement" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                var body = await reader.ReadToEndAsync(ct);
                var dryRun = false;
                if (body.Trim().Length > 0)
                {
                    using var doc = JsonDocument.Parse(body);
                    dryRun = doc.RootElement.TryGetProperty("dryRun", out var d) &&
                             d.ValueKind == JsonValueKind.True;
                }
                try
                {
                    var result = await WorkQueue.Implement(workspace, id, dryRun, ct);
                    if (result is null) await NotFoundTicket(ctx, id);
                    else await JsonAsync(ctx, result);
                }
                catch (InvalidOperationException ex)
                {
                    await JsonAsync(ctx, new { error = ex.Message });
                }
            }
            else if (action == "testgen" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream);
                var body = await reader.ReadToEndAsync(ct);
                var dryRun = false; var force = false;
                if (body.Trim().Length > 0)
                {
                    using var doc = JsonDocument.Parse(body);
                    var r = doc.RootElement;
                    dryRun = r.TryGetProperty("dryRun", out var d) &&
                             d.ValueKind == JsonValueKind.True;
                    force = r.TryGetProperty("force", out var f) &&
                            f.ValueKind == JsonValueKind.True;
                }
                try
                {
                    var result = await WorkQueue.TestGen(workspace, id, dryRun, force, ct);
                    if (result is null) await NotFoundTicket(ctx, id);
                    else await JsonAsync(ctx, result);
                }
                catch (InvalidOperationException ex)
                {
                    await JsonAsync(ctx, new { error = ex.Message });
                }
            }
            else if (action == "resume" && ctx.Request.HttpMethod == "POST")
            {
                var report = WorkQueue.ResumeReport(workspace, id);
                if (report is null) await NotFoundTicket(ctx, id);
                else await JsonAsync(ctx, report);
            }
            else
            {
                await WriteAsync(ctx, 405, "application/json",
                    "{\"error\":\"method not allowed\"}");
            }
        }
        catch (ArgumentException)
        {
            await NotFoundTicket(ctx, id);
        }
    }

    private static Task NotFoundTicket(HttpListenerContext ctx, string id) =>
        WriteAsync(ctx, 404, "application/json",
            JsonSerializer.Serialize(new { error = $"ticket not found: {id}" }));

    private static readonly object[] Commands =
    [
        new { name = "spindle ui .", what = "This control plane (Home / Work / Factory / Brain / Connect story navigation).", when = "Daily driver" },
        new { name = "spindle ticket create . \"<goal>\" --risk medium", what = "Durable ticket work-order; appears in the Work queue (Needs me / Running / Done).", when = "Start factory work" },
        new { name = "spindle work selftest .", what = "Work queue API + UI contract self-test (buckets, assess, resume, origin guard).", when = "Verify Phase 4d" },
        new { name = "spindle agent . \"<task>\"", what = "Agent loop: model chooses MCP tools, harness executes with guards.", when = "Ask questions about a workspace" },
        new { name = "spindle repair <task-dir> [--yes]", what = "Build-break repair station; patch behind hash-bound approval, compiler verifies.", when = "Fix a broken C# project" },
        new { name = "spindle review <file.cs>", what = "Code-review station; severity-rubric findings.", when = "Review a file" },
        new { name = "spindle mcp-server <root>", what = "Expose harness tools (read_file, list_dir, run_build) to any MCP host.", when = "Connect from IDE/other agents" },
        new { name = "spindle mcp-list <server...>", what = "List tools of any MCP server.", when = "Verify an MCP connection" },
        new { name = "spindle mcp-call <tool> <json> <server...>", what = "Call one MCP tool directly.", when = "Debug a tool" },
        new { name = "spindle rag-index . / rag-query . \"<q>\"", what = "Index docs into memory; semantic search.", when = "Ground answers in your docs" },
    ];

    /// Curated well-known MCP servers (stdio). Install = the command to
    /// register in Models/MCP config; Node (npx) or Python (uvx) required.
    private static readonly object[] Marketplace =
    [
        new { name = "spindle (built-in)", what = "Harness tools: read_file, list_dir, run_build, workspace-jailed.", command = "dotnet", args = "<cli.dll> mcp-server ." },
        new { name = "filesystem", what = "Read/write files under allowed directories (official).", command = "npx", args = "-y @modelcontextprotocol/server-filesystem ." },
        new { name = "github", what = "Repos, issues, PRs via GitHub API (official).", command = "npx", args = "-y @modelcontextprotocol/server-github" },
        new { name = "fetch", what = "Fetch web pages as markdown (official).", command = "uvx", args = "mcp-server-fetch" },
        new { name = "memory", what = "Knowledge-graph persistent memory (official).", command = "npx", args = "-y @modelcontextprotocol/server-memory" },
        new { name = "sequential-thinking", what = "Structured step-by-step reasoning (official).", command = "npx", args = "-y @modelcontextprotocol/server-sequential-thinking" },
        new { name = "playwright", what = "Browser automation (Microsoft).", command = "npx", args = "-y @playwright/mcp" },
        new { name = "postgres / sqlite", what = "Query databases read-only.", command = "npx", args = "-y @modelcontextprotocol/server-postgres <conn>" },
    ];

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
