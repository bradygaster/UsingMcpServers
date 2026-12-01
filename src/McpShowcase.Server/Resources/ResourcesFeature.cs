using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Resources;

public sealed class ResourcesFeature : IShowcaseFeature
{
    public string Name => "Resources";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithResources<AboutResource>();
}
