using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace McpShowcase.Server.Resources;

/// <summary>
/// Static text and binary resources with annotations, a URI template, and update notifications. Updates reach
/// <c>2026-07-28</c> clients through <c>resourceSubscriptions</c> on <c>subscriptions/listen</c> (see the
/// Subscriptions feature) and <c>2025-11-25</c> sessions through <c>resources/subscribe</c>.
/// </summary>
public sealed class ResourcesFeature : IShowcaseFeature
{
    public string Name => "Resources";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.AddSingleton<NoteStore>();
        services.AddSingleton<LegacyResourceSubscriptions>();

        mcp.WithResources<AboutResource>()
            .WithResources(ShowcaseResources.Create())
            .WithTools<NoteTools>()
            .WithSubscribeToResourcesHandler((request, _) =>
            {
                request.Services!.GetRequiredService<LegacyResourceSubscriptions>().Subscribe(request.Params!.Uri, request.Server);
                return ValueTask.FromResult(new EmptyResult());
            })
            .WithUnsubscribeFromResourcesHandler((request, _) =>
            {
                request.Services!.GetRequiredService<LegacyResourceSubscriptions>().Unsubscribe(request.Params!.Uri, request.Server);
                return ValueTask.FromResult(new EmptyResult());
            });
    }
}
