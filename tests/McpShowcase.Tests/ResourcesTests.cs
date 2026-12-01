using McpShowcase.Server.Apps;
using McpShowcase.Server.Skills;
using System.Text.Json;
using McpShowcase.Server.Resources;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class ResourcesTests
{
    private const string Legacy = "2025-11-25";

    [Fact]
    public async Task StaticResources_AreListedWithAnnotations_AndReadable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var resources = await server.Client.ListResourcesAsync(cancellationToken: ct);
        Assert.Equal(["showcase://about", ShowcaseResources.GuideUri, ShowcaseResources.LogoUri, ShowcaseResources.MeUri, SkillsFeature.TourSkillUri, SkillsFeature.FeatureMapUri, AppsFeature.ColorPickerUri], resources.Select(r => r.Uri).Order(StringComparer.Ordinal));

        var guide = resources.Single(r => r.Uri == ShowcaseResources.GuideUri).ProtocolResource;
        Assert.Equal([Role.User, Role.Assistant], guide.Annotations!.Audience);
        Assert.Equal(0.9f, guide.Annotations.Priority);
        Assert.NotNull(guide.Annotations.LastModified);
        Assert.Equal([Role.User], resources.Single(r => r.Uri == ShowcaseResources.LogoUri).ProtocolResource.Annotations!.Audience);

        var text = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(ShowcaseResources.GuideUri, cancellationToken: ct)).Contents));
        Assert.Equal("text/markdown", text.MimeType);
        Assert.StartsWith("# Showcase guide", text.Text);

        var blob = Assert.IsType<BlobResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(ShowcaseResources.LogoUri, cancellationToken: ct)).Contents));
        Assert.Equal("image/png", blob.MimeType);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], blob.DecodedData.ToArray()[..4]);
    }

    [Fact]
    public async Task Template_IsListed_AndReadsNotesById()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var template = Assert.Single(await server.Client.ListResourceTemplatesAsync(cancellationToken: ct));
        Assert.Equal(ShowcaseResources.NotesTemplate, template.UriTemplate);
        Assert.Equal([Role.Assistant], template.ProtocolResourceTemplate.Annotations!.Audience);

        var note = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync("showcase://notes/welcome", cancellationToken: ct)).Contents));
        Assert.Equal("showcase://notes/welcome", note.Uri);
        Assert.Contains("Welcome", note.Text);

        var viaTemplate = await server.Client.ReadResourceAsync(ShowcaseResources.NotesTemplate, new Dictionary<string, object?> { ["id"] = "todo" }, cancellationToken: ct);
        Assert.Equal("showcase://notes/todo", Assert.Single(viaTemplate.Contents).Uri);
    }

    [Theory]
    [InlineData("showcase://notes/missing")]
    [InlineData("showcase://nothing-here")]
    public async Task MissingResource_IsInvalidParams_OnModernProtocol(string uri)
    {
        ProtocolRevision.RequireModern("the InvalidParams error for missing resources");
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var ex = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.ReadResourceAsync(uri, cancellationToken: ct).AsTask());
        Assert.Equal(McpErrorCode.InvalidParams, ex.ErrorCode);
    }

    [Theory]
    [InlineData("showcase://notes/missing")]
    [InlineData("showcase://nothing-here")]
    public async Task MissingResource_IsResourceNotFound_OnLegacyProtocol(string uri)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions { ProtocolVersion = Legacy });

        var ex = await Assert.ThrowsAsync<McpProtocolException>(() => client.ReadResourceAsync(uri, cancellationToken: ct).AsTask());
        Assert.Equal(McpErrorCode.ResourceNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task ModernClient_GetsResourceUpdated_ThroughSubscriptionsListen()
    {
        ProtocolRevision.RequireModern("subscriptions/listen");
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        const string uri = "showcase://notes/todo";

        await using var stream = await SubscriptionTests.ListenStream.OpenAsync(server.Client, new() { ResourceSubscriptions = [uri] });
        Assert.Equal([uri], stream.Acknowledged.Notifications!.ResourceSubscriptions);

        // A note the stream didn't subscribe to is filtered out.
        await server.Client.CallToolAsync("update_note", new Dictionary<string, object?> { ["id"] = "welcome", ["text"] = "Hi" }, cancellationToken: ct);
        var result = await server.Client.CallToolAsync("update_note", new Dictionary<string, object?> { ["id"] = "todo", ["text"] = "- Ship it" }, cancellationToken: ct);
        Assert.Contains("Offered to 1 open listen stream(s)", ((TextContentBlock)result.Content[0]).Text);

        var updated = await stream.NextAsync();
        Assert.Equal(NotificationMethods.ResourceUpdatedNotification, updated.Method);
        Assert.Equal(uri, updated.Params!["uri"]!.GetValue<string>());

        var note = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(uri, cancellationToken: ct)).Contents));
        Assert.Equal("- Ship it", note.Text);
    }

    [Fact]
    public async Task LegacyClient_GetsResourceUpdated_ThroughResourcesSubscribe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions { ProtocolVersion = Legacy });
        const string uri = "showcase://notes/welcome";
        Assert.True(client.ServerCapabilities.Resources?.Subscribe);
        await LegacySession.WaitForStandaloneStreamAsync(client);

        var updates = System.Threading.Channels.Channel.CreateUnbounded<string>();
        var subscription = await client.SubscribeToResourceAsync(uri, (n, _) =>
        {
            updates.Writer.TryWrite(n.Uri);
            return ValueTask.CompletedTask;
        }, cancellationToken: ct);

        var result = await client.CallToolAsync("update_note", new Dictionary<string, object?> { ["id"] = "welcome", ["text"] = "Updated" }, cancellationToken: ct);
        Assert.Contains("Notified 1 resources/subscribe session(s)", ((TextContentBlock)result.Content[0]).Text);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        Assert.Equal(uri, await updates.Reader.ReadAsync(timeout.Token));

        // After unsubscribing, the session isn't told any more.
        await subscription.DisposeAsync();
        result = await client.CallToolAsync("update_note", new Dictionary<string, object?> { ["id"] = "welcome", ["text"] = "Again" }, cancellationToken: ct);
        Assert.Contains("Notified 0 resources/subscribe session(s)", ((TextContentBlock)result.Content[0]).Text);
    }

    [Fact]
    public async Task UpdatingAMissingNote_Fails()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var result = await server.Client.CallToolAsync("update_note", new Dictionary<string, object?> { ["id"] = "nope", ["text"] = "x" }, cancellationToken: ct);
        Assert.True(result.IsError);
    }
}
