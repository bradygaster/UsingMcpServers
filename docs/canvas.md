# MCP Showcase canvas

The MCP Showcase canvas is a GitHub Copilot app side panel that shows the showcase server's MCP
features, and what Copilot does with each one, in one place. It's a Copilot **extension** that
lives in this repository at [`.github/extensions/mcp-showcase/`](../.github/extensions/mcp-showcase/).
It's local-development tooling: it only listens on loopback, uses synthetic data, and sends nothing
to third parties.

This page covers the scaffold (#93): the panel shell, its tabs and how to load it. Each tab is
filled in by a later issue in the [canvas epic (#92)](https://github.com/bradygaster/UsingMcpServers/issues/92):

| Tab | What it will show | Issue |
|---|---|---|
| Matrix | Every MCP feature, the C# SDK API behind it, and each Copilot surface's behavior | #95 |
| Copilot lens | The Copilot session's own MCP events next to the server's wire trace | #96 |
| Wire trace | Live JSON-RPC traffic to and from the showcase server | #94 |
| Live client | Drive the server yourself and answer elicitation, sampling, roots and task requests | #97 |
| Apps | Render the server's MCP Apps `ui://` resources | #98 |
| Tour | A guided walk through every feature | #99 |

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
  paths outside `public/`, accepts only `GET`/`HEAD`, and sends a `default-src 'self'` Content
  Security Policy. The panel loads no external assets. Closing the canvas closes its server.
- The panel follows the system light or dark theme (`prefers-color-scheme`).

### Open input and actions

| Name | Kind | Shape |
|---|---|---|
| `serverUrl` | Open input | Showcase MCP endpoint, `http` or `https`. Default `http://localhost:5200/` |
| `view` | Open input | `matrix`, `lens`, `wire`, `client`, `apps` or `tour`. Default `matrix` |
| `show_view` | Action | `{ "view": "<view>" }`: switches an open canvas to that tab |

Ask Copilot in the app, for example: "Open the MCP Showcase canvas on the wire trace view", or
"Switch the MCP Showcase canvas to the tour."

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

## Load it in the Copilot app

The app discovers extensions in a project's `.github/extensions/` folder and in your user extensions
folder (`~/.copilot/extensions/`).

1. Add this repository to the Copilot app and trust it when the app asks. Project extensions load
   only in trusted folders.
2. Start a session in the repository and ask Copilot to open the **MCP Showcase** canvas.
3. After you edit the extension, ask Copilot to reload extensions (the `extensions_reload` tool), or
   start a new session.

To use it outside this repository, copy the folder (without `test/`) to
`~/.copilot/extensions/mcp-showcase/` and reload extensions.

### What was verified

Copilot app 1.5.0, 2026-12-02, macOS:

- **User scope: works.** With the folder copied to `~/.copilot/extensions/mcp-showcase/`, the
  extension listed as **dormant** (advertised from `extension.json`, not started). `open_canvas`
  started it and returned the loopback URL; `show_view` switched the open panel's tab over the event
  stream. The screenshots on this page are from that run.
- **Session scope with the sidecar: fails.** Copied into a session's `extensions/` folder, opening
  the canvas failed with "did not register its advertised contribution mcp-showcase with matching
  metadata; declaration withdrawn". The app registered the session extension under two IDs
  (`session:mcp-showcase` and `session:<session-id>:mcp-showcase`). Without `extension.json` (eager
  start) the same code opened. Session scope isn't a supported way to load this canvas.
- **Project scope: Untested.** The run above was from a chat outside the repository, so the
  `.github/extensions/` discovery path wasn't exercised. To replay: follow the steps above, then
  record the app version, whether the canvas is listed, and a screenshot.

## Tests

The loopback server and the sidecar have Node tests that don't need the Copilot app:

```bash
node --test .github/extensions/mcp-showcase/test/*.test.mjs
```

They check that the server binds only to `127.0.0.1`, closing stops it and ends event streams, the
API returns the expected state, `show_view` changes reach the panel stream, foreign `Host` headers,
path traversal and non-`GET` methods are refused, and `extension.json` matches `lib/declaration.mjs`.
CI runs them in the `canvas` job, along with `node --check` on every extension file.
