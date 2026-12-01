#pragma warning disable MCPEXP003 // MCP Apps is experimental in SDK 2.4.0.

using System.Text.Json.Nodes;
using McpShowcase.Server.Apps;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class AppsTests
{
    private static McpClientOptions UiClient() => new()
    {
        Capabilities = new ClientCapabilities
        {
            Extensions = new Dictionary<string, object>
            {
                [McpApps.ExtensionId] = new JsonObject { ["mimeTypes"] = new JsonArray(McpApps.HtmlMimeType) },
            },
        },
    };

    [Fact]
    public async Task Server_AdvertisesUiExtension()
    {
        await using var server = await ShowcaseServer.StartAsync();

        Assert.NotNull(server.Client.ServerCapabilities.Extensions);
        Assert.Contains(McpApps.ExtensionId, server.Client.ServerCapabilities.Extensions.Keys);
    }

    [Fact]
    public async Task Tools_CarryUiMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var tools = await server.Client.ListToolsAsync(cancellationToken: ct);
        var pick = tools.Single(t => t.Name == "pick_color").ProtocolTool.Meta?["ui"];
        var apply = tools.Single(t => t.Name == "apply_color").ProtocolTool.Meta?["ui"];

        Assert.Equal(AppsFeature.ColorPickerUri, (string?)pick?["resourceUri"]);
        Assert.Null(pick?["visibility"]);
        Assert.Equal(AppsFeature.ColorPickerUri, (string?)apply?["resourceUri"]);
        Assert.Equal(["app"], apply?["visibility"]?.AsArray().Select(n => (string?)n));
    }

    [Fact]
    public async Task UiResource_IsListedAndReadAsMcpAppHtml()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var listed = (await server.Client.ListResourcesAsync(cancellationToken: ct)).Single(r => r.Uri == AppsFeature.ColorPickerUri);
        Assert.Equal("text/html;profile=mcp-app", listed.ProtocolResource.MimeType);
        Assert.True((bool?)listed.ProtocolResource.Meta?["ui"]?["prefersBorder"]);

        var read = await server.Client.ReadResourceAsync(AppsFeature.ColorPickerUri, cancellationToken: ct);
        var html = Assert.IsType<TextResourceContents>(Assert.Single(read.Contents));
        Assert.Equal("text/html;profile=mcp-app", html.MimeType);
        Assert.StartsWith("<!DOCTYPE html>", html.Text);
    }

    [Theory]
    // View → host: the handshake, the size hint and the app-only tool call.
    [InlineData("\"ui/initialize\"")]
    [InlineData("protocolVersion: \"2026-01-26\"")]
    [InlineData("\"ui/notifications/initialized\"")]
    [InlineData("\"ui/notifications/size-changed\"")]
    [InlineData("request(\"tools/call\", { name: \"apply_color\"")]
    // Host → view: notifications and requests it handles.
    [InlineData("case \"ui/notifications/tool-input\"")]
    [InlineData("case \"ui/notifications/tool-result\"")]
    [InlineData("case \"ui/resource-teardown\"")]
    public void View_ImplementsHostBridgeMessages(string fragment) =>
        Assert.Contains(fragment, AppsFeature.ColorPickerHtml);

    [Fact]
    public async Task PickColor_TellsUiClientsAboutThePicker_AndFallsBackForOthers()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var uiClient = await server.ConnectAsync(UiClient());

        var withUi = await uiClient.CallToolAsync("pick_color", new Dictionary<string, object?> { ["initial"] = "#ff8800" }, cancellationToken: ct);
        var withoutUi = await server.Client.CallToolAsync("pick_color", cancellationToken: ct);

        Assert.Equal("Showing the color picker with #ff8800 preselected. The user applies a color from the picker.", Text(withUi));
        Assert.StartsWith("This client can't show the color picker. Ask the user to choose one of: #3366ff,", Text(withoutUi));
    }

    [Fact]
    public async Task ApplyColor_ValidatesHex()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var ok = await server.Client.CallToolAsync("apply_color", new Dictionary<string, object?> { ["color"] = "#22AA55" }, cancellationToken: ct);
        Assert.Equal("Applied #22aa55.", Text(ok));

        var ex = await Assert.ThrowsAsync<McpProtocolException>(async () =>
            await server.Client.CallToolAsync("apply_color", new Dictionary<string, object?> { ["color"] = "green" }, cancellationToken: ct));
        Assert.Equal(McpErrorCode.InvalidParams, ex.ErrorCode);
    }

    [Fact]
    public async Task Disabled_RemovesExtensionToolsAndResource()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync(("Features:Apps", "false"));

        Assert.False(server.Client.ServerCapabilities.Extensions?.ContainsKey(McpApps.ExtensionId) ?? false);
        Assert.DoesNotContain(await server.Client.ListToolsAsync(cancellationToken: ct), t => t.Name is "pick_color" or "apply_color");
        Assert.DoesNotContain(await server.Client.ListResourcesAsync(cancellationToken: ct), r => r.Uri == AppsFeature.ColorPickerUri);
    }

    private static string? Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
}
