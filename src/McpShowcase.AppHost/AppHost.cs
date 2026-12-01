var builder = DistributedApplication.CreateBuilder(args);

var server = builder.AddDotnetProject("mcp-server", "../McpShowcase.Server/McpShowcase.Server.csproj")
    .WithHttpHealthCheck("/health");

// The showcase maps MCP at the root (app.MapMcp()), not the integration's default /mcp.
// Inspector 0.17.2 (the integration's default) crashes its proxy on Node 24 when a stream ends
// ("Controller is already closed"); 1.0.6 guards that close.
builder.AddMcpInspector("inspector", options => options.InspectorVersion = "1.0.6")
    .WithMcpServer(server, path: "/")
    .WaitFor(server);

builder.Build().Run();
