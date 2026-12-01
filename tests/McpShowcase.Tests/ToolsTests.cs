using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class ToolsTests
{
    private static async Task<Tool> GetToolAsync(McpClient client, string name, CancellationToken ct) =>
        Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == name).ProtocolTool;

    [Theory]
    [InlineData("list_notes", "List notes", true, false, true, false)]
    [InlineData("save_note", "Save note", false, false, true, false)]
    [InlineData("delete_all_notes", "Delete all notes", false, true, true, false)]
    [InlineData("roll_dice", "Roll dice", true, false, false, true)]
    public async Task ToolsList_AdvertisesAnnotations(string name, string title, bool readOnly, bool destructive, bool idempotent, bool openWorld)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var annotations = (await GetToolAsync(server.Client, name, ct)).Annotations;

        Assert.NotNull(annotations);
        Assert.Equal(title, annotations.Title);
        Assert.Equal(readOnly, annotations.ReadOnlyHint);
        Assert.Equal(idempotent, annotations.IdempotentHint);
        Assert.Equal(openWorld, annotations.OpenWorldHint);
        if (!readOnly)
        {
            Assert.Equal(destructive, annotations.DestructiveHint);
        }
    }

    [Fact]
    public async Task StructuredTool_PublishesOutputSchemaAndReturnsStructuredContent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var tool = await GetToolAsync(server.Client, "get_weather", ct);
        Assert.NotNull(tool.OutputSchema);
        var properties = tool.OutputSchema.Value.GetProperty("properties");
        Assert.True(properties.TryGetProperty("city", out _));
        Assert.True(properties.TryGetProperty("temperatureC", out _));
        Assert.True(properties.TryGetProperty("conditions", out _));

        var result = await server.Client.CallToolAsync("get_weather", new Dictionary<string, object?> { ["city"] = "Seattle" }, cancellationToken: ct);
        Assert.NotEqual(true, result.IsError);
        Assert.NotNull(result.StructuredContent);
        Assert.Equal("Seattle", result.StructuredContent.Value.GetProperty("city").GetString());
        Assert.Equal(JsonValueKind.Number, result.StructuredContent.Value.GetProperty("temperatureC").ValueKind);
        Assert.Contains(result.Content, c => c is TextContentBlock);
    }

    [Fact]
    public async Task ContentTools_ReturnEachContentBlockType()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var client = server.Client;

        var image = Assert.Single((await client.CallToolAsync("get_image", cancellationToken: ct)).Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, image.DecodedData.Slice(0, 4).ToArray());

        var audio = Assert.IsType<AudioContentBlock>(Assert.Single((await client.CallToolAsync("get_audio", cancellationToken: ct)).Content));
        Assert.Equal("audio/wav", audio.MimeType);
        Assert.Equal("RIFF"u8.ToArray(), audio.DecodedData.Slice(0, 4).ToArray());

        var link = Assert.IsType<ResourceLinkBlock>(Assert.Single((await client.CallToolAsync("get_resource_link", cancellationToken: ct)).Content));
        Assert.Equal("showcase://about", link.Uri);
        var linked = await client.ReadResourceAsync(link.Uri, cancellationToken: ct);
        Assert.Contains("McpShowcase.Server", Assert.IsType<TextResourceContents>(Assert.Single(linked.Contents)).Text);

        var embedded = (await client.CallToolAsync("get_embedded_resource", cancellationToken: ct)).Content.Cast<EmbeddedResourceBlock>().ToList();
        Assert.Equal(2, embedded.Count);
        Assert.IsType<TextResourceContents>(embedded[0].Resource);
        Assert.Equal("image/png", Assert.IsType<BlobResourceContents>(embedded[1].Resource).MimeType);
    }

    [Fact]
    public async Task ToolExecutionError_IsReturnedAsIsErrorResult()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var result = await server.Client.CallToolAsync("divide", new Dictionary<string, object?> { ["a"] = 1, ["b"] = 0 }, cancellationToken: ct);

        Assert.True(result.IsError);
        Assert.Contains("divide by zero", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task ProtocolError_IsThrownAsJsonRpcError()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var ex = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.CallToolAsync("fail_with_protocol_error", cancellationToken: ct).AsTask());

        Assert.Equal(McpErrorCode.InvalidParams, ex.ErrorCode);
    }

    [Fact]
    public async Task DestructiveAndReadOnlyTools_ChangeAndReadState()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var client = server.Client;

        await client.CallToolAsync("save_note", new Dictionary<string, object?> { ["name"] = "tools-test", ["text"] = "x" }, cancellationToken: ct);
        var listed = await client.CallToolAsync("list_notes", cancellationToken: ct);
        Assert.Contains("tools-test", listed.StructuredContent?.ToString() ?? string.Join(" ", listed.Content.OfType<TextContentBlock>().Select(t => t.Text)));

        var deleted = await client.CallToolAsync("delete_all_notes", cancellationToken: ct);
        Assert.NotEqual(true, deleted.IsError);
    }
}
