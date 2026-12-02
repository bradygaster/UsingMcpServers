# subscriptions/listen: opt-in change notifications

**Protocol revisions:** `2026-07-28`

Covers issue #32. In `2026-07-28` (SEP-2575), `subscriptions/listen` replaces `resources/subscribe`
and the HTTP GET stream. The client sends one long-lived request with a `notifications` filter,
and the server streams only the notification types the client asked for until the client cancels
the request. The `Subscriptions` feature (`Features:Subscriptions`,
`src/McpShowcase.Server/Subscriptions/`) owns that stream.

This feature is the subscription plumbing plus a controlled event source. Real catalog and resource
changes that publish these events belong to later demos (#13, #16).

## Server behavior (MCP C# SDK 2.4.0)

The SDK's built-in listen handler grants no notifications when the client is served statelessly,
which is how every `2026-07-28` client is served here. The feature replaces it with
`WithSubscriptionsListenHandler`:

1. Work out the granted subset: the requested types, limited to primitives whose feature is
   enabled (`Features:Tools`, `Features:Prompts`, `Features:Resources`).
2. Register a listener on the in-process `SubscriptionHub` *before* acknowledging, so no event
   published after the ack can be missed.
3. Send `notifications/subscriptions/acknowledged` first, listing only the granted subset.
4. Stream matching events over the request's response stream (`request.Server.SendMessageAsync`).
   Every message carries `_meta["io.modelcontextprotocol/subscriptionId"]` set to the listen
   request's JSON-RPC id.
5. Stay open until the request is cancelled: the client closes the SSE stream on HTTP, or sends
   `notifications/cancelled` on stdio. Cancellation propagates, so no response is sent. The fixture
   never ends a stream on its own, so server-initiated graceful closure (a tagged `complete`
   result) isn't demonstrated.

A custom handler doesn't advertise capabilities by itself, so the feature sets `tools.listChanged`,
`prompts.listChanged`, `resources.listChanged` and `resources.subscribe`. It sets each one only
when the matching feature is enabled.

`subscriptions_publish` (`kind` = `tools`, `prompts`, `resources` or `resource` plus `uri`) is the
fixture. It publishes one event to every open stream and returns how many streams it reached; each
stream then drops the event unless it opted in.

| Behavior | Test |
|---|---|
| Each opt-in type is acknowledged, delivered and tagged with the subscription id | `SubscriptionTests.EachOptInType_IsAcknowledgedAndDeliveredWithSubscriptionId` (4 cases) |
| Types the client didn't request (including other resource URIs) aren't acknowledged or delivered | `UnrequestedTypes_AreNotAcknowledgedOrDelivered` |
| Two concurrent streams are demultiplexed by subscription id | `ConcurrentStreams_AreDemultiplexedBySubscriptionId` |
| Cancelling the listen request ends the stream on the server | `CancellingTheListenRequest_EndsTheStream` |
| `listChanged` and `subscribe` are advertised | `ListChangedAndSubscribe_AreAdvertised` |
| Disabled features are neither advertised nor granted | `DisabledFeatures_AreNotAdvertisedOrGranted` |

The tests use the real C# client. It has no dedicated listen API in 2.4.0, so they send the request
with `SendRequestAsync(new JsonRpcRequest { Method = RequestMethods.SubscriptionsListen, ... })`
and read the stream with `RegisterNotificationHandler`.

Known limitations:

- **Initialize-era clients get no fixture events.** Streams exist only on `2026-07-28` and later.
  Older clients can use `resources/subscribe` for resource updates from `update_note` (see
  [resources.md](resources.md)), but `subscriptions_publish` only reaches listen streams.
- **Noisy SDK log on client cancel.** When a client closes the stream, the SDK logs
  `method 'subscriptions/listen' request handler failed` with an `OperationCanceledException`.
  It does this for any cancelled long-running request, and it's harmless: the stream did close (the
  feature logs `subscriptions/listen closed id=…` alongside it).

## Copilot surface behavior

| Surface | Version | Negotiated revision | Opens a listen stream | Requested types | Reacts to events | Status | Evidence |
|---|---|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | `2026-07-28` | Yes. Right after `server/discover`, with id `1`, held for the whole session | `toolsListChanged`, `promptsListChanged`, `resourcesListChanged`. No `resourceSubscriptions` | `tools/list_changed`: re-fetches `tools/list`. Prompts and resources list changes: no re-fetch observed. The model isn't told about any of them | **Supported** (tools), **Partial** (prompts, resources) | Server logs below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

The server ran with default settings. In the first run, Copilot was asked to publish a `tools` event
and then a `resource` event for `showcase://about`:

```
MCP request server/discover
MCP request subscriptions/listen
subscriptions/listen opened id=1 granted={"toolsListChanged":true,"promptsListChanged":true,"resourcesListChanged":true}
MCP request tools/list
MCP request tools/call subscriptions_publish      → {"kind":"tools","streams":1}
MCP request tools/list                            ← re-fetched after tools/list_changed
MCP request tools/call subscriptions_publish      → {"kind":"resource","uri":"showcase://about","streams":1}
subscriptions/listen closed id=1
```

In the second run, Copilot was asked to publish a `prompts` event and then a `resources` event.
Both reached the stream (`"streams":1`), but the CLI sent no `prompts/list`, `resources/list` or
`tools/list` afterwards. Together, the two runs show that the CLI's `tools/list` re-fetch is driven
by the notification and isn't a per-call habit.

The `resource` event was published with `streams: 1` but never sent to Copilot, because Copilot
didn't subscribe to any resource URIs. Asked whether it saw any notifications, the model said no:
the CLI handles list changes without surfacing them in the conversation.

### Replay steps for untested surfaces

1. Start the server (`Features:Subscriptions` is on by default). For remote clients, expose it with
   a Dev Tunnel.
2. Add the server to the client and start a conversation. Look for
   `subscriptions/listen opened id=… granted=…` in the server log to see whether the client opened a
   stream and which types it asked for.
3. Call `subscriptions_publish` with each `kind` and watch the log for follow-up `tools/list`,
   `prompts/list`, `resources/list` or `resources/read` requests. A `streams` value of `0` means the
   client has no open stream.
