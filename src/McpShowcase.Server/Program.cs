using McpShowcase.Server;
using McpShowcase.Server.Authentication;
using McpShowcase.Server.Elicitation;
using McpShowcase.Server.Features;
using McpShowcase.Server.Headers;
using McpShowcase.Server.WireTrace;
using ModelContextProtocol.AspNetCore;

if (args.Contains("--stdio"))
{
    // Content root is the app directory so appsettings.json loads when launched as a .NET tool
    // (dnx/mcp-showcase) from any working directory.
    var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = args,
        ContentRootPath = AppContext.BaseDirectory,
    });

    // stdout carries the MCP protocol; all diagnostics go to stderr.
    host.Logging.ClearProviders();
    host.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
    host.AddServiceDefaults();

    host.Services
        .AddMcpServer(ShowcaseServerInfo.Configure)
        .WithStdioServerTransport()
        .AddShowcaseFeatures(host.Configuration);

    var stdioHost = host.Build();

    // Records stdio traffic into the same buffer; only the HTTP server serves the feed.
    WireTraceFeature.Activate(stdioHost.Services, host.Configuration, host.Environment);
    await stdioHost.RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

if (args.Contains("--mint-dev-token"))
{
    // --mint-dev-token [--subject <sub>] [--role <role>]...
    var subject = args.SkipWhile(a => a != "--subject").Skip(1).FirstOrDefault() ?? "showcase-user";
    var roles = args.Zip(args.Skip(1)).Where(p => p.First == "--role").Select(p => p.Second).ToArray();
    Console.WriteLine(ShowcaseAuthentication.MintDevelopmentToken(builder.Configuration, subject, lifetime: null, roles));
    return;
}

var authenticationEnabled = ShowcaseAuthentication.IsEnabled(builder.Configuration);
if (authenticationEnabled)
{
    builder.Services.AddShowcaseAuthentication(builder.Configuration);
}

builder.Services
    .AddMcpServer(ShowcaseServerInfo.Configure)
    .WithHttpTransport(options =>
    {
        // 2026-07-28 clients are served statelessly; initialize-era clients get a session.
        options.SessionMode = HttpServerSessionMode.StatefulForInitializeClients;
    })
    .AddShowcaseFeatures(builder.Configuration);

var app = builder.Build();

// /health and /alive (Development only), used by the Aspire AppHost's health check.
app.MapDefaultEndpoints();

// GET /_showcase/trace: Development only, off unless Showcase:Trace:Enabled=true, loopback callers only.
app.MapShowcaseWireTrace();

if (ShowcaseFeatureRegistration.IsEnabled(app.Configuration, "Headers"))
{
    app.UseMcpRequestHeaderLogging();
}

if (ShowcaseFeatureRegistration.IsEnabled(app.Configuration, "Elicitation"))
{
    // The browser page a URL-mode elicitation sends the user to. It's outside MCP auth on purpose: the user opens it directly.
    app.MapOutOfBandConnectionPages();
}

if (authenticationEnabled)
{
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapMcp().RequireAuthorization();
}
else
{
    app.MapMcp();
}

await app.RunAsync();

public partial class Program;
