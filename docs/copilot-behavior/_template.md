# Behavior evidence template

Copy this section into a feature's `docs/copilot-behavior/*.md` page whenever you record how a
client surface behaves. Record only what you observed. If you couldn't run a surface, mark it
**Untested**, say why, and list the replay steps.

```markdown
### <Surface> <version> findings (<YYYY-MM-DD>)

| Field | Value |
|---|---|
| SDK / package version | ModelContextProtocol 2.4.0 |
| Protocol revision | 2026-07-28 (or as negotiated) |
| Client surface / version | Copilot CLI 1.0.118 |
| Date | YYYY-MM-DD |
| Invocation | Exact command or prompt, with config snippet |
| Expected | What the spec or server should cause |
| Observed | What the client actually did (quote output) |
| Evidence | Link or inline capture (transcript, proxy log, screenshot) |
| Support status | Supported / Partially supported / Not supported / Untested |
```

## Replay instructions

1. Start the server in the mode the scenario needs (see [connect-copilot.md](../connect-copilot.md)):
   `dotnet run --project src/McpShowcase.Server` for HTTP, or let the client launch stdio.
2. Connect the client with the checked-in `.mcp.json` / `.vscode/mcp.json`, or with a
   `--additional-mcp-config` snippet.
3. Run the invocation exactly as recorded, and capture the client output. For wire-level claims,
   also capture a proxy log or server log.
4. Fill in every field. If the run isn't possible, set the status to **Untested** and give the
   reason.

## Status meanings

- **Supported**: the surface handled the feature as the spec describes.
- **Partially supported**: some aspects work and others are dropped or differ. List which.
- **Not supported**: the surface ignored or rejected the feature.
- **Untested**: no capture exists yet.

Tests that use the SDK's own client (`tests/McpShowcase.Tests`) prove protocol behavior only.
They are never evidence of how a Copilot surface behaves.

## Deterministic local smoke path

`dotnet test --project tests/McpShowcase.Tests` runs every protocol check in-process, with no
cloud credentials. Set `MCP_TEST_PROTOCOL_VERSION=2025-11-25` to rerun the suite against the older
revision.
