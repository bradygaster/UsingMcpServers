using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using McpShowcase.Server.Telemetry;
using ModelContextProtocol.Client;
using OpenTelemetry.Trace;
using Xunit;

namespace McpShowcase.Tests;

public sealed class TelemetryTests
{
    private const string Modern = "2026-07-28";

    private static Task<ShowcaseServer> StartWithExporterAsync(List<Activity> exported) =>
        ShowcaseServer.StartAsync(services => services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported)));

    private static Activity[] McpSpans(List<Activity> exported, ActivityKind kind)
    {
        lock (exported)
        {
            return exported
                .Where(a => a.Source.Name == TelemetryFeature.McpActivitySourceName && a.Kind == kind && a.DisplayName == "tools/call get_trace_context")
                .ToArray();
        }
    }

    [Fact]
    public async Task ServerSpan_IsParentedToClientSpanThroughMeta()
    {
        var ct = TestContext.Current.CancellationToken;
        List<Activity> exported = [];
        await using var server = await StartWithExporterAsync(exported);

        var result = await server.Client.CallToolAsync("get_trace_context", cancellationToken: ct);
        var report = result.StructuredContent!.Value;

        // The SDK client injects its span's context into params._meta.
        var traceparent = report.GetProperty("traceparent").GetString();
        Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-0[01]$", traceparent);

        var clientSpan = Assert.Single(McpSpans(exported, ActivityKind.Client));
        var serverSpan = Assert.Single(McpSpans(exported, ActivityKind.Server));
        Assert.Equal($"00-{clientSpan.TraceId}-{clientSpan.SpanId}-01", traceparent);
        Assert.Equal(clientSpan.TraceId, serverSpan.TraceId);
        Assert.Equal(clientSpan.SpanId, serverSpan.ParentSpanId);
        Assert.Equal(serverSpan.TraceId.ToString(), report.GetProperty("serverTraceId").GetString());
    }

    [Fact]
    public async Task ServerSpan_UsesTraceparentFromMetaAlone()
    {
        var ct = TestContext.Current.CancellationToken;
        List<Activity> exported = [];
        await using var server = await StartWithExporterAsync(exported);

        const string TraceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        const string ParentSpanId = "00f067aa0ba902b7";
        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "get_trace_context",
                ["arguments"] = new JsonObject(),
                ["_meta"] = new JsonObject
                {
                    ["io.modelcontextprotocol/protocolVersion"] = Modern,
                    ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                    ["traceparent"] = $"00-{TraceId}-{ParentSpanId}-01",
                    ["tracestate"] = "showcase=1",
                },
            },
        };

        // No HTTP traceparent header is sent, so _meta is the only source of trace context.
        using var http = server.CreateHttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", Modern);
        request.Headers.Add("Mcp-Method", "tools/call");
        request.Headers.Add("Mcp-Name", "get_trace_context");
        using var response = await http.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(request.Headers.Contains("traceparent"));

        var serverSpan = Assert.Single(McpSpans(exported, ActivityKind.Server));
        Assert.Equal(TraceId, serverSpan.TraceId.ToString());
        Assert.Equal(ParentSpanId, serverSpan.ParentSpanId.ToString());
        Assert.Equal("showcase=1", serverSpan.TraceStateString);
    }
}
