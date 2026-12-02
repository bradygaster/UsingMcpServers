# Progress notifications and cancellation

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #14. Demo code is in `src/McpShowcase.Server/Progress/` (feature flag `Features:Progress`), and tests are in `tests/McpShowcase.Tests/ProgressTests.cs`.

## What the server does (MCP C# SDK 2.4.0)

`long_running_task(steps = 10, stepDelayMs = 3000)` runs for about 30 seconds by default.

- The tool reads the request's `progressToken` from `RequestContext<CallToolRequestParams>` and sends each step with the awaited `McpSession.NotifyProgressAsync`, as a `notifications/progress` message with `progress`, `total` and `message`. If the client sends no token, nothing is sent. The SDK can also bind an `IProgress<ProgressNotificationValue>` parameter, but its `Report` is fire-and-forget: a tool that returns right after its last `Report` can lose that notification to the `tools/call` response, which closes the HTTP response stream (#66).
- The client side has a matching race. The C# SDK's `CallToolAsync(..., IProgress<T>)` disposes its progress handler as soon as the response arrives, so a notification still being dispatched can be dropped. When every notification matters, send your own `progressToken` in `_meta` and register a session-scoped `notifications/progress` handler with `RegisterNotificationHandler`, as `ProgressTests` does (#66).
- The SDK binds a `CancellationToken` parameter. It fires on `notifications/cancelled` (session-based clients) or when the request's HTTP stream closes (stateless `2026-07-28` clients).
- `LongRunningTaskMonitor` records whether each run completed or was cancelled, so tests can observe the server side.

| Test | Asserts |
|---|---|
| `LongRunningTask_ReportsProgressForEveryStep` | Six notifications (1…6), each with `total` 6 and a message. The server sends them in order, but the SDK client can invoke `IProgress` callbacks concurrently, so callers must not rely on arrival order (#57). |
| `Cancelling_StopsTheToolWithinOneSecond` | Cancelling the client token after the first notification ends the server-side run, recorded as cancelled, in under one second. |

## Copilot surface behavior

| Surface | Version | Progress | Cancellation | Status |
|---|---|---|---|---|
| Copilot CLI | 1.0.118 | Sends a `progressToken`, but in `-p` mode no progress messages or percentages are displayed and the model does not see them. | Interrupting the CLI (SIGINT) closed the request stream, and the tool's token fired. No `notifications/cancelled` was sent. | **Partially supported** |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | **Untested**: needs an interactive VS Code session. |
| Copilot app | Not captured | Unknown | Unknown | **Untested**: needs an interactive app session. |

### Copilot CLI 1.0.118 evidence (2026-12-01)

Full run, with the server log showing `"progressToken":1` and 10 `notifications/progress` messages sent:

```text
 ● Long-running task (MCP: showcase) Completed 10 steps.                                         30s
I saw no progress updates while it ran. The result was: "Completed 10 steps."
```

Interrupted run (`timeout -s INT 25 copilot -p "Call long_running_task … steps 20 stepDelayMs 3000"`):

```text
warn: ModelContextProtocol.Server.McpServer
      Client (copilot-cli 1.0.118) method 'tools/call' request handler failed in 13914.9787ms.
      System.Threading.Tasks.TaskCanceledException: A task was canceled.
         at McpShowcase.Server.Progress.LongRunningTool.RunAsync(...)
```

Neither run logged `notifications/cancelled`.

Not captured: whether the interactive CLI timeline shows progress, and whether pressing Esc to stop a turn (rather than ending the process) cancels the call. Both need a person at the terminal.

### Replay steps

1. Start the server: `Logging__LogLevel__ModelContextProtocol=Trace dotnet run --project src/McpShowcase.Server`
2. In an interactive client (CLI, VS Code or the Copilot app) connected to `http://localhost:5200/`, ask it to call `long_running_task`. Watch for progress text or a percentage.
3. Start the call again and stop the turn (Esc in the CLI, or Stop in VS Code or the app). In the server log, check for a `TaskCanceledException` from `LongRunningTool.RunAsync`, and note whether `notifications/cancelled` appears.
