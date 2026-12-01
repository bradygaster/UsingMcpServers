using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Progress;

public sealed class ProgressFeature : IShowcaseFeature
{
    public string Name => "Progress";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.AddSingleton<LongRunningTaskMonitor>();
        mcp.WithTools<LongRunningTool>();
    }
}
