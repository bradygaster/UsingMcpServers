using McpShowcase.Server.Features;
using McpShowcase.Server.Mrtr;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace McpShowcase.Server.Roots;

public sealed class RootsFeature : IShowcaseFeature
{
    public string Name => "Roots";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<RequestStateProtector>();
        mcp.WithTools<RootsTools>();
    }
}
