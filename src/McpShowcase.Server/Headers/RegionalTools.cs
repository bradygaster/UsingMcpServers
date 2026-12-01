using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Headers;

/// <summary>
/// Demonstrates <c>x-mcp-header</c>: <see cref="McpHeaderAttribute"/> asks clients to mirror the
/// <c>region</c> argument into an <c>Mcp-Param-Region</c> HTTP header so gateways can route on it
/// without parsing the JSON-RPC body.
/// </summary>
[McpServerToolType]
public sealed class RegionalTools
{
    [McpServerTool(Name = "get_regional_status", Title = "Get regional status", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns a synthetic service status for a region. The region is mirrored into the Mcp-Param-Region HTTP header.")]
    public static string GetRegionalStatus(
        [McpHeader("Region"), Description("Region identifier, for example 'westus' or 'eastus'.")] string region) =>
        $"Region '{region}' is healthy.";
}
