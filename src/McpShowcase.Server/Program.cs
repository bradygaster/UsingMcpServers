using McpShowcase.Server;
using McpShowcase.Server.Features;
using McpShowcase.Server.Headers;
using ModelContextProtocol.AspNetCore;

if (args.Contains("--stdio"))
{
    var host = Host.CreateApplicationBuilder(args);

    // stdout carries the MCP protocol; all diagnostics go to stderr.
    host.Logging.ClearProviders();
    host.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

    host.Services
        .AddMcpServer(ShowcaseServerInfo.Configure)
        .WithStdioServerTransport()
        .AddShowcaseFeatures(host.Configuration);

    await host.Build().RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddMcpServer(ShowcaseServerInfo.Configure)
    .WithHttpTransport(options =>
    {
        // 2026-07-28 clients are served statelessly; initialize-era clients get a session.
        options.SessionMode = HttpServerSessionMode.StatefulForInitializeClients;
    })
    .AddShowcaseFeatures(builder.Configuration);

var app = builder.Build();

if (ShowcaseFeatureRegistration.IsEnabled(app.Configuration, "Headers"))
{
    app.UseMcpRequestHeaderLogging();
}

app.MapMcp();

await app.RunAsync();

public partial class Program;
