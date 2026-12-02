# Logging (deprecated in `2026-07-28`)

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #15. MCP logging lets a server send `notifications/message` log lines to the client.
`2026-07-28` deprecates it (SEP-2577) and changes how a client asks for it:

| Revision | How the client asks for log lines |
|---|---|
| `2026-07-28` (stateless) | Per request, with `_meta` `io.modelcontextprotocol/logLevel`. No key, no log lines. `logging/setLevel` is rejected |
| `2025-11-25` (stateful session) and stdio | Once per session, with `logging/setLevel` |

The recommended replacement is ordinary server-side logging, such as stderr in stdio mode or
OpenTelemetry logs, so this feature does both.

## Server behavior (MCP C# SDK 2.4.0)

`Features:Logging` (on by default) registers `import_records(count = 6)`. It "imports" synthetic
records and logs as it goes:

| Event | .NET level | MCP level |
|---|---|---|
| Each imported record | `Debug` | `debug` |
| Each skipped record (every third one has no email address) | `Warning` | `warning` |
| The summary | `Information` | `info` |

The result says which level, if any, the client asked for.

Every event goes to the server's own logs:

- The console, or stderr in `--stdio` mode.
- OpenTelemetry logs, with formatted messages. `McpShowcase.ServiceDefaults` exports them over
  OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (Aspire sets it).

An event also goes to the client as `notifications/message` when it's at or above the level the
client asked for. `Logging/ClientLogger.cs` does this. It's an `ILogger` that:

- Reads the level from the request's `_meta` (`JsonRpcRequest.Context.LogLevel`), or from
  `logging/setLevel` (`McpServer.LoggingLevel`) for legacy sessions.
- Maps .NET levels to MCP levels (`Trace` and `Debug` become `debug`, `Information` becomes `info`).
- Sends without blocking the tool, but chains the sends so they arrive in order. The tool awaits
  `FlushAsync()` before returning, because on a stateless request the response stream closes with
  the result and later notifications would be lost.

The SDK's own `AsClientLoggerProvider()` isn't used: in 2.4.0 it only reads
`McpServer.LoggingLevel`, so it sends nothing on `2026-07-28` requests. The SDK client also strips
`_meta` logLevel on `2026-07-28` sessions, so no SDK client can ask for log lines. Both are tracked
in #75. The logging APIs are marked obsolete (`MCP9005`), and the feature's files suppress that
diagnostic on purpose.

### Tests

`tests/McpShowcase.Tests/LoggingTests.cs`:

| Test | What it proves |
|---|---|
| `ModernRequest_WithMetaLogLevel_SendsOnlyThatLevelAndAbove` | With `_meta` logLevel `warning` (added on the wire, see #75), only the two warnings arrive, and the server sends them in order, before the result |
| `ModernRequest_WithoutLogLevel_SendsNothing` | A `2026-07-28` request without the key gets no log lines |
| `LegacyClient_UsesSetLevel` | A `2025-11-25` client that sets `info` gets the warning and the summary, not the debug lines |
| `EveryEvent_ReachesServerLogs` | The events reach OpenTelemetry logs whatever the client asked for |

## Copilot surface behavior

| Surface | Version | Asks for log lines | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | No. It sent no `_meta` logLevel and no `logging/setLevel`, so the server sent none and Copilot showed none | **Not used** | Capture below, 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

Copilot was asked to call `import_records` with `count=6` and say whether it saw any log messages.
The tool returned:

```
Imported 4 of 6 record(s); 2 skipped. Log notifications: none were sent to this client.
```

Copilot answered "I saw no server log messages." The server's console log had the same events:

```
Skipped record 3: it has no email address.
Skipped record 6: it has no email address.
Import finished: 4 imported, 2 skipped.
```

So with Copilot CLI, server-side logs (console, stderr or OpenTelemetry) are where these events
show up.

### Replay steps for untested surfaces

1. Start the server (`Features:Logging` is on).
2. Ask the client to call `import_records`.
3. Record what the result says about log notifications, and whether the client shows log lines
   anywhere (chat, an output panel, a log file). If the client has a log-level setting, change it
   and repeat.

## Limitations

- Logging is deprecated. New servers should rely on server-side logs and OpenTelemetry.
- Log lines go only to the request that produced them. On `2026-07-28` there's no channel for
  logs that aren't tied to a request.
