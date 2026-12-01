using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Telemetry;

[McpServerToolType]
public sealed class TraceTools
{
    private static readonly string[] TraceKeys = ["traceparent", "tracestate", "baggage"];

    [McpServerTool(Name = "get_trace_context", Title = "Get trace context", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Reports the W3C trace context the client sent in _meta and the server span handling this call.")]
    public static TraceContextReport GetTraceContext(RequestContext<CallToolRequestParams> context, IHttpContextAccessor http, ILogger<TraceTools> logger)
    {
        var meta = context.Params?.Meta;
        var received = TraceKeys.ToDictionary(k => k, k => meta?[k] is JsonValue v ? v.ToString() : null);
        var activity = Activity.Current;
        var httpTraceparent = http.HttpContext?.Request.Headers["traceparent"].FirstOrDefault();

        logger.LogInformation("get_trace_context _meta traceparent={Traceparent} http traceparent={HttpTraceparent} server trace={TraceId} parent={ParentSpanId}",
            received["traceparent"] ?? "(none)", httpTraceparent ?? "(none)", activity?.TraceId.ToString(), activity?.ParentSpanId.ToString());

        return new TraceContextReport(
            received["traceparent"],
            received["tracestate"],
            received["baggage"],
            httpTraceparent,
            activity?.TraceId.ToString(),
            activity?.SpanId.ToString(),
            activity?.ParentSpanId.ToString());
    }
}

public sealed record TraceContextReport(
    string? Traceparent,
    string? Tracestate,
    string? Baggage,
    string? HttpTraceparent,
    string? ServerTraceId,
    string? ServerSpanId,
    string? ServerParentSpanId);
