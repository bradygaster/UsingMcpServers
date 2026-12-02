# Dynamic tools (runtime tool changes and `toolsListChanged`)

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #13. A server can add or remove tools while clients are connected, then tell them the
tool list changed. How the client is told depends on the protocol revision:

| Revision | How the client learns about the change |
|---|---|
| `2026-07-28` (stateless) | A `notifications/tools/list_changed` on its `subscriptions/listen` stream, tagged with `_meta` `subscriptionId`, but only if it opted in to `toolsListChanged` (see [subscriptions.md](subscriptions.md)) |
| `2025-11-25` (stateful session) and stdio | An unsolicited `notifications/tools/list_changed` on the session |

## Server behavior (MCP C# SDK 2.4.0)

`Features:DynamicTools` (on by default) registers:

| Tool | Always listed | What it does |
|---|---|---|
| `set_beta_tools(enabled)` | Yes | Turns the beta tools on or off and returns `{ enabled, changed, tools }` |
| `beta_word_count(text)` | Only while on | Counts words |
| `beta_reverse_text(text)` | Only while on | Reverses text |

`DynamicTools:BetaEnabled` (default `false`) sets the state at startup. The state is server-wide:
one client turning the beta tools on turns them on for every client.

How it works with the SDK:

- `DynamicToolCatalog` holds the state. A `Configure<McpServerOptions>` step removes the beta tools
  from `ToolCollection` while they're off.
- On stateless HTTP, the SDK builds new options for every request
  (`IOptionsFactory<McpServerOptions>.Create`), so `tools/list` and `tools/call` see the change on
  the next request. Calling a beta tool while it's off fails with "Unknown tool".
- Stateful sessions share one options instance. `DynamicToolsBridge` adds or removes the beta tools
  in that `ToolCollection`. The SDK subscribes to the collection's `Changed` event on stateful
  transports and sends `notifications/tools/list_changed` itself.
- The bridge also publishes a `ToolsListChanged` event to the `SubscriptionHub`, which delivers it
  to every listen stream that opted in.
- The feature advertises `tools.listChanged: true`.

### Tests

`tests/McpShowcase.Tests/DynamicToolsTests.cs`:

| Test | What it proves |
|---|---|
| `ModernClient_GetsToolsListChangedOnListenStream_AndANewToolList` | A `2026-07-28` client receives a tagged `toolsListChanged` on its listen stream, then `tools/list` includes the beta tools and they can be called |
| `LegacyClient_GetsToolsListChangedNotification_OnEachChange` | A `2025-11-25` client receives `notifications/tools/list_changed` when the tools are turned on and again when they're turned off, and `tools/list` follows |
| `DisabledBetaTool_CannotBeCalled` | A tool that's off can't be called |
| `SettingTheSameState_ReportsNoChange` | `BetaEnabled` at startup lists the tools, and setting the same state reports `changed: false` |

## Copilot surface behavior

| Surface | Version | Refreshes tools mid-session | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | Yes. It opened `subscriptions/listen` with `toolsListChanged`, got the notification, ran `tools/list` again and called the new tool in the same turn, without reconnecting | **Supported** | Server log below, captured 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | 1.5.0 (CLI 1.0.115-7), `showcase-http` | Yes. After `set_beta_tools` (`enabled=true`), `beta_word_count` and `beta_reverse_text` joined the agent's tool list in the same session and `beta_word_count` was called. With `enabled=false`, they left the list again | **Supported** | Canvas tour capture below, 2026-12-02 |

### Copilot CLI capture

Copilot was asked whether it had `beta_word_count`, then to call `set_beta_tools` with
`enabled=true`, then to call `beta_word_count` if it had appeared:

```
MCP request subscriptions/listen
subscriptions/listen opened id=1 granted={"toolsListChanged":true,"promptsListChanged":true,"resourcesListChanged":true}
MCP request tools/list
MCP request tools/call set_beta_tools
beta tools enabled; toolsListChanged published to 1 listen stream(s)
MCP request tools/list
MCP request tools/call beta_word_count
subscriptions/listen closed id=1
```

Copilot answered:

```
Initially, `set_beta_tools` was visible; `beta_word_count` and `beta_reverse_text` were not.
Enabling beta tools exposed both. Calling `beta_word_count` with `the quick brown fox` returned 4 word(s).
```

### Copilot app capture

Captured on 2026-12-02 while running step 2 of the canvas tour (`start_tour` with
`dynamic-tools`, see [canvas.md](../canvas.md#guided-tour)). The agent was running in the Copilot app
1.5.0 (CLI 1.0.115-7), with `showcase-http` at `http://localhost:5200/`:

```
showcase-http-set_beta_tools {enabled:true}   -> {"enabled":true,"changed":true,"tools":["beta_word_count","beta_reverse_text"]}
(agent tool list now includes showcase-http-beta_word_count and showcase-http-beta_reverse_text)
showcase-http-beta_word_count {text:"hello MCP tour"} -> 3 word(s)
showcase-http-set_beta_tools {enabled:false}  -> {"enabled":false,"changed":true,...}
(agent tool list no longer includes the beta tools)
```

### Replay steps for untested surfaces

1. Start the server (`Features:DynamicTools` is on, and the beta tools start off).
2. Check the client's tool list: `beta_word_count` shouldn't be there.
3. Ask the client to call `set_beta_tools` with `enabled=true`. Record whether the beta tools
   appear without reconnecting or reloading the window, and whether they can be called in the same
   conversation.
4. Call `set_beta_tools` with `enabled=false` and record whether they disappear.

## Limitations

- The state is server-wide, not per user or per session. A real server would usually scope dynamic
  tools to a user or session.
- A `2026-07-28` client that doesn't open a listen stream (or doesn't opt in to `toolsListChanged`)
  isn't told. It sees the change only the next time it lists tools.
- A `2025-11-25` HTTP session gets `list_changed` on its standalone GET stream. The SDK server
  silently drops a notification sent before that stream connects, and the SDK client opens it in
  the background after `initialize`. The tests wait for the stream first
  (`LegacySession.WaitForStandaloneStreamAsync`, see #77).
