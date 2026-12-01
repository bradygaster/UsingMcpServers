using System.Text.Json;
using System.Text.Json.Nodes;
using McpShowcase.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Subscriptions;

/// <summary>
/// Owns the <c>subscriptions/listen</c> stream (2026-07-28, SEP-2575). The SDK's built-in handler grants
/// no notifications on stateless HTTP, so this feature replaces it with <c>WithSubscriptionsListenHandler</c>
/// and streams events from <see cref="SubscriptionHub"/>.
/// </summary>
public sealed class SubscriptionsFeature : IShowcaseFeature
{
    public string Name => "Subscriptions";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.AddSingleton<SubscriptionHub>();
        services.AddSingleton(sp => SubscriptionSupport.From(sp.GetRequiredService<IConfiguration>()));

        // The listen handler doesn't advertise capabilities itself; advertise exactly what it delivers,
        // and only for primitives whose feature is enabled.
        services.AddOptions<McpServerOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var support = SubscriptionSupport.From(configuration);
            options.Capabilities ??= new();
            if (support.Tools)
            {
                options.Capabilities.Tools ??= new();
                options.Capabilities.Tools.ListChanged = true;
            }

            if (support.Prompts)
            {
                options.Capabilities.Prompts ??= new();
                options.Capabilities.Prompts.ListChanged = true;
            }

            if (support.Resources)
            {
                options.Capabilities.Resources ??= new();
                options.Capabilities.Resources.ListChanged = true;
                options.Capabilities.Resources.Subscribe = true;
            }
        });

        mcp.WithSubscriptionsListenHandler(ListenAsync)
            .WithTools<SubscriptionFixtureTools>();
    }

    /// <summary>The subset of the requested filter this server honors; unsupported types are omitted.</summary>
    public static SubscriptionsListenNotifications Grant(SubscriptionsListenNotifications? requested, SubscriptionSupport support) => new()
    {
        ToolsListChanged = support.Tools && requested?.ToolsListChanged == true ? true : null,
        PromptsListChanged = support.Prompts && requested?.PromptsListChanged == true ? true : null,
        ResourcesListChanged = support.Resources && requested?.ResourcesListChanged == true ? true : null,
        ResourceSubscriptions = support.Resources && requested?.ResourceSubscriptions is { Count: > 0 } uris ? [.. uris.Distinct()] : null,
    };

    private static async ValueTask<EmptyResult> ListenAsync(RequestContext<SubscriptionsListenRequestParams> request, CancellationToken cancellationToken)
    {
        var hub = request.Services!.GetRequiredService<SubscriptionHub>();
        var granted = Grant(request.Params?.Notifications, request.Services!.GetRequiredService<SubscriptionSupport>());
        var subscriptionId = JsonSerializer.SerializeToNode(request.JsonRpcRequest.Id, McpJsonUtilities.DefaultOptions);

        var logger = request.Services!.GetRequiredService<ILoggerFactory>().CreateLogger<SubscriptionsFeature>();
        logger.LogInformation("subscriptions/listen opened id={SubscriptionId} granted={Granted}", subscriptionId?.ToJsonString(), JsonSerializer.Serialize(granted, McpJsonUtilities.DefaultOptions));

        // Register before acknowledging so nothing published after the ack can be missed.
        using var listener = hub.Listen();

        var ack = JsonSerializer.SerializeToNode(new SubscriptionsAcknowledgedNotificationParams { Notifications = granted }, McpJsonUtilities.DefaultOptions)!.AsObject();
        await SendAsync(request, NotificationMethods.SubscriptionsAcknowledgedNotification, ack, subscriptionId, cancellationToken);

        try
        {
            await foreach (var change in listener.Reader.ReadAllAsync(cancellationToken))
            {
                var (method, payload) = change switch
                {
                    { Kind: ChangeKind.ToolsListChanged } when granted.ToolsListChanged == true => (NotificationMethods.ToolListChangedNotification, new JsonObject()),
                    { Kind: ChangeKind.PromptsListChanged } when granted.PromptsListChanged == true => (NotificationMethods.PromptListChangedNotification, new JsonObject()),
                    { Kind: ChangeKind.ResourcesListChanged } when granted.ResourcesListChanged == true => (NotificationMethods.ResourceListChangedNotification, new JsonObject()),
                    { Kind: ChangeKind.ResourceUpdated, Uri: { } uri } when granted.ResourceSubscriptions?.Contains(uri) == true =>
                        (NotificationMethods.ResourceUpdatedNotification, new JsonObject { ["uri"] = uri }),
                    _ => (null, null),
                };

                if (method is not null)
                {
                    await SendAsync(request, method, payload!, subscriptionId, cancellationToken);
                }
            }
        }
        finally
        {
            // Client cancellation (closing the SSE stream, or notifications/cancelled on stdio) surfaces as
            // OperationCanceledException; letting it propagate tells the SDK not to send a response.
            logger.LogInformation("subscriptions/listen closed id={SubscriptionId}", subscriptionId?.ToJsonString());
        }

        return new EmptyResult { Meta = new JsonObject { [MetaKeys.SubscriptionId] = subscriptionId?.DeepClone() } };
    }

    private static Task SendAsync(RequestContext<SubscriptionsListenRequestParams> request, string method, JsonObject payload, JsonNode? subscriptionId, CancellationToken cancellationToken)
    {
        payload["_meta"] = new JsonObject { [MetaKeys.SubscriptionId] = subscriptionId?.DeepClone() };
        return request.Server.SendMessageAsync(new JsonRpcNotification { Method = method, Params = payload }, cancellationToken);
    }
}

/// <summary>Which notification types can be honored, derived from the enabled feature flags.</summary>
public sealed record SubscriptionSupport(bool Tools, bool Prompts, bool Resources)
{
    public static SubscriptionSupport From(IConfiguration configuration) => new(
        ShowcaseFeatureRegistration.IsEnabled(configuration, "Tools"),
        ShowcaseFeatureRegistration.IsEnabled(configuration, "Prompts"),
        ShowcaseFeatureRegistration.IsEnabled(configuration, "Resources"));
}
