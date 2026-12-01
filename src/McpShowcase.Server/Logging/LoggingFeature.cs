using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Logging;

/// <summary>
/// MCP logging, deprecated in <c>2026-07-28</c> (SEP-2577). <c>import_records</c> sends log notifications only to
/// clients that ask for them, and always writes the same events to the server's logs: the console (stderr in
/// <c>--stdio</c> mode) and OpenTelemetry logs, exported over OTLP when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set.
/// </summary>
public sealed class LoggingFeature : IShowcaseFeature
{
    public string Name => "Logging";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        // AddServiceDefaults adds the OTLP exporter when OTEL_EXPORTER_OTLP_ENDPOINT is set.
        services.AddOpenTelemetry().WithLogging(_ => { }, options => options.IncludeFormattedMessage = true);

        mcp.WithTools<LoggingTools>();
    }
}
