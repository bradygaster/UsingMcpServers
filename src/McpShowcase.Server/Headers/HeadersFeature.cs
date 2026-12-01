using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Headers;

public sealed class HeadersFeature : IShowcaseFeature
{
    public string Name => "Headers";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithTools<RegionalTools>();
}
