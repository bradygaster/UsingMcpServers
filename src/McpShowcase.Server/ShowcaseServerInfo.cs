using ModelContextProtocol.Server;

namespace McpShowcase.Server;

public static class ShowcaseServerInfo
{
    public const string Name = "McpShowcase.Server";
    public const string Version = "0.1.0";

    /// <summary>Gives the server a stable identity regardless of the hosting entry assembly.</summary>
    public static void Configure(McpServerOptions options) =>
        options.ServerInfo = new() { Name = Name, Version = Version, Title = "MCP C# SDK showcase" };
}
