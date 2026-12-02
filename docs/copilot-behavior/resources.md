# Resources

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #16. Resources are read-only context a server exposes by URI. The client lists them
(`resources/list`, `resources/templates/list`), reads them (`resources/read`), and can ask to be
told when one changes:

| Revision | How the client hears about changes |
|---|---|
| `2026-07-28` (stateless) | `subscriptions/listen` with `resourceSubscriptions: [uri, ...]` (SEP-2575). `resources/subscribe` is gone |
| `2025-11-25` (stateful session) and stdio | `resources/subscribe` / `resources/unsubscribe`, then `notifications/resources/updated` on the session |

## Server behavior (MCP C# SDK 2.4.0)

`Features:Resources` (on by default) registers:

| URI | Kind | Content | Annotations |
|---|---|---|---|
| `showcase://about` | Static, attribute-based (`AboutResource`) | Text | None |
| `showcase://guide` | Static, `McpServerResource.Create` | Markdown text | Audience user and assistant, priority 0.9, `lastModified` |
| `showcase://logo.png` | Static, `McpServerResource.Create` | PNG blob | Audience user, priority 0.2 |
| `showcase://notes/{id}` | URI template (RFC 6570) | Markdown text for `welcome` or `todo` | Audience assistant, priority 0.5 |

The SDK's resource attribute has no annotation properties, so `ShowcaseResources.cs` sets
`ProtocolResource.Annotations` / `ProtocolResourceTemplate.Annotations` after `Create`.

`update_note(id, text)` changes a note and then:

- Publishes a resource-updated event to the `subscriptions/listen` hub. Each open stream forwards
  it as `notifications/resources/updated` only if it subscribed to that URI.
- Sends `notifications/resources/updated` to every legacy session that called
  `resources/subscribe` for the URI (`LegacyResourceSubscriptions.cs`). The SDK gives each request
  its own `McpServer` wrapper, so subscriptions are keyed by session ID. Sending after the
  subscribe request finished works because the SDK falls back to the session's GET stream.

Missing resources follow the revision: `-32602` (invalid params) on `2026-07-28`, `-32002`
(resource not found) on `2025-11-25`. The SDK does this for unknown URIs. The notes template does
it for unknown IDs, using the request's protocol version.

### Tests

`tests/McpShowcase.Tests/ResourcesTests.cs`:

| Test | What it proves |
|---|---|
| `StaticResources_AreListedWithAnnotations_AndReadable` | about, guide and logo are listed with their annotations; text and blob contents read back |
| `Template_IsListed_AndReadsNotesById` | The template is listed with annotations, and reads by expanded URI or by template plus arguments |
| `MissingResource_IsInvalidParams_OnModernProtocol` | An unknown note ID and an unknown URI both return `-32602` |
| `MissingResource_IsResourceNotFound_OnLegacyProtocol` | The same reads from a `2025-11-25` client return `-32002` |
| `ModernClient_GetsResourceUpdated_ThroughSubscriptionsListen` | A listen stream subscribed to one note gets `notifications/resources/updated` for it, not for the other note, and the re-read shows the new text |
| `LegacyClient_GetsResourceUpdated_ThroughResourcesSubscribe` | A `2025-11-25` client that subscribes gets the update; after unsubscribing it doesn't |
| `UpdatingAMissingNote_Fails` | `update_note` with an unknown ID is a tool error |

## Copilot surface behavior

| Surface | Version | Lists / reads resources | Subscribes to resource updates | Status | Evidence |
|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | No. It sent no `resources/list`, `resources/templates/list` or `resources/read`, and the model had no tool for them | No. Its listen stream asked for `resourcesListChanged` but no `resourceSubscriptions` | **Not used** | Capture below, 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown, including whether there's a way to attach a resource as context | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown ("Add context" or `@` mentions) | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

Copilot was asked to list the resources and templates, read `showcase://notes/todo`, update it
with `update_note`, read it again, and report what resource capabilities it had. It answered that
it had no way to list, list templates, read or subscribe, and called only `update_note`:

```
Updated showcase://notes/todo. Notified 1 listen stream(s) and 0 subscribed session(s).
```

That run used an earlier wording. The count was open streams before filtering, so the result now
says "Offered to N open listen stream(s)". The server log showed only these methods: `server/discover`,
`subscriptions/listen`, `tools/list` and `tools/call`. The listen stream was granted:

```
subscriptions/listen opened id=1 granted={"toolsListChanged":true,"promptsListChanged":true,"resourcesListChanged":true}
```

So Copilot's stream never forwarded the update. To give Copilot CLI's model resource content, use
a tool that returns it, such as `get_embedded_resource` or `get_resource_link` (see
[tools.md](tools.md)).

### Replay steps for untested surfaces

1. Start the server (`Features:Resources` is on).
2. Look for a way to browse or attach the server's resources (for example "Add context", `@`
   mentions or a resource picker). Record which of about, guide, logo and the notes template
   appear, and whether annotations (audience, priority) change anything.
3. Attach `showcase://notes/todo`, then call `update_note` for `todo`. Record whether the client
   re-reads the note or shows the change.

## Limitations

- Notes are kept in memory and reset when the server restarts.
- Legacy subscriptions are in memory too, and a session's entries are removed only when it
  unsubscribes or a send to it fails.
