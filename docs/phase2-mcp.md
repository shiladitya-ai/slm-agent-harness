# Phase 2 — MCP Client/Server (slice 2)

Minimal Model Context Protocol over stdio JSON-RPC 2.0, zero external
dependencies (`src/SpindleHarness.Core/Mcp.cs`). Handshake:
`initialize` → `notifications/initialized` → `tools/list` → `tools/call`.

## Server

`spindle mcp-server <workspace-root>` exposes read-only tools, jailed to
the workspace root (path-escape rejected):

- `read_file {path}` · `list_dir {path}` · `run_build {project}`

Write tools stay out until they sit behind the same hash-bound approval
as the repair station.

## Client

`McpClient` spawns any MCP server process and speaks the same protocol —
the harness can consume external MCP servers (filesystem, git, docs)
through one contract.

## Try it (self-hosting loop: our client talks to our server)

```powershell
git pull
dotnet build src\SpindleHarness.Cli
$cli = "src\SpindleHarness.Cli\bin\Debug\net10.0\SpindleHarness.Cli.dll"
dotnet $cli mcp-list dotnet $cli mcp-server .
dotnet $cli mcp-call list_dir '{\"path\":\"docs\"}' dotnet $cli mcp-server .
dotnet $cli mcp-call read_file '{\"path\":\"README.md\"}' dotnet $cli mcp-server .
```

Any MCP host (e.g. an IDE or agent framework) can likewise launch
`spindle mcp-server <root>` and use the harness tools.

## Gate / next

Tools listed and called end-to-end over stdio; workspace jail verified
(`../` escape returns isError). Next: wire MCP tools into stations
(model chooses tool via schema-constrained call), then memory/RAG.
