# Standard MCP HTTP headers and `x-mcp-header`

**Protocol revisions:** `2026-07-28`

Covers issue #36. The `2026-07-28` Streamable HTTP transport requires `Mcp-Method` on every POST
and `Mcp-Name` on `tools/call`, `resources/read` and `prompts/get`. Tool parameters annotated with
`x-mcp-header` are mirrored into `Mcp-Param-{Name}` headers so gateways and load balancers can
route without parsing the JSON-RPC body ([SEP-2243](https://github.com/modelcontextprotocol/modelcontextprotocol/pull/2243)).

## Server behavior (MCP C# SDK 2.4.0)

The `Headers` feature (`Features:Headers`) adds:

- **`get_regional_status`** (`src/McpShowcase.Server/Headers/RegionalTools.cs`): its `region`
  parameter carries `[McpHeader("Region")]`. The SDK emits `"x-mcp-header": "Region"` in the
  parameter's input schema.
- **`UseMcpRequestHeaderLogging`**
  (`src/McpShowcase.Server/Headers/McpRequestHeaderLoggingMiddleware.cs`): ASP.NET Core
  middleware that runs before `MapMcp()`. It reads `Mcp-Method`, `Mcp-Name` and `Mcp-Param-*`,
  tags `Activity.Current` with `mcp.method` and `mcp.name`, and logs one line per request. It
  needs only the headers, not the body, which is how a proxy would see the traffic.

Header validation is built into the SDK (`StreamableHttpHandler`). The server doesn't need code
for it.

| Behavior | Observed on the wire | Test |
|---|---|---|
| Schema advertises the header | `inputSchema.properties.region["x-mcp-header"] = "Region"` | `HeadersTests.ToolSchema_DeclaresXMcpHeader` |
| The SDK client sends the headers | `tools/call` carries `Mcp-Method: tools/call`, `Mcp-Name: get_regional_status` and `Mcp-Param-Region: westus`. `tools/list` carries `Mcp-Method` without `Mcp-Name`. | `SdkClient_SendsStandardAndParameterHeaders` |
| `Mcp-Param-Region` differs from the `region` argument | HTTP 400, JSON-RPC error `-32020` (`HeaderMismatch`) | `MismatchedHeaders_ReturnHeaderMismatchError("get_regional_status", "eastus")` |
| `Mcp-Name` differs from `params.name` | HTTP 400, `-32020` | `MismatchedHeaders_ReturnHeaderMismatchError("echo", "westus")` |
| Headers match the body | HTTP 200 with the tool result | `MatchingHeaders_Succeed` |

### SDK notes and limitations

- `McpHeaderAttribute`, `McpErrorCode.HeaderMismatch` (`-32020`) and the client-side header
  mirroring are public in 2.4.0. `McpHttpHeaders`, the header-name constants class, is
  **internal**, so the middleware declares its own `Mcp-Method`, `Mcp-Name` and `Mcp-Param-`
  constants.
- `[McpHeader]` is limited to primitive parameters (string, integer, boolean). Header names must be
  RFC 9110 tokens and must be unique within a tool, compared case-insensitively.
- Validation applies only to protocol revisions that include HTTP standardization (`2026-07-28`).
  `initialize`-era sessions are not checked.

## Copilot surface behavior

| Surface | Version | Negotiated revision | Headers sent | Status | Evidence |
|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | `2026-07-28` | `Mcp-Method` on every POST; `Mcp-Name` and `Mcp-Param-Region` on `tools/call` | **Supported** | Transcript below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI transcript

```bash
ASPNETCORE_URLS=http://127.0.0.1:5391 dotnet run --project src/McpShowcase.Server -c Release --no-launch-profile
copilot -p "Use the showcase MCP server's get_regional_status tool for region westus and tell me the result." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5391/","tools":["*"]}}}' \
  --allow-all-tools
```

Server log, filtered to the `McpShowcase.Headers` category:

```
MCP request server/discover
MCP request tools/list
MCP request tools/call get_regional_status mcp-param-region=westus
```

The CLI answered "westus is healthy". It sends the header name in lowercase. HTTP header names are
case-insensitive, and the SDK accepted the request.

### Replay steps for untested surfaces

1. Start the server as above. For remote clients, expose it with a Dev Tunnel.
2. Add the server to VS Code (`.vscode/mcp.json`, `"type": "http"`) or to the Copilot app.
3. Ask for the regional status of `westus`, then check the server log for
   `MCP request tools/call get_regional_status mcp-param-region=westus`. If that line has no
   `Mcp-Param-Region` value or no `Mcp-Name`, record the surface as **Partially supported**.
