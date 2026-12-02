using Aspire.Hosting.DevTunnels;
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

var server = builder.AddDotnetProject("mcp-server", "../McpShowcase.Server/McpShowcase.Server.csproj")
    .WithHttpHealthCheck("/health");

// The showcase maps MCP at the root (app.MapMcp()), not the integration's default /mcp.
// Inspector 0.17.2 (the integration's default) crashes its proxy on Node 24 when a stream ends
// ("Controller is already closed"); 1.0.6 guards that close.
builder.AddMcpInspector("inspector", options => options.InspectorVersion = "1.0.6")
    .WithMcpServer(server, path: "/")
    .WaitFor(server);

// Opt-in public ingress for hosted AI clients. Off unless PublicTunnel:Enabled is true; the tunnel
// is owner-only unless PublicTunnel:AllowAnonymous is also true. See docs/public-tunnel.md.
if (builder.Configuration.GetValue<bool>("PublicTunnel:Enabled"))
{
    builder.AddDevTunnel("public-mcp", options: new DevTunnelOptions
        {
            Description = "McpShowcase.Server (ad-hoc testing)",
            AllowAnonymous = builder.Configuration.GetValue<bool>("PublicTunnel:AllowAnonymous"),
        })
        .WithReference(server);
}

builder.Build().Run();
