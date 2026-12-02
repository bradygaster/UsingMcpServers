# MCP Apps (interactive UI)

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #23. [MCP Apps](https://github.com/modelcontextprotocol/ext-apps) (spec
`2026-01-26`, extension id `io.modelcontextprotocol/ui`) lets a tool point at a `ui://` HTML
resource that the host renders in a sandboxed iframe. The view talks to the host over
`postMessage` JSON-RPC. It can call server tools through the host, and tools can be hidden from
the model so only the view can call them.

## Server behavior (MCP C# SDK 2.4.0)

The feature lives in `src/McpShowcase.Server/Apps/` and uses the experimental
`ModelContextProtocol.Extensions.Apps` package (diagnostic `MCPEXP003` is suppressed).

| Piece | API | Result |
|---|---|---|
| Extension | `.WithMcpApps()` | Adds `capabilities.extensions["io.modelcontextprotocol/ui"]` and applies `[McpAppUi]` attributes to tools |
| `pick_color` | `[McpAppUi(ResourceUri = "ui://showcase/color-picker.html")]`, read-only | `_meta.ui.resourceUri` on the tool. Model-visible |
| `apply_color` | `[McpAppUi(..., Visibility = [McpUiToolVisibility.App])]` | `_meta.ui.visibility: ["app"]`. Only the view should call it. Rejects anything other than `#rrggbb` with `-32602` |
| View resource | `McpApps.SetResourceUi(...)`, `MimeType = McpApps.HtmlMimeType` | `ui://showcase/color-picker.html`, `text/html;profile=mcp-app`, `_meta.ui.prefersBorder: true` |
| Fallback | `McpApps.GetUiCapability(server.ClientCapabilities)` | `null` when the client didn't advertise the extension, so `pick_color` returns text asking the model to offer the palette instead |

`color-picker.html` is embedded in the assembly and hand-written (no bundler, no ext-apps JS
SDK). It sends `ui/initialize`, then `ui/notifications/initialized` and
`ui/notifications/size-changed`. It preselects the color from `ui/notifications/tool-input`,
shows `ui/notifications/tool-result`, answers `ui/resource-teardown` and `ping`, and its Apply
button sends `tools/call` for `apply_color` through the host.

Every `pick_color` call logs whether the client supports the extension:
`pick_color called; client MCP Apps support: False (mimeTypes: none)`.

Turn it off with `Features__Apps=false`. That removes the extension, both tools and the resource.

### SDK bug workaround

`McpApps.SetResourceUi` doesn't reach `resources/list` when the resource's `Meta` starts out
null, because the SDK snapshots the protocol resource in its constructor (issue #84). The
feature seeds `Meta = new JsonObject()` before calling `SetResourceUi`. `AppsTests` checks
`_meta.ui` in both `resources/list` and `resources/read`.

`AppsTests` (14 tests) covers the capability, tool and resource metadata, the bridge messages in
the HTML, both `pick_color` branches (a client with the extension and one without),
`apply_color` validation, and the feature flag.

## Reference renderer capture

To prove the view works in a real host, the ext-apps `examples/basic-host` reference host
(`@modelcontextprotocol/client` 2.0.0 in the browser) was pointed at the server. The browser
needs CORS, which the server doesn't send, so a local CORS proxy sat in front of it for this
capture only.

Host console (trimmed):

```
[HOST] Connected via Streamable HTTP transport
[HOST] Calling tool pick_color with input {initial: #cc2244}
[HOST] Reading UI resource: ui://showcase/color-picker.html
[HOST] Resource listing._meta: {ui: Object}
[HOST] MCP App initialized
[HOST] Sending tool call input to MCP App: {initial: #cc2244}
[HOST] Sending tool call result to MCP App: {content: Array(1)}
```

- The tool picker listed `pick_color` and left out `apply_color`, so the host honored
  `visibility: ["app"]`.
- The view rendered with `#cc2244` preselected. Choosing `#22aa55` and clicking Apply sent a
  `tools/call` from the view. The server logged `apply_color called with #22aa55` and the view
  showed `Applied #22aa55.`
- basic-host doesn't advertise the extension in its client capabilities, so the server logged
  `client MCP Apps support: False` and returned the fallback text, which the view displayed.
  A host that does advertise it gets the "Showing the color picker…" text.

![basic-host rendering the color picker](images/apps-basic-host.png)

## Copilot surface behavior

| Surface | Version | Behavior | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | Doesn't advertise `io.modelcontextprotocol/ui`. Called `pick_color` and relayed the fallback text. Never read the `ui://` resource | **No UI (text fallback)** | Capture below, 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Compared with the canvas host

The [MCP Showcase canvas's Apps tab](../canvas.md#apps) is a reference host for this view. Side by
side with the CLI capture below:

| | Copilot CLI (`-p`) 1.0.118 | Canvas Apps tab |
|---|---|---|
| Advertises `io.modelcontextprotocol/ui` | No (`mimeTypes: none`) | Yes (`text/html;profile=mcp-app`) |
| `pick_color` result | Fallback text | "Showing the color picker…" |
| Reads `ui://showcase/color-picker.html` | No | Yes |
| Renders the picker | No | Yes, in a sandboxed iframe on a separate origin |
| `apply_color` from the view | n/a | Called; `apply_color called with #8844cc` |

The canvas is a test host, not a Copilot surface: it shows what a host *can* do with this server,
not what Copilot does.

### Copilot CLI capture

One `copilot -p` run asking it to use `pick_color` with `#8844cc` and report the result.
Copilot answered:

```
This client can't show the color picker. Ask the user to choose one of: #3366ff, #22aa55, #ff8800, #cc2244, #8844cc, #222222.
```

Server log for the run:

```
   2 method 'server/discover'
   2 method 'subscriptions/listen'
   2 method 'tools/list'
   3 method 'tools/call'
   1 pick_color called; client MCP Apps support: False (mimeTypes: none)
```

There was no `resources/read` for `ui://showcase/color-picker.html`.

### Replay steps for untested surfaces

1. Start the server with `dotnet run --project src/McpShowcase.Server`.
2. Connect the client and ask it to pick a color with `pick_color`.
3. Check the `client MCP Apps support:` log line. `True` means the client advertised the
   extension. Then look for a `resources/read` of `ui://showcase/color-picker.html`.
4. If a picker renders, choose a swatch and click Apply. An `apply_color called with` line
   proves view-to-server calls work. Also check whether the model's tool list includes
   `apply_color`; it shouldn't.

## Limitations

- `ModelContextProtocol.Extensions.Apps` is experimental, and its API may change.
- The view's bridge is hand-written against the spec rather than built with the ext-apps
  `App` class, to keep the sample dependency-free. It only implements what the picker needs.
- The server doesn't enable CORS, so browser hosts like basic-host need a proxy or a
  same-origin setup.
- `apply_color` only validates and echoes the color. Nothing is stored.
