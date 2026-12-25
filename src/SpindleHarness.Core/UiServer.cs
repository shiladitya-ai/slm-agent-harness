using System.Net;
using System.Text;
using System.Text.Json;

namespace SpindleHarness.Core;

/// Thin interface v0: HttpListener, embedded single-page dashboard.
/// Shows baselines/stations/traces and runs agent tasks via /api/agent.
/// The TypeScript/React control plane replaces this page later; the API
/// shape is the contract.
public static class UiServer
{
    public static async Task RunAsync(string workspace, int port, Func<string, Task<string>> runAgent, CancellationToken ct)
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
                try { await HandleAsync(ctx, workspace, runAgent, ct); }
                catch (Exception ex) { try { await WriteAsync(ctx, 500, "text/plain", ex.Message); } catch { } }
            }, ct);
        }
    }

    private static async Task HandleAsync(HttpListenerContext ctx, string workspace,
        Func<string, Task<string>> runAgent, CancellationToken ct)
    {
        var path = ctx.Request.Url!.AbsolutePath;
        if (path == "/api/status")
        {
            var traces = Directory.Exists(Path.Combine(workspace, ".spindle"))
                ? Directory.EnumerateFiles(Path.Combine(workspace, ".spindle"), "*.jsonl")
                    .Select(Path.GetFileName).OrderByDescending(x => x).Take(20).ToArray()
                : [];
            await WriteAsync(ctx, 200, "application/json", JsonSerializer.Serialize(new
            {
                baselines = new { repair = "45/50 (90%)", review = "5/10 (50%)", toolJson = "3/3" },
                stations = new[] { "build-break repair", "code review", "agent loop (MCP tools)" },
                traces,
            }));
        }
        else if (path == "/api/agent" && ctx.Request.HttpMethod == "POST")
        {
            using var reader = new StreamReader(ctx.Request.InputStream);
            using var doc = JsonDocument.Parse(await reader.ReadToEndAsync(ct));
            var answer = await runAgent(doc.RootElement.GetProperty("task").GetString() ?? "");
            await WriteAsync(ctx, 200, "application/json",
                JsonSerializer.Serialize(new { answer }));
        }
        else await WriteAsync(ctx, 200, "text/html", Page);
    }

    private static async Task WriteAsync(HttpListenerContext ctx, int status, string type, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = type + "; charset=utf-8";
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private const string Page = """
        <!doctype html><html><head><meta charset="utf-8"><title>SLM Agent Harness (SpindleHarness)</title>
        <style>body{font-family:system-ui;margin:2rem;max-width:900px;background:#0f1115;color:#e6e6e6}
        .card{background:#1a1e27;border-radius:12px;padding:1rem 1.25rem;margin:1rem 0}
        input{width:75%;padding:.6rem;border-radius:8px;border:1px solid #444;background:#111;color:#eee}
        button{padding:.6rem 1rem;border-radius:8px;border:0;background:#4f7cff;color:#fff;cursor:pointer}
        pre{white-space:pre-wrap}</style></head><body>
        <h1>SLM Agent Harness <small>(SpindleHarness)</small></h1>
        <p>Agents propose, deterministic systems decide. Local qwen3:4b via Ollama.</p>
        <div class="card"><h2>Baselines</h2><div id="status">loading…</div></div>
        <div class="card"><h2>Run agent task (MCP tools)</h2>
        <input id="task" value="What docs exist and what is the Phase 1 repair score?">
        <button onclick="run()">Run</button><pre id="out"></pre></div>
        <script>
        fetch('/api/status').then(r=>r.json()).then(s=>{
          document.getElementById('status').innerHTML =
          'Repair: <b>'+s.baselines.repair+'</b> · Review: <b>'+s.baselines.review+'</b> · Tool JSON: <b>'+s.baselines.toolJson+'</b>'+
          '<br>Stations: '+s.stations.join(', ')+'<br>Recent traces: '+(s.traces.join(', ')||'none');});
        async function run(){const out=document.getElementById('out');out.textContent='running…';
          const r=await fetch('/api/agent',{method:'POST',headers:{'Content-Type':'application/json'},
          body:JSON.stringify({task:document.getElementById('task').value})});
          out.textContent=(await r.json()).answer;}
        </script></body></html>
        """;
}
