using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Features;

/// <summary>
/// A self-contained group of MCP primitives. Implementations are discovered from this assembly
/// and can be disabled with the configuration key <c>Features:{Name}</c> set to <c>false</c>.
/// </summary>
public interface IShowcaseFeature
{
    /// <summary>Stable name used for the <c>Features:{Name}</c> configuration switch and docs.</summary>
    string Name { get; }

    /// <summary>Registers the feature's tools, resources, prompts, handlers and services.</summary>
    void Configure(IMcpServerBuilder mcp, IServiceCollection services);
}
