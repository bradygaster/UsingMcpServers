using System.Text.Json;
using System.Threading.Channels;
using McpShowcase.Server.DynamicTools;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class DynamicToolsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<string[]> ToolNamesAsync(McpClient client) =>
        [.. (await client.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name)];

    private static async Task<BetaToolsState> SetBetaAsync(McpClient client, bool enabled)
    {
        var result = await client.CallToolAsync("set_beta_tools", new Dictionary<string, object?> { ["enabled"] = enabled }, cancellationToken: Ct);
        Assert.NotEqual(true, result.IsError);
        return result.StructuredContent!.Value.Deserialize<BetaToolsState>(JsonSerializerOptions.Web)!;
    }

    [Fact]
    public async Task ModernClient_GetsToolsListChangedOnListenStream_AndANewToolList()
    {
        ProtocolRevision.RequireModern("subscriptions/listen");
        await using var server = await ShowcaseServer.StartAsync();
        Assert.Equal("2026-07-28", server.Client.NegotiatedProtocolVersion);
        Assert.DoesNotContain("beta_word_count", await ToolNamesAsync(server.Client));
        await using var stream = await SubscriptionTests.ListenStream.OpenAsync(server.Client, new() { ToolsListChanged = true });

        Assert.True((await SetBetaAsync(server.Client, true)).Changed);

        var notification = await stream.NextAsync();
        Assert.Equal(NotificationMethods.ToolListChangedNotification, notification.Method);
        Assert.Equal(stream.SubscriptionId, notification.Params!["_meta"]![MetaKeys.SubscriptionId]!.ToJsonString());
        var names = await ToolNamesAsync(server.Client);
        Assert.Contains("beta_word_count", names);
        Assert.Contains("beta_reverse_text", names);

        var count = await server.Client.CallToolAsync("beta_word_count", new Dictionary<string, object?> { ["text"] = "one two three" }, cancellationToken: Ct);
        Assert.Equal("3 word(s)", Assert.IsType<TextContentBlock>(Assert.Single(count.Content)).Text);
    }

    [Fact]
    public async Task LegacyClient_GetsToolsListChangedNotification_OnEachChange()
    {
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions { ProtocolVersion = "2025-11-25" });
        Assert.Equal("2025-11-25", client.NegotiatedProtocolVersion);
        Assert.True(client.ServerCapabilities.Tools?.ListChanged);
        await LegacySession.WaitForStandaloneStreamAsync(client);

        var received = Channel.CreateUnbounded<JsonRpcNotification>();
        await using var handler = client.RegisterNotificationHandler(NotificationMethods.ToolListChangedNotification, (n, _) =>
        {
            received.Writer.TryWrite(n);
            return ValueTask.CompletedTask;
        });

        async Task<JsonRpcNotification> NextAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            return await received.Reader.ReadAsync(timeout.Token);
        }

        await SetBetaAsync(client, true);
        Assert.Equal(NotificationMethods.ToolListChangedNotification, (await NextAsync()).Method);
        Assert.Contains("beta_reverse_text", await ToolNamesAsync(client));

        await SetBetaAsync(client, false);
        Assert.Equal(NotificationMethods.ToolListChangedNotification, (await NextAsync()).Method);
        Assert.DoesNotContain("beta_reverse_text", await ToolNamesAsync(client));
    }

    [Fact]
    public async Task DisabledBetaTool_CannotBeCalled()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var error = await Assert.ThrowsAsync<McpProtocolException>(() =>
            server.Client.CallToolAsync("beta_word_count", new Dictionary<string, object?> { ["text"] = "hi" }, cancellationToken: Ct).AsTask());

        Assert.Contains("beta_word_count", error.Message);
    }

    [Fact]
    public async Task SettingTheSameState_ReportsNoChange()
    {
        await using var server = await ShowcaseServer.StartAsync(("DynamicTools:BetaEnabled", "true"));
        Assert.Contains("beta_word_count", await ToolNamesAsync(server.Client));

        Assert.False((await SetBetaAsync(server.Client, true)).Changed);
    }
}
