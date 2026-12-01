using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace McpShowcase.Server.Telemetry;

/// <summary>
/// Traces MCP requests with OpenTelemetry. The SDK parents its server spans to the W3C trace context
/// that clients send in <c>_meta</c> (<c>traceparent</c>, <c>tracestate</c>, <c>baggage</c>).
/// </summary>
public sealed class TelemetryFeature : IShowcaseFeature
{
    /// <summary>The ActivitySource the MCP C# SDK emits client and server spans from.</summary>
    public const string McpActivitySourceName = "Experimental.ModelContextProtocol";

    public string Name => "Telemetry";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        mcp.WithTools<TraceTools>();
        services.AddHttpContextAccessor();

        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService("McpShowcase.Server"))
            .WithTracing(tracing =>
            {
                tracing.AddSource(McpActivitySourceName).AddAspNetCoreInstrumentation();

                // Export only when a collector is configured (Aspire and most OTLP setups set this variable).
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT")))
                {
                    tracing.AddOtlpExporter();
                }
            });
    }
}
