# Sampling (deprecated) and calling a model directly

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #20. Sampling lets a server ask the client's model to generate text. The `2026-07-28`
specification deprecates it (SEP-2577), and MCP C# SDK 2.4.0 marks every sampling API `[Obsolete]`
with diagnostic `MCP9005`. It still works during the deprecation window, so this feature shows both
sampling and its recommended replacement: the server calling a model itself.

## Server behavior (MCP C# SDK 2.4.0)

`Features:Sampling` (on by default) registers two tools that do the same job, summarizing `text` in
one sentence:

| Tool | Who runs the model | How |
|---|---|---|
| `summarize_with_client_model` | The client | MCP sampling |
| `summarize_with_server_model` | The server | `Microsoft.Extensions.AI` `IChatClient` |

### `summarize_with_client_model`

- If the client didn't declare the `sampling` capability, the tool returns `isError: true` and
  suggests `summarize_with_server_model`. Servers must not send requests a client can't handle.
- On `2026-07-28`, the request travels through MRTR: the tool throws `InputRequiredException` with
  one `InputRequest.ForSampling(...)` under key `summary`. The client runs its model and retries
  with the `CreateMessageResult` in `inputResponses`, together with the signed `requestState`.
- On `2025-11-25`, it calls `McpServer.SampleAsync`, which sends a nested `sampling/createMessage`.
- The request sets a system prompt, `maxTokens: 120`, `temperature: 0.2`, and model preferences:
  hints `claude-haiku` and `gpt-4o-mini`, with high cost and speed priority and low intelligence
  priority. The client decides which model to use; hints are advisory.
- The result names the model the client reported: `Summary from client model '<model>': ...`.

### `summarize_with_server_model`

The server calls an OpenAI-compatible endpoint through `Microsoft.Extensions.AI.OpenAI`. It never
involves the client, so it works with any client and doesn't depend on a deprecated feature.
Configure it with:

| Setting | Example |
|---|---|
| `Sampling:Direct:Endpoint` | `https://models.github.ai/inference` |
| `Sampling:Direct:Model` | `openai/gpt-4o-mini` |
| `Sampling:Direct:ApiKey` | A token for that endpoint (use user secrets or an environment variable) |

When `Endpoint` or `Model` is missing, the tool returns `isError: true` naming the settings.

### Which one to use

| | Sampling | Direct `IChatClient` |
|---|---|---|
| Spec status | Deprecated in `2026-07-28` | Not part of MCP |
| Who pays for tokens | The user's client | The server operator |
| Needs client support | Yes (`sampling` capability) | No |
| Model choice | The client's, guided by hints | The server's |
| Credentials on the server | None | An API key |

New servers should call a model directly. Keep sampling only when the server must not hold model
credentials and its clients still support it.

### Tests

`tests/McpShowcase.Tests/SamplingTests.cs`:

| Test | What it proves |
|---|---|
| `ClientModel_AsksForSamplingWithModelPreferences` | The MRTR request carries the system prompt, max tokens, hints, priorities and text |
| `ClientModel_Retry_ReturnsTheClientsSummary` | A retry with a `CreateMessageResult` completes the call |
| `ClientModel_WithoutSamplingCapability_ReturnsToolError` | No request is sent to a client without `sampling` |
| `ClientModel_LegacyClient_UsesSamplingCreateMessage` | A `2025-11-25` SDK client's `SamplingHandler` receives `sampling/createMessage` |
| `ServerModel_Unconfigured_ReturnsToolError` | The direct tool explains how to configure itself |
| `ServerModel_Configured_CallsTheChatClientWithoutTheClient` | A fake `IChatClient` gets the system prompt and text |
| `ToolSchemas_DoNotExposeInjectedServices` | Only `text` appears in each input schema |

## Copilot surface behavior

| Surface | Version | Sampling | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` (MRTR path taken) | Declared `sampling`; answered the MRTR request with its session model, without asking the user | **Supported** | Server log below, captured 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown: whether it asks before sampling | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

The CLI used its own session model (`gpt-6.1-terra` in this run, chosen by Auto) rather than either
model hint. The system prompt was honored: the reply was one sentence.

### Copilot CLI capture

The server ran with default settings (no `Sampling:Direct` configured), and Copilot was asked to
call both tools:

```
MCP request tools/call summarize_with_client_model
audit user=anonymous tool=summarize_with_client_model outcome=input_required
MCP request tools/call summarize_with_client_model
audit user=anonymous tool=summarize_with_client_model outcome=ok
MCP request tools/call summarize_with_server_model
audit user=anonymous tool=summarize_with_server_model outcome=error
```

The tools returned:

```
Summary from client model 'gpt-6.1-terra': The Model Context Protocol enables AI apps to use tools, resources, and prompts provided by servers.
No server model is configured. Set Sampling:Direct:Endpoint, Sampling:Direct:Model and Sampling:Direct:ApiKey.
```

### Replay steps for untested surfaces

1. Start the server (`Features:Sampling` is on by default). To try the direct tool, set the
   `Sampling:Direct:*` settings above.
2. Ask the client to summarize some text with `summarize_with_client_model`. Record whether it asks
   the user before running its model, whether it shows the system prompt or text, and which model
   it reports.
3. Call `summarize_with_server_model` and confirm it works without any client prompt.
