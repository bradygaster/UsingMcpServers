using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace McpShowcase.Server.Mrtr;

public sealed class MrtrFeature : IShowcaseFeature
{
    public string Name => "Mrtr";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<RequestStateProtector>();
        mcp.WithTools<MrtrTools>();
    }
}
