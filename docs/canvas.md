# MCP Showcase canvas

The MCP Showcase canvas is a GitHub Copilot app side panel that shows the showcase server's MCP
features, and what Copilot does with each one, in one place. It's a Copilot **extension** that
lives in this repository at [`.github/extensions/mcp-showcase/`](../.github/extensions/mcp-showcase/).
It's local-development tooling: it only listens on loopback, uses synthetic data, and sends nothing
to third parties.

This page is the walkthrough for the whole canvas, built in the
[canvas epic (#92)](https://github.com/bradygaster/UsingMcpServers/issues/92). It starts with the
panel shell and how to load it (#93), then covers each tab:

| Tab | What it shows | Issue |
|---|---|---|
| Matrix | Every MCP feature, the C# SDK API behind it, and each Copilot surface's behavior | #95 |
| Copilot lens | The Copilot session's own MCP events next to the server's wire trace | #96 |
| Wire trace | Live JSON-RPC traffic to and from the showcase server | #94 |
| Live client | Drive the server yourself and answer elicitation, sampling, roots and task requests | #97 |
| Apps | Render the server's MCP Apps `ui://` resources | #98 |
| [Tour](#guided-tour) | A guided walk through every feature, with **Ask Copilot to try this** | #99 |

![The canvas shell in dark mode](images/canvas-shell-dark.png)

## How it works

- `extension.mjs` calls `joinSession()` from `@microsoft/copilot-sdk/extension` (the app resolves
  that import; there's nothing to install) and registers one canvas, `mcp-showcase`, with
  `createCanvas`.
- `extension.json` is a version 1 sidecar with `"initialization": "module"`. It advertises the canvas
  so the app can list it without starting Node; the extension process starts the first time the
  canvas opens. `lib/declaration.mjs` holds the single copy of the canvas metadata, and a test keeps
  the sidecar identical to it.
- Each open canvas instance gets its own HTTP server on `127.0.0.1` with an OS-assigned port
  (`lib/server.mjs`). It serves `public/` and a small API that later tabs extend:
  - `GET /api/state`: instance ID, MCP server URL, current view and the list of views.
  - `GET /api/events`: a server-sent event stream; `state` events push view changes to the panel.
- The server only answers requests whose `Host` is `127.0.0.1:<port>` or `localhost:<port>`, refuses
  paths outside `public/`, accepts only `GET`/`HEAD` except for the JSON-only `POST` routes the Live
  client and Tour tabs use, and sends a `default-src 'self'` Content
  Security Policy. The panel loads no external assets. Closing the canvas closes its server.
- The panel follows the system light or dark theme (`prefers-color-scheme`).

### Open input and actions

| Name | Kind | Shape |
|---|---|---|
| `serverUrl` | Open input | Showcase MCP endpoint, `http` or `https`. Default `http://localhost:5200/` |
| `serverName` | Open input | The name Copilot's MCP config uses for the showcase server; the lens keeps only that server's events. Default `showcase-http` |
| `view` | Open input | `matrix`, `lens`, `wire`, `client`, `apps` or `tour`. Default `matrix` |
| `select_view` | Action | `{ "view": "<view>" }`: switches an open canvas to that tab |
| `show_feature` | Action | `{ "feature": "<id, name or #issue>" }`: selects a matrix row. See [Matrix](#matrix) |
| `get_state` | Action | `{ "limit"?: 0-100 }`: what the panel shows now: view, selected feature, tour step, lens trace and findings, the newest `limit` lens events (default 20), and the Live client's status and last run |
| `start_tour` | Action | `{ "step"?: "<n>" \| "next" \| "previous" \| "<feature id>" \| "#<issue>" }`: opens the Tour tab on that step (default 1) and returns it. See [Guided tour](#guided-tour) |
| `list_demos`, `run_demo` | Action | Drive the Live client. See [Live client](#live-client) |

Every action declared in `extension.json` is registered from the same `lib/declaration.mjs` list, in
the same order, with handlers looked up by name. The app compares the live registration with the
sidecar and withdraws the canvas if they differ (see [What was verified](#what-was-verified-2)).

Ask Copilot in the app, for example: "Open the MCP Showcase canvas on the wire trace view",
"Start the MCP Showcase tour", or "What is the MCP Showcase canvas showing right now?"

## Server wire trace

The **Wire trace** tab (#94) reads a feed of the JSON-RPC traffic the showcase server receives and
sends. The feed lives on the server, in `src/McpShowcase.Server/WireTrace/`.

- **Capture:** the `WireTrace` feature module adds the SDK's message filters,
  `WithMessageFilters(f => { f.AddIncomingFilter(...); f.AddOutgoingFilter(...); })`, so every
  request, response, error and notification is seen in both directions. The same filters run on
  stdio; stdio traffic goes into the same buffer, but only the HTTP server serves the feed.
- **Switch:** off by default. The server records and maps the endpoint only when the environment is
  Development **and** `Showcase:Trace:Enabled` is `true`. In any other environment the flag is
  ignored and the path returns 404. For example:

  ```bash
  dotnet run --project src/McpShowcase.Server -- --Showcase:Trace:Enabled=true
  # or: Showcase__Trace__Enabled=true
  ```

- **Endpoint:** `GET /_showcase/trace` returns `text/event-stream`. It first replays the ring buffer
  (the most recent `Showcase:Trace:Capacity` events, 500 by default), then streams live. Each SSE
  event is `event: trace` with `id` set to the sequence number, so `Last-Event-ID` resumes without
  duplicates.
- **Who can read it:** loopback callers only. The request's `Host` must be `localhost`,
  `127.0.0.1` or `[::1]`, and requests with `X-Forwarded-For`, `X-Forwarded-Host` or `Forwarded`
  headers are refused (404). That keeps the feed off the opt-in Dev Tunnel
  ([public-tunnel.md](public-tunnel.md)), which forwards from loopback. The endpoint has no CORS
  headers. It isn't behind MCP authentication, so only turn it on for local development.
- **Redaction:** before an event is stored, values under keys such as `authorization`, `cookie`,
  `token`, `access_token`, `refresh_token`, `id_token`, `apiKey`/`api_key`, `client_secret`, and
  any key containing `password` or `secret` are replaced with `[redacted]`, at any depth. Protocol
  fields such as `progressToken` and `nextCursor` are kept. The feed carries message bodies only, not
  HTTP headers.

### Event shape

```json
{
  "seq": 42,
  "timestamp": "2026-12-02T18:04:05.123+00:00",
  "direction": "in",
  "kind": "request",
  "id": "7",
  "method": "tools/call",
  "sessionId": "c1f0...",
  "progressToken": "trace-progress",
  "traceparent": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  "payload": { "jsonrpc": "2.0", "id": 7, "method": "tools/call", "params": { "...": "..." } }
}
```

| Field | Meaning |
|---|---|
| `direction` | `in` (client to server) or `out` (server to client) |
| `kind` | `request`, `response`, `error` or `notification` |
| `id` | JSON-RPC id, for requests, responses and errors |
| `method` | The method; for a response or error, the method of the request it answers |
| `sessionId` | The `Mcp-Session-Id` when the transport has a session; stateless 2026-07-28 requests have none |
| `progressToken` | From `params._meta.progressToken`, or `params.progressToken` on `notifications/progress` |
| `traceparent` | W3C trace context from `params._meta.traceparent` |
| `payload` | The whole message after redaction |

Fields without a value are omitted. `WireTraceTests` covers the default-off 404, the
non-Development 404, refusal of foreign `Host` and forwarded requests, request, response and
progress events for `echo` and `long_running_task`, redaction, and the ring buffer's bound.

## Matrix

The **Matrix** tab (#95) shows the [behavior matrix](behavior-matrix.md) as a grid: one row per MCP
feature, one column per Copilot surface, and a status chip (**Supported**, **Partially supported**,
**Not supported** or **Untested**) with the client version and capture date in each cell.

![The Matrix tab with the MRTR row selected and its behavior record open](images/canvas-matrix-dark.png)

- **Data:** `lib/matrix.mjs` reads `docs/behavior-matrix.md` (the surfaces table and the
  `## Matrix` table) and every record in [`docs/copilot-behavior/`](copilot-behavior/) on each
  request. Nothing is copied or cached, so after you edit a record or the matrix, select
  **Refresh** (or reopen the row) to see the change. A cell's status is its first bold status word.
  If any row, cell or record can't be parsed, or a record has no matrix row, the tab shows the error
  with every problem listed, rather than dropping rows.
- **Spec versions:** each record states the protocol revisions it applies to on the line after its
  title, for example `` **Protocol revisions:** `2025-11-25`, `2026-07-28` ``. Use one or both of those
  two revisions. A matrix row without a record (the registry row, #41) shows under every revision.
- **Filters:** surface (one column or all), status (rows with that status in a visible column) and
  spec version.
- **Detail pane:** select a row to see each surface's full cell text, the issue, code, tests and
  evidence links (to GitHub), and the record itself rendered from Markdown. Relative links in the
  record resolve to GitHub; images show as links, because the panel only loads its own assets.
  **Open in Live client** opens the feature's catalog group (disabled when the Live client has no
  group for it), and **Open in Copilot lens** highlights its finding when the lens has one.
- **API:** `GET /api/matrix` returns the parsed matrix; `GET /api/matrix/record?id=<record id>`
  returns one record's Markdown. A parse error is a `500` with `error.problems`.
- **Action:** `show_feature({ feature })` switches an open panel to the Matrix tab, selects the row
  and opens its record. `feature` is a record id (`mrtr`), an issue number (`#33` or `33`) or a
  unique part of the feature name. It returns the row's per-surface status, version and date.

**Verified** in Copilot app 1.5.0 on 2026-12-02 (macOS), with the extension loaded from this
repository's `.github/extensions/` folder: `open_canvas` with `{ "view": "matrix" }` opened the
tab, and `show_feature({ "feature": "#33" })` selected the MRTR row and returned its support. The
screenshot above is of that app-started panel, captured from its loopback URL in a browser (the
app's own panel can't be captured from a session).

## Copilot lens

The **Copilot lens** tab (#96) puts what Copilot's session reports next to what the server actually
saw on the wire, so you can see which MCP features Copilot surfaces and how.

![The Copilot lens: Copilot session events on the left, the server's wire trace on the right](images/canvas-lens-dark.png)

- **Copilot lane:** `extension.mjs` subscribes to the session with `session.on(...)` and keeps
  `tool.execution_start`, `tool.execution_progress`, `tool.execution_complete`,
  `elicitation.requested`/`completed`, `sampling.requested`/`completed`, `mcp.tools.list_changed`
  and the `session.mcp_*` server-status events, filtered to `serverName`. Follow-up events that
  carry no server name (progress, completion) are kept by the `toolCallId` or `requestId` of an
  event that did. Server status comes from `session.rpc.mcp.list()`, because the extension starts
  after the session's own MCP load events have fired.
- **Wire lane:** `lib/trace-client.mjs` follows the server's [wire trace](#server-wire-trace) and
  reconnects with `Last-Event-ID`. If the trace is off, the lane says so and how to turn it on.
- **Correlation** (`lib/lens.mjs`, pure and tested from recorded fixtures). Each pairing is tagged
  with the evidence it used:

  | Tag | Evidence |
  |---|---|
  | `toolCallId` | Copilot's `tools/call` carries `params._meta["com.github.copilot/toolCallId"]`, the same ID as its `tool.execution_*` events |
  | `JSON-RPC id` | A response or error with the same session and id as a grouped request |
  | `progressToken` | `notifications/progress` with the token of a grouped `tools/call` |
  | `in-flight call` | A request made while exactly one tool call was in flight (elicitation, sampling, roots) |
  | `requestId` | `*.completed` events joined to their `*.requested` event |
  | `time only` | No shared id; nearest event within 5 seconds (`list_changed`, or `tools/call` without `_meta`) |

  Uncorrelated `tools/list`, `skills/list`, other list calls and `ping` are folded into one
  **polling** row per run.
- **Findings** list each feature that showed up on the wire, with **observed** (Copilot raised the
  matching session event), **not observed**, or **no host event** (Copilot has no session event for
  it, such as logging), and link to its [behavior record](copilot-behavior/).

### What the lens showed

Copilot app 1.5.0 (client `github/autopilot 1.5.0`, protocol `2026-07-28`), 2026-12-02, macOS,
showcase server connected as `showcase-http` over HTTP:

- **Tools:** every `tools/call` carried `_meta["com.github.copilot/toolCallId"]`, so tool calls
  matched exactly. Copilot also sent the `progressToken` in `_meta`.
- **Progress:** each `notifications/progress` was followed about 1 ms later by a
  `tool.execution_progress` event with a message like `1/3 (33%): Step 1 of 3`.
- **Dynamic tools:** `mcp.tools.list_changed` fired at the same millisecond as the server's
  `notifications/tools/list_changed`. The server sent one per MCP session (Copilot held two), and
  only one is paired.
- **Elicitation:** with protocol `2026-07-28` the server asked through a multi round-trip result,
  `result.inputRequests.<key>.method = "elicitation/create"`; there was no separate
  `elicitation/create` request. Copilot raised `elicitation.requested` with no `toolCallId`, so the
  lens joins it through the in-flight call. When the form was answered about 14 hours later, the
  call failed with "Transport closed".
- **Polling:** Copilot called `skills/list` every few seconds and `tools/list` around tool calls.

Limits:

- An extension can't add an MCP server to the session (`joinSession` has no option for it), so
  connect the server yourself as in [Connect Copilot](connect-copilot.md).
- Copilot events from before the canvas opened aren't captured. The wire trace replays its buffer,
  so earlier wire rows appear without a Copilot partner.
- Sampling, roots, cancellation and resource events weren't exercised in this run. Their rows are
  wired up but **Untested** in the app.

## Live client

The **Live client** tab (#97) makes the canvas an MCP client of its own, so you can drive every
showcase feature by hand and *be* the host: answer elicitation forms, write the sampling reply,
edit roots, approve tasks and watch notifications arrive. It's the reference for what a host
*could* do with each feature, next to the lens's record of what Copilot does.

![Answering register_attendee's elicitation form](images/live-client-elicitation-dark.png)

- **Client:** `lib/live-client.mjs` uses the TypeScript SDK (`@modelcontextprotocol/client` 2.4.0)
  over Streamable HTTP, with `@modelcontextprotocol/ext-tasks` 0.2.3 for tasks. It declares the
  elicitation (form and URL), sampling, roots and tasks client capabilities. Run `npm ci` in the
  extension folder once; the other tabs don't need it.
- **Protocol:** pick **2026-07-28** (stateless; elicitation and sampling arrive as multi round-trip
  `input_required` results, the log level travels in `_meta["io.modelcontextprotocol/logLevel"]`,
  and resource changes come on a `subscriptions/listen` stream) or **2025-11-25** (session;
  `logging/setLevel`, `resources/subscribe` and `notifications/roots/list_changed`).
- **Catalog:** tools are grouped by feature (`lib/features.mjs`), each linking to its
  [behavior record](copilot-behavior/), with prompts, resources and templates below. The detail
  pane builds a form from the tool's `inputSchema` (or a JSON editor for complex schemas), shows
  annotations, and offers `completion/complete` suggestions for prompt and template arguments.
- **Server requests:** elicitation forms are built from `requestedSchema`; URL-mode elicitation
  shows the link; sampling shows the messages, system prompt and model preferences, and you type
  the reply and model name. Roots are answered automatically from the roots editor.
- **Runs:** each call shows its status, progress bar, task ID and status, a **Cancel** button
  (`notifications/cancelled`, or `tasks/cancel` for tasks) and the rendered result: text, image,
  audio, resource links, embedded resources, `structuredContent`, `_meta` and `isError`.
- **Feed:** every notification, progress update, server request, task poll and cancellation, with
  filters by kind.
- **Attribution:** with several calls in flight, a server request is matched to its call by the
  task that reported `input_required`, or by the multi round-trip progress note
  ("Fulfilling input required…") on the call's own progress token, which claims every request in
that round (`book_table` asks for seating and confirmation together). Otherwise the dialog has no
  owning run.

![Sampling: the canvas user writes the model's reply](images/live-client-sampling-dark.png)

![A required task waiting for approval, and an image result](images/live-client-tasks-light.png)

Two canvas actions let Copilot drive the tab:

| Action | Shape |
|---|---|
| `list_demos` | `{}`: every demo grouped by feature, with prompts and resource URIs. Connects on 2026-07-28 if needed |
| `run_demo` | `{ "name", "kind"?: "tool" \| "prompt" \| "resource", "args"?, "era"? }`: runs it, switches to the tab and returns a summary. Elicitation and sampling wait for the person at the canvas, so the status can be `awaiting_input` |

### Interop findings

- **Task results:** the C# SDK 2.4.0 returns a completed task's result without the
  `resultType: "complete"` field that ext-tasks 0.2.3's default codec requires, so its parse fails.
  The live client uses a pass-through codec.
- **2025-11-25 and tasks:** the tasks extension is only negotiated on 2026-07-28. On 2025-11-25,
  `approve_deployment` (task required) fails with `-32021` "requires the
  'io.modelcontextprotocol/tasks' client capability", and `generate_report` and `run_failing_job`
  run as ordinary calls.
- **Roots on 2026-07-28:** there's no `notifications/roots/list_changed`; the TypeScript SDK refuses
  to send it ("not supported by the negotiated protocol version"). The server asks `roots/list` when
  it needs roots, so the feed notes the change instead.

### What was verified

Copilot app 1.5.0, 2026-12-02, macOS, showcase server 0.1.0 on `http://localhost:5200/`:

- In the app canvas (user scope), `list_demos` returned all 17 feature groups with no tool left
  ungrouped, and `run_demo` on `approve_deployment` returned `awaiting_input` with the task's
  `taskId`; answering the dialog completed the task with "Deployment to production approved".
- In a browser on the same loopback server, both protocol eras connected, and these worked:
  `register_attendee`'s form, a sampling reply, approving the `approve_deployment` task, cancelling
  `long_running_task`, progress bars, `import_records` log messages at `info`, a
  `resources/updated` after `update_note` on both eras, the `greeting` prompt, the
  `showcase://notes/{id}` template with completion, and the PNG resource.
- **Untested:** URL-mode elicitation (`connect_account`) and `create_workspace`'s second round in
  the panel UI, and `skill://` resources. Copilot's own handling of each feature is recorded in the
  lens and the behavior records, not here.

## Apps

The **Apps** tab (#98) makes the canvas an [MCP Apps](https://modelcontextprotocol.io/extensions/apps/overview)
host (spec `2026-01-26`). It lists the server's `ui://` views, runs the tool that owns one, and
renders the view in a sandboxed iframe that talks to the canvas over the MCP Apps `postMessage`
bridge. The showcase server has one view, `ui://showcase/color-picker.html` for `pick_color`.

![The color picker rendered in the Apps tab after Apply called apply_color](images/canvas-apps-color-picker.png)

Connect on the **Live client** tab first; the Apps tab uses the same MCP client. That client
advertises `io.modelcontextprotocol/ui` with `text/html;profile=mcp-app` in its `extensions`
capability, so the server returns the "Showing the color picker…" text instead of its fallback.

### How a view is rendered

```mermaid
flowchart LR
  P["Canvas page<br>127.0.0.1:A"] -- "iframe src<br>sandbox: allow-scripts allow-same-origin" --> X["Sandbox proxy<br>127.0.0.1:B/proxy.html<br>CSP from ui.csp"]
  X -- "srcdoc iframe<br>sandbox: allow-scripts" --> V["View HTML<br>opaque origin"]
  V <-- "JSON-RPC postMessage" --> X
  X <-- "JSON-RPC postMessage" --> P
  P -- "tools/call, resources/read" --> S["Showcase MCP server"]
```

1. **Read.** `resources/read` of the `ui://` URI (`lib/live-client.mjs` `readApp`). The content must
   be `text/html;profile=mcp-app`; content-level `_meta.ui` overrides the listing's.
2. **Sandbox proxy.** Each canvas instance starts a second loopback listener on its own port
   (`lib/apps-sandbox.mjs`), so the proxy never shares an origin with the canvas, as the spec
   requires for web hosts. It serves only `proxy.html` and `proxy.js`, checks `Host`, and accepts
   only `GET`. The canvas CSP allows framing only that origin (`frame-src`), and the proxy page
   allows being framed only by the canvas origin (`frame-ancestors`).
3. **CSP.** The view's `_meta.ui.csp` is validated (only `connectDomains`, `resourceDomains`,
   `frameDomains` and `baseUriDomains`; each entry an `http(s)`/`ws(s)` origin with an optional
   `*.` label, at most 32) and turned into the proxy page's response header. With no `ui.csp` it's
   the spec's default: `default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self'
   'unsafe-inline'; img-src 'self' data:; media-src 'self' data:; connect-src 'none'`, plus
   `frame-src 'none'`, `object-src 'none'`, `base-uri 'self'` and `form-action 'none'`. Declared
   domains only extend the matching directives. Anything else is rejected with an error rather than
   loosened.
4. **View.** On `ui/notifications/sandbox-proxy-ready` the canvas sends
   `sandbox-resource-ready` with the HTML; the proxy puts it in a `srcdoc` iframe, which inherits
   the proxy page's CSP. A `csp` field in that message can't change the policy.
5. **Bridge.** The canvas answers `ui/initialize`, waits for `ui/notifications/initialized`, then
   sends `tool-input` once and `tool-result` (or `tool-cancelled` if the call fails). It applies
   `size-changed` heights (up to 800px) and sends `ui/resource-teardown` before removing a view
   (closing it, opening another, or disconnecting), waiting up to 2 seconds for the reply.

The tab shows each view's tools (app-only ones marked), an arguments editor prefilled from the
tool's schema, **Run and render**, **Render without a tool call**, and re-rendering an earlier run.
The **Isolation** box lists both origins, both `sandbox` attributes, the CSP and the count of
ignored messages; **Bridge messages** logs every message in both directions. Calls a view makes show
up in the Live client's runs with `from: app`.

### Bridge support

| Method | Direction | Canvas behavior |
|---|---|---|
| `ui/initialize` | view → host | Returns `hostInfo`, `hostCapabilities` (`serverTools`, `serverResources`, `logging`, `sandbox.csp`, no permissions) and `hostContext` (theme, `inline` display mode, container width and max height, locale, time zone, `platform: "web"`, `toolInfo`) |
| `tools/call` | view → host | Forwarded to the server only if the tool's `_meta.ui.visibility` includes `app` (default `["model","app"]`); otherwise refused. App-only tools such as `apply_color` can't be run from the host side |
| `resources/read` | view → host | Forwarded |
| `ping`, `ui/request-display-mode` | view → host | Answered; the display mode is always `inline` |
| `ui/notifications/size-changed` | view → host | Sets the frame height |
| `ui/open-link`, `ui/message`, `ui/update-model-context` | view → host | Refused with `-32601` and a reason: the canvas has no browser, chat or model context to hand them to |
| `ui/notifications/tool-input`, `tool-result`, `tool-cancelled` | host → view | Sent as above |
| `ui/resource-teardown` | host → view | Sent before removal |
| `tool-input-partial`, `host-context-changed` | host → view | Not sent |

The host accepts a message only if it comes from the proxy iframe it created
(`event.source`) on the sandbox origin (`event.origin`); the proxy accepts host messages only from
the canvas origin and relays the view's messages only to it.

### Isolation checks

Run in Microsoft Edge (Playwright, Chromium) against the color picker, from inside each frame:

| Check | Proxy frame | View frame |
|---|---|---|
| `origin` | `http://127.0.0.1:<sandbox port>` | `null` (opaque) |
| Read `parent.document` / `top.document` | Blocked | Blocked |
| `localStorage`, `document.cookie` | Available (sandbox origin only) | Blocked |
| `fetch` to the MCP server | — | Blocked by `connect-src 'none'` |
| Load an external image | — | Blocked by `img-src 'self' data:` |
| Nested iframe to an external site | — | Blocked by `frame-src 'none'` |
| `top.location = …` | — | Blocked (no `allow-top-navigation`) |

A forged `tools/call` posted to the canvas window from outside the proxy frame was ignored and
counted. The browser's console reported each CSP and sandbox violation. The tests check the policy itself:
the default CSP, that declared domains extend only their directives, that injection attempts
(`"https://a.com; script-src *"`, `'unsafe-eval'`, `*`, unknown keys, too many entries) are
rejected, and that the sandbox origin is separate and answers only its own `Host`.

### Interoperability limits

- **No same-origin for views.** The spec lets a view run with `allow-same-origin` on its sandbox
  origin; this host gives it an opaque origin instead, which is stricter. Views that need
  `localStorage`, `sessionStorage`, IndexedDB or cookies won't work.
- **No permissions.** `_meta.ui.permissions` (camera, microphone, geolocation, clipboard) is never
  granted, and `hostCapabilities.sandbox.permissions` is empty. The `sandbox` override field is
  ignored.
- **Inline only.** `fullscreen` and `pip` display modes aren't offered.
- **CSP is fixed at load.** It comes from the resource read when the view opens; reopen the view to
  pick up a changed `ui.csp`.
- **No chat or model context.** `ui/message`, `ui/update-model-context` and `ui/open-link` are
  refused, so views that rely on them degrade.
- **No live host context.** The theme is sent once in `ui/initialize`; there's no
  `host-context-changed` when the system theme changes, and no partial tool input.
- **Sizing is the view's job.** The frame follows the heights the view reports. A view that
  measures itself before it's laid out (for example while its tab is hidden) can report a wrong
  height; the color picker measures once, after `initialized`.
- **One view at a time.** Opening another view tears down the current one.

### What was verified

2026-12-02, macOS, showcase server 0.1.0 on `http://localhost:5200/` (MCP C# SDK 2.4.0), canvas client
`@modelcontextprotocol/client` 2.4.0, MCP Apps spec `2026-01-26`, in Microsoft Edge driven by
Playwright on the canvas's loopback server:

- `pick_color` with `{"initial":"#3366ff"}` rendered the picker with the swatch preselected and the
  tool result shown. The server logged
  `client MCP Apps support: True (mimeTypes: text/html;profile=mcp-app)` on both protocol eras.
- Clicking a swatch and **Apply** sent `tools/call apply_color` from the view; the server logged
  `apply_color called with #8844cc` and the view showed "Applied #8844cc." (screenshot above).
- **Close view** sent `ui/resource-teardown`, the view replied, and the frame was removed.
- The isolation checks in the table above.
- **Copilot app: Untested.** The canvas wasn't loaded in the Copilot app for this tab. To replay:
  load the canvas (see below), start the showcase server, connect on **Live client**, open
  **Apps**, run `pick_color`, click a swatch and **Apply**, and record the app version, whether the
  view renders, and whether the server logs `apply_color called with`. The app's own webview may
  restrict nested frames differently from Edge.

For how Copilot surfaces themselves handle this view, see
[MCP Apps behavior](copilot-behavior/apps.md).

## Guided tour

The **Tour** tab walks through every row of the [behavior matrix](behavior-matrix.md), one step per
feature, in matrix order (27 steps). `lib/tour.mjs` pairs each matrix row with a short explanation
and a prompt that exercises it against `showcase-http`. If a row is added to or removed from the
matrix without a tour step, the tour fails to load (and a test fails), so the two can't drift.

![The Tour tab on step 1, after Ask Copilot to try this sent the prompt](images/canvas-tour-light.png)

Each step shows:

- The feature, its issue and what the server does.
- Its support on every Copilot surface, read live from the matrix, with a link to the behavior record.
- The prompt, and **Ask Copilot to try this**, which sends exactly that prompt to the Copilot session
  with `session.send({ prompt })` from `@microsoft/copilot-sdk`. The session runs it as your next
  message (`send` enqueues by default).
- Buttons to the **Copilot lens** and **Wire trace** tabs, to watch what Copilot and the server did.

The panel can only send the tour's own prompts: `POST /api/tour/ask` takes a step, never prompt
text, and like every `POST` route it accepts only `application/json`, so a cross-site form can't
trigger it. Outside the app (no session to send to) the button is disabled.

An agent drives the same tour with canvas actions:

```text
start_tour {}                  -> step 1 (tools)
start_tour { "step": "next" }  -> step 2 (dynamic-tools)
start_tour { "step": "#33" }   -> the MRTR step
get_state  { "limit": 5 }      -> current step, whether it was asked, and the newest lens events
```

An unknown step fails with `invalid_input` and lists the valid ids.

![The Wire trace tab: the server's JSON-RPC traffic, with polling folded](images/canvas-wire-light.png)

### Tour run (Copilot app 1.5.0, 2026-12-02)

Run by the agent from a session in this repository, with `showcase-http` at `http://localhost:5200/`
and the server's trace enabled:

- `open_canvas` (`extensionId: "project:mcp-showcase"`, `view: "tour"`) opened the panel.
  `start_tour` with `{}`, `next`, `previous`, `dynamic-tools`, `#13`, `27` and `tools` returned the
  expected steps. A bad step returned the `invalid_input` message.
- **Step 1 (tools):** `get_weather`, `get_image` and `divide` 1 by 0 ran. `get_state` then showed the
  three `tool.execution_complete` events correlated with the wire trace and the **Tool calls**
  finding observed. What reached the agent is in [tools.md](copilot-behavior/tools.md).
- **Step 2 (dynamic tools):** after `set_beta_tools` (`enabled=true`), the beta tools joined the
  agent's tool list and `beta_word_count` was called. The lens recorded `tools/list_changed`. This
  moved the app's status in [dynamic-tools.md](copilot-behavior/dynamic-tools.md) from **Untested**
  to **Supported**.
- **Ask Copilot to try this:** clicked on step 1 from a browser on the panel's loopback URL.
  `session.send` returned a message ID, `get_state` reported it under `tour.asked`, and the panel
  showed "Asked at …". The prompt was queued as the session's next message.
- The other 25 steps weren't run in the app. Their records are unchanged: steps that need a person
  (elicitation forms, sampling approval, OAuth sign-in) can't be completed by an agent. To replay a
  step, open the canvas, select it and click **Ask Copilot to try this**, then compare the lens with
  the step's record.

## Load it in the Copilot app

The app discovers extensions in a project's `.github/extensions/` folder and in your user extensions
folder (`~/.copilot/extensions/`).

1. Add this repository to the Copilot app and trust it when the app asks. Project extensions load
   only in trusted folders.
2. Start a session in the repository and ask Copilot to open the **MCP Showcase** canvas.
3. After you edit the extension, ask Copilot to reload extensions (the `extensions_reload` tool), or
   start a new session.

For the Live client, run `npm ci` in `.github/extensions/mcp-showcase/` first.

To use it outside this repository, copy the folder (without `test/`, with `node_modules/`) to
`~/.copilot/extensions/mcp-showcase/` and reload extensions.

### What was verified

Copilot app 1.5.0, 2026-12-02, macOS:

- **User scope: works.** With the folder copied to `~/.copilot/extensions/mcp-showcase/`, the
  extension listed as **dormant** (advertised from `extension.json`, not started). `open_canvas`
  started it and returned the loopback URL; `show_view` (now `select_view`) switched the open
  panel's tab over the event stream. The screenshots on this page are from that run.
- **Session scope with the sidecar: fails.** Copied into a session's `extensions/` folder, opening
  the canvas failed with "did not register its advertised contribution mcp-showcase with matching
  metadata; declaration withdrawn". The app registered the session extension under two IDs
  (`session:mcp-showcase` and `session:<session-id>:mcp-showcase`). Without `extension.json` (eager
  start) the same code opened. Session scope isn't a supported way to load this canvas.
- **Project scope: works.** From a session in this repository (app 1.5.0, 2026-12-02), the
  extension listed as `project:mcp-showcase`, dormant until `open_canvas` (with
  `extensionId: "project:mcp-showcase"`, because a user-scope copy was also installed) started it.
  See the [Matrix](#matrix) section.
- **Registration order matters.** After the tour actions were added, opening the project canvas
  failed with the same "matching metadata" error, because `extension.mjs` registered the actions in
  a different order from `extension.json`. Building the registered list from `lib/declaration.mjs`
  fixed it (2026-12-02). The session-scope failure above may have the same cause; it hasn't been
  retried.

## Tests

The loopback server and the sidecar have Node tests that don't need the Copilot app:

```bash
node --test .github/extensions/mcp-showcase/test/*.test.mjs
```

They check that the server binds only to `127.0.0.1`, closing stops it and ends event streams, the
API returns the expected state, `select_view` changes reach the panel stream, foreign `Host` headers,
path traversal and non-`GET` methods are refused, and `extension.json` matches `lib/declaration.mjs`.
The matrix tests (`test/matrix.test.mjs`) load the real matrix and check every `## Matrix` row is
present with a status per surface, that a record without its revisions line, a cell without a
status, or a record without a row fails the load, that edits show on the next load, and that the
routes and `show_feature`'s focus reach the panel state.
The tour tests (`test/tour.test.mjs`) check there's one step per matrix row in matrix order, that
drift either way fails the load, step resolution (`next`, `previous`, ids, `#issue`, bad input), the
`/api/tour` routes, that **Ask** sends only the step's own prompt and refuses non-JSON bodies, and the
`get_state` shape.
The lens tests replay events recorded from the Copilot app (`test/fixtures/`, with synthetic form
data) through the normalizer, correlator, findings and poll folding, and the trace client is tested
against a local SSE server (404, streaming and `Last-Event-ID` resume).
The live client tests (`test/live-client.test.mjs`) drive a running showcase server: both eras,
elicitation, sampling, task approval, concurrent attribution, cancellation, `subscriptions/listen`,
roots, the `list_demos`/`run_demo` actions, and the MCP Apps capability, `readApp` and tool
visibility checks. The Apps sandbox tests (`test/apps-sandbox.test.mjs`) check the separate origin,
the default CSP and `ui.csp` validation without a server. The live tests are skipped when `http://localhost:5200/` isn't
reachable, unless `MCP_SHOWCASE_REQUIRE_SERVER=1`. Raise the server's rate limit
(`Filters__RateLimit__PermitsPerMinute`) when running the whole suite repeatedly.

```bash
cd .github/extensions/mcp-showcase && npm ci
MCP_SHOWCASE_REQUIRE_SERVER=1 node --test test/*.test.mjs
```

CI runs them in the `canvas` job against a server it starts, along with `node --check` on every
extension file.
