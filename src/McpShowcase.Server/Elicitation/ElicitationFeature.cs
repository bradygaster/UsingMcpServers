using McpShowcase.Server.Features;
using McpShowcase.Server.Mrtr;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace McpShowcase.Server.Elicitation;

public sealed class ElicitationFeature : IShowcaseFeature
{
    public string Name => "Elicitation";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<RequestStateProtector>();
        services.AddSingleton<OutOfBandConnections>();
        services.AddHttpContextAccessor();
        mcp.WithTools<ElicitationTools>();
    }
}
