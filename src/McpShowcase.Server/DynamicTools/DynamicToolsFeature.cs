using McpShowcase.Server.Features;
using McpShowcase.Server.Subscriptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.DynamicTools;

/// <summary>
/// Adds and removes tools at runtime (issue #13). <c>set_beta_tools</c> flips <see cref="DynamicToolCatalog"/>, and:
/// <list type="bullet">
/// <item>every <see cref="McpServerOptions"/> the SDK builds leaves out the beta tools while they're off. Stateless
/// (2026-07-28) requests build fresh options per request, so they see the change at once;</item>
/// <item><see cref="DynamicToolsBridge"/> adds or removes the tools in the shared options that stateful sessions
/// (2025-11-25 and stdio) use. The SDK then sends <c>notifications/tools/list_changed</c> on each session;</item>
/// <item>the bridge publishes <c>toolsListChanged</c> to <c>subscriptions/listen</c> streams that opted in.</item>
/// </list>
/// Setting: <c>DynamicTools:BetaEnabled</c> (default false) is the state at startup.
/// </summary>
public sealed class DynamicToolsFeature : IShowcaseFeature
{
    public string Name => "DynamicTools";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.AddSingleton(sp => new DynamicToolCatalog(sp.GetRequiredService<IConfiguration>().GetValue("DynamicTools:BetaEnabled", false)));
        services.AddHostedService<DynamicToolsBridge>();

        services.AddOptions<McpServerOptions>().Configure<DynamicToolCatalog>((options, catalog) =>
        {
            options.Capabilities ??= new();
            options.Capabilities.Tools ??= new();
            options.Capabilities.Tools.ListChanged = true;

            if (!catalog.BetaEnabled && options.ToolCollection is { } tools)
            {
                foreach (var tool in tools.Where(t => DynamicToolCatalog.IsBetaTool(t.ProtocolTool.Name)).ToList())
                {
                    tools.Remove(tool);
                }
            }
        });

        mcp.WithTools<DynamicToolsSwitch>().WithTools<BetaTools>();
    }
}

/// <summary>Applies catalog changes to the shared options and the listen streams.</summary>
public sealed class DynamicToolsBridge(
    DynamicToolCatalog catalog,
    IOptions<McpServerOptions> options,
    IEnumerable<McpServerTool> registeredTools,
    ILogger<DynamicToolsBridge> logger,
    SubscriptionHub? hub = null) : IHostedService
{
    private readonly McpServerTool[] _betaTools = registeredTools.Where(t => DynamicToolCatalog.IsBetaTool(t.ProtocolTool.Name)).ToArray();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        catalog.Changed += OnChanged;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        catalog.Changed -= OnChanged;
        return Task.CompletedTask;
    }

    private void OnChanged(bool enabled)
    {
        // Each Add/Remove raises the collection's Changed event, which the SDK turns into
        // notifications/tools/list_changed on every stateful session.
        if (options.Value.ToolCollection is { } tools)
        {
            foreach (var tool in _betaTools)
            {
                if (enabled)
                {
                    tools.TryAdd(tool);
                }
                else
                {
                    tools.Remove(tool);
                }
            }
        }

        var streams = hub?.Publish(new ChangeEvent(ChangeKind.ToolsListChanged)) ?? 0;
        logger.LogInformation("beta tools {State}; toolsListChanged published to {Streams} listen stream(s)", enabled ? "enabled" : "disabled", streams);
    }
}
