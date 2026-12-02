# Events extension (SEP-3415): SDK support and Copilot behavior

**Protocol revisions:** `2026-07-28`

Research date: **2026-12-01**. Issue: [#25](https://github.com/bradygaster/UsingMcpServers/issues/25).

## Summary

| Item | Result (2026-12-01) |
|---|---|
| Spec status | SEP-3415 is **Final**. Spec PR [modelcontextprotocol/modelcontextprotocol#3415](https://github.com/modelcontextprotocol/modelcontextprotocol/pull/3415) merged 2026-11-19. |
| Extension ID | `io.modelcontextprotocol/events`, protocol revision `2026-07-28` and later |
| C# SDK support | **Not available.** Latest release [v2.4.0](https://github.com/modelcontextprotocol/csharp-sdk/releases/tag/v2.4.0) (2026-11-07) ships no Events package or API. Tracking issue [modelcontextprotocol/csharp-sdk#2038](https://github.com/modelcontextprotocol/csharp-sdk/issues/2038) is **open** (last updated 2026-11-23, no comments, no linked PR found). |
| This repo's pinned SDK | `ModelContextProtocol` / `ModelContextProtocol.AspNetCore` `2.4.0` (no Events support). |
| Copilot surfaces | **Untested** on all three surfaces (see below). No public Copilot CLI release note or issue mentions `io.modelcontextprotocol/events`. |

Per the issue contract, the Events extension is **not** hand-implemented here.

## What the extension defines

From [SEP-3415](https://github.com/modelcontextprotocol/modelcontextprotocol/blob/main/seps/3415-events-extension.md):

- Servers advertise the extension under `extensions` and list event types with `events/list` (name, subscription `inputSchema`, `payloadSchema`, supported delivery modes).
- Three delivery modes, none mandatory: **poll** (`events/poll`), **push** (long-lived `events/stream`), **webhook** (`events/subscribe` / `events/unsubscribe`, signed per Standard Webhooks).
- Opaque cursors allow resume; replay is optional; `truncated: true` signals a gap. Ordering and exactly-once delivery are not guaranteed.
- A client MUST NOT send `events/*` requests to a server that has not advertised the extension. The only non-request message is `notifications/events/list_changed`, received only if the client opts in on a `subscriptions/listen` stream.
- How an event reaches the agent is **not prescribed**: "It might inject the event into the conversation context, trigger a new agent turn, or queue the event for processing. This extension does not prescribe it."

## Closest workaround with the C# SDK today

Use resource subscriptions and list-changed notifications (C# SDK v2.4.0, [resources docs](https://github.com/modelcontextprotocol/csharp-sdk/blob/v2.4.0/docs/concepts/resources/resources.md)):

- Server: `WithSubscribeToResourcesHandler` / `WithUnsubscribeFromResourcesHandler` (stateful HTTP, `HttpServerSessionMode.Stateful`), then `server.SendNotificationAsync(NotificationMethods.ResourceUpdatedNotification, new ResourceUpdatedNotificationParams { Uri = ... })`.
- Server: `NotificationMethods.ResourceListChangedNotification` when the set of resources changes.
- Client: `client.SubscribeToResourceAsync(uri, handler)` / `UnsubscribeFromResourceAsync(uri)`; `RegisterNotificationHandler(NotificationMethods.ResourceListChangedNotification, ...)`.
- For `2026-07-28`+, `WithSubscriptionsListenHandler` can own the `subscriptions/listen` stream.

Model an "event source" as a resource (for example `events://inbox/latest`) whose content is the most recent events; notify on change and let the client re-read it.

### Limitations of the workaround

- **No agent wake-up guarantee.** An ordinary notification does not guarantee a new agent turn in any Copilot surface; at best the client refreshes state the model sees on its next turn.
- **No typed event schema.** Resources have no `payloadSchema` or subscription `inputSchema`; event shape is a server convention.
- **No cursors, replay or gap signal.** `resources/updated` only says "changed"; missed updates between reads are invisible.
- **Session-bound.** Subscriptions live in a stateful session; there is no poll or webhook mode and nothing survives a disconnect.
- **Client support varies.** Whether a given Copilot surface subscribes to resources at all is a separate, unverified question.

## Copilot surface behavior

No real observation was possible in this research run: no MCP server implementing `io.modelcontextprotocol/events` exists in the C# SDK, and interactive client sessions were not available to the research agent. Documentation alone is not treated as evidence of support.

| Surface | Version | Advertises `io.modelcontextprotocol/events`? | Handles events? | Status | Evidence |
|---|---|---|---|---|---|
| VS Code Copilot Chat | Not captured | Unknown | Unknown | **Untested** | No interactive VS Code session available. |
| Copilot CLI | Latest release v1.0.118 (2026-12-01); local version not captured | Unknown | Unknown | **Untested** | `copilot --version` could not be run non-interactively. [Release notes](https://github.com/github/copilot-cli/releases) and issue search show no Events mention. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | No interactive session available. |

### Replay steps (to move a surface out of Untested)

1. Build or obtain an Events-capable server, for example from the [TypeScript SDK reference implementation](https://github.com/modelcontextprotocol/typescript-sdk/pull/3209) once merged, or the [conformance server scenarios](https://github.com/modelcontextprotocol/conformance/pull/521). Do not hand-roll it in this repo.
2. Run it behind a logging proxy (or enable server request logging) so the raw `initialize` exchange is captured.
3. Connect each Copilot surface and record the client version (`copilot --version`, VS Code *Help > About* plus Copilot Chat extension version, Copilot app *About*).
4. Inspect the client `initialize` request: does `capabilities.extensions` contain `io.modelcontextprotocol/events`?
5. Check whether the client sends `events/list`, `events/poll`, `events/stream` or `events/subscribe`.
6. Trigger an event and record whether the agent starts a new turn, shows the event, or ignores it. Save a transcript or screenshot.
7. Record **Supported**, **Partially supported**, **Not supported** or **Untested** in the table above.

## Trigger and outline for a future implementation issue

**Trigger:** a released `ModelContextProtocol` package (or `ModelContextProtocol.Extensions.Events`) that closes [csharp-sdk#2038](https://github.com/modelcontextprotocol/csharp-sdk/issues/2038), **and** this repo targets a protocol revision of `2026-07-28` or later.

**Outline:**

1. Add the released Events package via central package management (coordinate with the solution owner).
2. Add a sample server exposing one synthetic event type with poll (and push, if supported), disabled by default behind explicit opt-in.
3. Add focused SDK-client tests for discovery, poll cursors, and `truncated`.
4. Replace the resource-subscription workaround in this doc with the real sample.
5. Re-run the replay steps above for each Copilot surface and update the table.

## Sources

- SEP-3415: <https://github.com/modelcontextprotocol/modelcontextprotocol/blob/main/seps/3415-events-extension.md>
- Spec PR (merged 2026-11-19): <https://github.com/modelcontextprotocol/modelcontextprotocol/pull/3415>
- C# SDK tracking issue: <https://github.com/modelcontextprotocol/csharp-sdk/issues/2038>
- C# SDK v2.4.0 release notes: <https://github.com/modelcontextprotocol/csharp-sdk/releases/tag/v2.4.0>
- C# SDK v2.4.0 resources docs: <https://github.com/modelcontextprotocol/csharp-sdk/blob/v2.4.0/docs/concepts/resources/resources.md>
- Copilot CLI releases: <https://github.com/github/copilot-cli/releases>
