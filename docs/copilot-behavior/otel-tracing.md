# OpenTelemetry trace propagation through `_meta`

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #37. MCP lets a client carry W3C trace context in a request's `_meta` under the keys
`traceparent`, `tracestate` and `baggage`
([SEP-414](https://github.com/modelcontextprotocol/modelcontextprotocol/pull/414)). This means one
trace can follow a request from the host application, through the MCP client, into the server's
tool code, whatever the transport. The spec recommends OpenTelemetry over the deprecated Logging
feature for this kind of diagnostics.

## Server behavior (MCP C# SDK 2.4.0)

The SDK does the propagation itself. Client and server spans are emitted from the
`Experimental.ModelContextProtocol` ActivitySource. The client injects its span's context into
`params._meta`, and the server extracts it from there, both through `DistributedContextPropagator`.
The server code only needs to collect the spans.

The `Telemetry` feature (`Features:Telemetry`, `src/McpShowcase.Server/Telemetry/`) adds:

- **OpenTelemetry tracing** (`TelemetryFeature.cs`): `AddOpenTelemetry().WithTracing(...)` with
  `AddSource("Experimental.ModelContextProtocol")` and ASP.NET Core instrumentation. The OTLP
  exporter comes from `McpShowcase.ServiceDefaults` (`UseOtlpExporter`) and is added only when
  `OTEL_EXPORTER_OTLP_ENDPOINT` is set, so the server runs quietly without a collector. Under
  Aspire, the spans land in the dashboard (see [showcase layout](../showcase-layout.md)).
- **`get_trace_context`** (`TraceTools.cs`): returns the `traceparent`, `tracestate` and `baggage`
  it received in `_meta`, any HTTP `traceparent` header, and the server span's trace ID, span ID and
  parent span ID. It also logs one line per call, so a client's behavior can be read from the
  server log.

| Behavior | Observed | Test |
|---|---|---|
| SDK client injects `traceparent` into `_meta` | `00-{client trace}-{client span}-01` | `TelemetryTests.ServerSpan_IsParentedToClientSpanThroughMeta` |
| Server span is a child of the client span | Same trace ID; server `ParentSpanId` = client `SpanId` (in-memory exporter) | `ServerSpan_IsParentedToClientSpanThroughMeta` |
| `_meta` alone is enough (no HTTP `traceparent` header) | Server span takes the trace ID, parent span ID and `tracestate` from `_meta` | `ServerSpan_UsesTraceparentFromMetaAlone` |

The SDK span is named `{method} {target}`, for example `tools/call get_trace_context`. Tag names defined by the SDK
include `mcp.method.name`, `gen_ai.tool.name`, `jsonrpc.request.id`, `mcp.protocol.version` and
`mcp.session.id`.

### Limitations

- The ActivitySource name carries an `Experimental.` prefix in 2.4.0 and may change.
- When a client sends no trace context, the MCP server span is parented to the ASP.NET Core
  `POST /` span, so the trace starts at the server.

## Copilot surface behavior

| Surface | Version | Negotiated revision | `_meta.traceparent` | HTTP `traceparent` | Status | Evidence |
|---|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | `2026-07-28` | Not sent | Not sent | **Not supported** | Log and screenshot below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

```bash
ASPNETCORE_URLS=http://127.0.0.1:5397 dotnet run --project src/McpShowcase.Server -c Release --no-launch-profile
copilot -p "Call the showcase get_trace_context tool and print its raw result JSON verbatim." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5397/","tools":["*"]}}}' \
  --allow-all-tools
```

Server log:

```
get_trace_context _meta traceparent=(none) http traceparent=(none) server trace=aaa9c21ede81b9219f54b164042f051b parent=33ffeb810bfdd33b
```

The tool result had no `traceparent`, `tracestate`, `baggage` or `httpTraceparent` fields. Each
Copilot call therefore starts a new trace on the server, rooted at ASP.NET Core's `POST /` span:

![Aspire dashboard showing a Copilot CLI call as a server-only trace: POST / with a nested tools/call get_trace_context span](images/otel-copilot-cli-trace.png)

## Viewing traces in an OTLP collector

Any OTLP viewer works. This uses the standalone Aspire dashboard from the Aspire CLI:

```bash
aspire dashboard run --frontend-url http://127.0.0.1:18890 --otlp-grpc-url http://127.0.0.1:4319 --allow-anonymous
OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4319 ASPNETCORE_URLS=http://127.0.0.1:5398 \
  dotnet run --project src/McpShowcase.Server -c Release --no-launch-profile
```

Call `get_trace_context` from any client, then open
`http://127.0.0.1:18890/traces/detail/{serverTraceId}` using the `serverTraceId` from the tool
result. `--allow-anonymous` is for local use only. To see a client span above the server span, the
client must export to the same collector and send `traceparent`. The SDK client does both when its
process is configured with an OpenTelemetry tracer provider that includes
`Experimental.ModelContextProtocol`.

### Replay steps for untested surfaces

1. Start the server as above. For remote clients, expose it with a Dev Tunnel.
2. Add the server to VS Code (`.vscode/mcp.json`, `"type": "http"`) or to the Copilot app.
3. Ask Copilot to call `get_trace_context`, then read the `get_trace_context` log line. A
   `_meta traceparent` value other than `(none)` means the surface propagates trace context. Record
   it as **Supported** if the server span's trace ID matches it.
