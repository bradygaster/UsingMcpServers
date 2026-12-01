using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using McpShowcase.Server.Subscriptions;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class SubscriptionTests
{
    private static readonly string[] StreamMethods =
    [
        NotificationMethods.SubscriptionsAcknowledgedNotification,
        NotificationMethods.ToolListChangedNotification,
        NotificationMethods.PromptListChangedNotification,
        NotificationMethods.ResourceListChangedNotification,
        NotificationMethods.ResourceUpdatedNotification,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<PublishResult> PublishAsync(McpClient client, string kind, string? uri = null)
    {
        var result = await client.CallToolAsync("subscriptions_publish", new Dictionary<string, object?> { ["kind"] = kind, ["uri"] = uri }, cancellationToken: Ct);
        Assert.NotEqual(true, result.IsError);
        return result.StructuredContent!.Value.Deserialize<PublishResult>(JsonSerializerOptions.Web)!;
    }

    [Theory]
    [InlineData("tools", NotificationMethods.ToolListChangedNotification)]
    [InlineData("prompts", NotificationMethods.PromptListChangedNotification)]
    [InlineData("resources", NotificationMethods.ResourceListChangedNotification)]
    [InlineData("resource", NotificationMethods.ResourceUpdatedNotification)]
    public async Task EachOptInType_IsAcknowledgedAndDeliveredWithSubscriptionId(string kind, string expectedMethod)
    {
        ProtocolRevision.RequireModern("subscriptions/listen");
        const string uri = "showcase://about";
        await using var server = await ShowcaseServer.StartAsync();
        var filter = kind switch
        {
            "tools" => new SubscriptionsListenNotifications { ToolsListChanged = true },
            "prompts" => new SubscriptionsListenNotifications { PromptsListChanged = true },
            "resources" => new SubscriptionsListenNotifications { ResourcesListChanged = true },
            _ => new SubscriptionsListenNotifications { ResourceSubscriptions = [uri] },
        };
        await using var stream = await ListenStream.OpenAsync(server.Client, filter);

        Assert.Equal(1, (await PublishAsync(server.Client, kind, kind == "resource" ? uri : null)).Streams);
        var notification = await stream.NextAsync();

        Assert.Equal(expectedMethod, notification.Method);
        Assert.Equal(stream.SubscriptionId, notification.Params!["_meta"]![MetaKeys.SubscriptionId]!.ToJsonString());
        if (kind == "resource")
        {
            Assert.Equal(uri, notification.Params!["uri"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task UnrequestedTypes_AreNotAcknowledgedOrDelivered()
    {
        ProtocolRevision.RequireModern("subscriptions/listen");
        await using var server = await ShowcaseServer.StartAsync();
        await using var stream = await ListenStream.OpenAsync(server.Client, new() { ToolsListChanged = true, ResourceSubscriptions = ["showcase://about"] });

        var granted = stream.Acknowledged.Notifications!;
        Assert.True(granted.ToolsListChanged);
        Assert.Null(granted.PromptsListChanged);
        Assert.Null(granted.ResourcesListChanged);
        Assert.Equal(["showcase://about"], granted.ResourceSubscriptions);

        await PublishAsync(server.Client, "prompts");
        await PublishAsync(server.Client, "resources");
        await PublishAsync(server.Client, "resource", "showcase://other");
        await PublishAsync(server.Client, "tools");

        // One stream delivers in order, so the first thing to arrive proves the earlier events were dropped.
        Assert.Equal(NotificationMethods.ToolListChangedNotification, (await stream.NextAsync()).Method);
    }

    [Fact]
    public async Task ConcurrentStreams_AreDemultiplexedBySubscriptionId()
    {
        ProtocolRevision.RequireModern("subscriptions/listen");
        await using var server = await ShowcaseServer.StartAsync();
        await using var tools = await ListenStream.OpenAsync(server.Client, new() { ToolsListChanged = true });
        await using var prompts = await ListenStream.OpenAsync(server.Client, new() { PromptsListChanged = true });

        Assert.NotEqual(tools.SubscriptionId, prompts.SubscriptionId);
        Assert.Equal(2, (await PublishAsync(server.Client, "prompts")).Streams);
        Assert.Equal(2, (await PublishAsync(server.Client, "tools")).Streams);

        Assert.Equal(NotificationMethods.ToolListChangedNotification, (await tools.NextAsync()).Method);
        Assert.Equal(NotificationMethods.PromptListChangedNotification, (await prompts.NextAsync()).Method);
    }

    [Fact]
    public async Task CancellingTheListenRequest_EndsTheStream()
    {
        ProtocolRevision.RequireModern("subscriptions/listen");
        await using var server = await ShowcaseServer.StartAsync();
        var hub = server.Services.GetRequiredService<SubscriptionHub>();
        var stream = await ListenStream.OpenAsync(server.Client, new() { ToolsListChanged = true });
        Assert.Equal(1, hub.ListenerCount);

        await stream.DisposeAsync();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (hub.ListenerCount > 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.Equal(0, (await PublishAsync(server.Client, "tools")).Streams);
    }

    [Fact]
    public async Task ListChangedAndSubscribe_AreAdvertised()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var capabilities = server.Client.ServerCapabilities;

        Assert.True(capabilities.Tools?.ListChanged);
        Assert.True(capabilities.Prompts?.ListChanged);
        Assert.True(capabilities.Resources?.ListChanged);
        Assert.True(capabilities.Resources?.Subscribe);
    }

    [Fact]
    public async Task DisabledFeatures_AreNotAdvertisedOrGranted()
    {
        ProtocolRevision.RequireModern("subscriptions/listen");
        await using var server = await ShowcaseServer.StartAsync(("Features:Resources", "false"), ("Features:Prompts", "false"), ("Features:Apps", "false"), ("Features:Skills", "false"));
        Assert.Null(server.Client.ServerCapabilities.Resources);
        Assert.Null(server.Client.ServerCapabilities.Prompts);

        await using var stream = await ListenStream.OpenAsync(server.Client, new() { ToolsListChanged = true, PromptsListChanged = true, ResourceSubscriptions = ["showcase://about"] });
        var granted = stream.Acknowledged.Notifications!;
        Assert.True(granted.ToolsListChanged);
        Assert.Null(granted.PromptsListChanged);
        Assert.Null(granted.ResourceSubscriptions);
    }

    /// <summary>A <c>subscriptions/listen</c> request held open in the background, with its notifications queued.</summary>
    internal sealed class ListenStream : IAsyncDisposable
    {
        private readonly Channel<JsonRpcNotification> _received = Channel.CreateUnbounded<JsonRpcNotification>();
        private readonly List<IAsyncDisposable> _handlers = [];
        private readonly CancellationTokenSource _cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        private Task? _request;

        public string SubscriptionId { get; private set; } = "";

        public SubscriptionsAcknowledgedNotificationParams Acknowledged { get; private set; } = null!;

        public static async Task<ListenStream> OpenAsync(McpClient client, SubscriptionsListenNotifications filter)
        {
            var stream = new ListenStream();
            var id = new RequestId($"listen-{Guid.NewGuid():N}");
            stream.SubscriptionId = JsonSerializer.SerializeToNode(id, McpJsonUtilities.DefaultOptions)!.ToJsonString();

            foreach (var method in StreamMethods)
            {
                stream._handlers.Add(client.RegisterNotificationHandler(method, (notification, _) =>
                {
                    if (notification.Params?["_meta"]?[MetaKeys.SubscriptionId]?.ToJsonString() == stream.SubscriptionId)
                    {
                        stream._received.Writer.TryWrite(notification);
                    }

                    return ValueTask.CompletedTask;
                }));
            }

            stream._request = client.SendRequestAsync(
                new JsonRpcRequest
                {
                    Id = id,
                    Method = RequestMethods.SubscriptionsListen,
                    Params = JsonSerializer.SerializeToNode(new SubscriptionsListenRequestParams { Notifications = filter }, McpJsonUtilities.DefaultOptions),
                },
                stream._cancel.Token);

            var ack = await stream.NextAsync();
            Assert.Equal(NotificationMethods.SubscriptionsAcknowledgedNotification, ack.Method);
            stream.Acknowledged = ack.Params.Deserialize<SubscriptionsAcknowledgedNotificationParams>(McpJsonUtilities.DefaultOptions)!;
            return stream;
        }

        public async Task<JsonRpcNotification> NextAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            return await _received.Reader.ReadAsync(timeout.Token);
        }

        public async ValueTask DisposeAsync()
        {
            await _cancel.CancelAsync();
            try
            {
                await _request!;
            }
            catch (OperationCanceledException)
            {
            }

            foreach (var handler in _handlers)
            {
                await handler.DisposeAsync();
            }

            _cancel.Dispose();
        }
    }
}
