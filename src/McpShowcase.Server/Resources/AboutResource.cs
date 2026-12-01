using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Resources;

[McpServerResourceType]
public sealed class AboutResource
{
    [McpServerResource(UriTemplate = "showcase://about", Name = "about", MimeType = "text/plain")]
    [Description("Describes this MCP showcase server.")]
    public static string About() =>
        "McpShowcase.Server demonstrates MCP features with the official C# SDK.";
}
