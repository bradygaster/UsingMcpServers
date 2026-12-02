# server/discover and protocol-version negotiation

**Protocol revisions:** `2026-07-28`

Covers issue #31: the `2026-07-28` revision replaces the `initialize` handshake with
`server/discover`, carries the protocol version in every request, and rejects unknown versions
with `-32022`.

## Server behavior (MCP C# SDK 2.4.0)

`McpShowcase.Server` maps Streamable HTTP with `HttpServerSessionMode.StatefulForInitializeClients`:

- `2026-07-28` requests are served statelessly (no `Mcp-Session-Id`).
- `initialize`-era clients (`2025-11-25` and older) still receive a session.

| Behavior | Observed on the wire | Test |
|---|---|---|
| `server/discover` | `supportedVersions: ["2026-07-28"]`, inferred `capabilities` (`tools`, `resources`, `prompts`), and `_meta["io.modelcontextprotocol/serverInfo"]` | `ProtocolNegotiationTests.ServerDiscover_ReturnsVersionsCapabilitiesAndServerInfo` |
| Server info on every result | `_meta["io.modelcontextprotocol/serverInfo"] = { name: "McpShowcase.Server", version: "0.1.0" }` | `Results_CarryServerInfoInMeta` |
| Unsupported version | HTTP 400, JSON-RPC error `-32022`, `data.supported` lists `2024-11-05` … `2026-07-28` and `data.requested` echoes the request | `UnsupportedVersion_ReturnsUnsupportedProtocolVersionError` |
| Modern client | The SDK client negotiates `2026-07-28` and lists and calls tools | `ModernAndInitializeEraClients_CanListAndCallTools(null, …)` |
| `initialize`-era client | A client pinned to `2025-11-25` negotiates `2025-11-25` and lists and calls tools on the same endpoint | `ModernAndInitializeEraClients_CanListAndCallTools("2025-11-25", …)` |

Disabled feature groups disappear from the discovered capabilities (`FeatureFlagTests`).

Server identity is set explicitly in `ShowcaseServerInfo`. Without it, the SDK falls back to the
entry assembly name, which changes under test hosts.

### Observation: `Mcp-Method` header

A raw `server/discover` POST without the `Mcp-Method` header returns `-32020 Missing required
Mcp-Method header`. In the same build, a `tools/list` POST without the header succeeded. Send
`Mcp-Method` on every `2026-07-28` request; the SDK client does this automatically.

## Copilot surface behavior

| Surface | Version | Negotiated revision | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI | 1.0.118 | `2026-07-28` (`server/discover` first, then stateless `tools/list` and `tools/call`) | **Supported** | Transcript below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | No way to point the app at a local server non-interactively. |

### Copilot CLI transcript (2026-12-01)

Server started with `Logging__LogLevel__ModelContextProtocol=Trace`:

```text
copilot -p "Call the echo tool from the 'showcase' MCP server with message 'hello from copilot cli' and reply with only its output." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5200/","tools":["*"]}}}' \
  --allow-all-tools
→ hello from copilot cli
```

Server log (trimmed):

```text
Client (copilot-cli 1.0.118) method 'server/discover' request handler called.
  sending message: {"result":{"supportedVersions":["2026-07-28"],"capabilities":{"prompts":{},"resources":{},"tools":{}}, ...
Client (copilot-cli 1.0.118) method 'tools/list' request handler called.
Client (copilot-cli 1.0.118) method 'tools/call' request handler called.
"echo" completed. IsError = False.
```

Each request created and disposed its own short-lived server context. No `initialize` was sent.

### Replay steps (for VS Code and the Copilot app)

1. Run `dotnet run --project src/McpShowcase.Server` with `Logging__LogLevel__ModelContextProtocol=Trace`.
2. Add `http://localhost:5200/` as an HTTP MCP server in the client.
3. Ask the client to call `echo`.
4. In the server log, check whether the first method is `server/discover` (`2026-07-28`) or `initialize` (older revision). Record the client name and version shown in the log line.
