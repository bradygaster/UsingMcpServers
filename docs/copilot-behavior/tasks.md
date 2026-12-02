# Tasks extension (long-running tool calls)

**Protocol revisions:** `2026-07-28`

Covers issue #22. The tasks extension (`io.modelcontextprotocol/tasks`, package
`ModelContextProtocol.Extensions.Tasks` 2.4.0) lets a server answer `tools/call` straight away with a
task handle. The client then polls `tasks/get`, answers any input the task needs with
`tasks/update`, and can stop it with `tasks/cancel`.

## Server behavior (MCP C# SDK 2.4.0)

`Features:Tasks` (on by default) registers three tools and calls `WithTasks(store, ...)` with an
`ExecutionModeSelector` that picks a mode per tool:

| Tool | Mode | What it shows |
|---|---|---|
| `generate_report(topic, sections = 3)` | Optional | `working` → `completed`. Waits `Tasks:StepDelayMilliseconds` per section and honors cancellation. Runs inline when the client doesn't opt in. |
| `approve_deployment(environment)` | Required | `input_required`: the task asks for a boolean `approve` form through elicitation, and the client answers with `tasks/update`. Returns `approved` or `not approved`. |
| `run_failing_job` | Optional | `failed`: throws `McpProtocolException` after one step. |

Every other tool in the showcase is Synchronous.

How the SDK maps outcomes:

- If a client calls a Required tool without opting in to tasks, the server fails the call with
  JSON-RPC error `-32021`, and `data.requiredCapabilities` names the tasks extension.
- `McpProtocolException` makes the task `failed`. Other exceptions complete the task with an
  `isError: true` tool result.
- `InputRequiredException` (MRTR) inside a task fails it, because MRTR and tasks can't be combined.
  Inside a task, use `ElicitAsync`, which the SDK turns into `input_required`.

### Durable store

`Tasks/SqliteMcpTaskStore.cs` implements `IMcpTaskStore` on SQLite, so task state survives a restart:

- Finished tasks (`completed`, `failed`, `cancelled`) and their results are kept until their time to
  live runs out. Expired tasks are deleted when they are read.
- When the store first opens, it marks any task still `working` or `input_required` as `failed`
  with "The server restarted before this task finished, so its work was lost. Start the tool call again." The process that ran those tasks is gone,
  so they can never finish.
- Status changes to a finished state can't be undone, so a late write from a cancelled worker has
  no effect.

`WithTasks` takes the store instance when it's registered, before the service provider exists.
`DeferredMcpTaskStore` is passed in its place and connects to the configured store once options are
built.

| Setting | Default | Meaning |
|---|---|---|
| `Tasks:Store` | `sqlite` | `sqlite` or `memory` (`InMemoryMcpTaskStore`, lost on restart) |
| `Tasks:ConnectionString` | `Data Source=<temp>/McpShowcase/tasks.db` | SQLite connection string |
| `Tasks:TimeToLiveMinutes` | `60` | How long a task is kept |
| `Tasks:PollIntervalMilliseconds` | `1000` | `pollInterval` suggested to clients |
| `Tasks:StepDelayMilliseconds` | `1000` | Delay per step in the demo tools |

### Tests

`tests/McpShowcase.Tests/TasksTests.cs`:

| Test | What it proves |
|---|---|
| Optional tool as a task | `working` → `completed`, and the result matches |
| Optional tool without opt-in | Runs inline and returns a normal result |
| Required tool, input round trip | `input_required` → `tasks/update` with an elicitation answer → `completed` |
| Required tool without opt-in | Error `-32021` with `requiredCapabilities` |
| Failing job | Task ends `failed` with the exception's message |
| Cancel | `tasks/cancel` ends the task `cancelled` |
| Restart | Two servers share one SQLite file: a finished task is still readable, and an `input_required` task becomes `failed` (interrupted) |
| Unknown task ID | `InvalidParams` |

## Copilot surface behavior

| Surface | Version | Tasks | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | Opted in to tasks. Ran each task as a background `mcp-task` agent, polled `tasks/get`, answered `input_required` with `tasks/update`, and reported `failed` tasks with their message | **Supported** | Server log below, captured 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown: whether it shows the approval form to the user | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

CLI history: task responses didn't work in 1.0.113 and were fixed in 1.0.115
([github/copilot-cli#5555](https://github.com/github/copilot-cli/issues/5555)).

In `-p` mode, the CLI declines elicitation, so `approve_deployment` returned `not approved`. The
polling followed the suggested interval: 54 `tasks/get` calls across three tasks with a 3 second
step delay.

### Copilot CLI capture

The server ran with `Tasks__StepDelayMilliseconds=3000`. Copilot was asked to call all three tools.
Each `tools/call` returned in milliseconds, while the work ran in the background:

```
MCP request tools/call generate_report
method 'tools/call' request handler completed in 31.9225ms.
audit user=anonymous tool=generate_report outcome=ok durationMs=9012.0
MCP request tools/call approve_deployment
method 'tools/call' request handler completed in 1.2537ms.
MCP request tasks/update task_Qk5PdIbURRqwCGM_lQJQhQ
audit user=anonymous tool=approve_deployment outcome=ok durationMs=1020.3
MCP request tools/call run_failing_job
audit user=anonymous tool=run_failing_job outcome=failed: McpProtocolException durationMs=3005.7
```

The CLI showed:

```
● run_failing_job (… MCP task started in background with agent_id: e5659605-…
✗ Read (Mcp-task agent)
  Error: MCP task task_HWH6C9Ws77ZBn12GcYRRLQ (run_failing_job) failed: The job's data source is unavailable.
```

### Replay steps for untested surfaces

1. Start the server (`Features:Tasks` is on by default). Set `Tasks__StepDelayMilliseconds=3000`
   so the tasks last long enough to watch.
2. Ask the client to call `generate_report`. Record whether it opts in to tasks, how it shows
   progress, and whether you can keep chatting while it runs.
3. Call `approve_deployment`. Record whether the client shows the approval form, and what happens
   when you approve or decline.
4. Call `run_failing_job` and record how the failure is shown.
5. Restart the server during step 3, then ask about the task again. It should be reported as failed
   because of the restart.

## Limitations

- Task IDs aren't tied to a user, because `IMcpTaskStore` has no identity parameter. They're long
  random values, so treat them as bearer handles.
- The SQLite store suits a single server process. It has no shared lock across processes.
- The SDK has no push notifications for task status changes, so clients have to poll.
- When the server rejects a Required tool call (`-32021`), it responds with HTTP 400. The SDK
  client surfaces this as `HttpRequestException`, not `McpProtocolException`, so the test reads the
  raw response.
