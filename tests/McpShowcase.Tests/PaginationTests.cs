using McpShowcase.Server.Pagination;
using McpShowcase.Server.Resources;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class PaginationTests
{
    private static Task<ShowcaseServer> StartLargeAsync() => ShowcaseServer.StartAsync(("Features:LargeCatalog", "true"));

    [Fact]
    public async Task ToolPages_CoverEveryGeneratedToolOnce_WithStableCursors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartLargeAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var first = await WalkAsync(cursor => client.ListToolsAsync(new ListToolsRequestParams { Cursor = cursor }, ct).AsTask(), r => r.Tools.Select(t => t.Name), r => r.NextCursor);
        var second = await WalkAsync(cursor => client.ListToolsAsync(new ListToolsRequestParams { Cursor = cursor }, ct).AsTask(), r => r.Tools.Select(t => t.Name), r => r.NextCursor);

        Assert.Equal(2, first.Pages.Count);
        Assert.Equal(first.Cursors, second.Cursors);
        Assert.Equal(first.Pages, second.Pages);

        var all = first.Pages.SelectMany(p => p).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(Enumerable.Range(0, 100).Select(LargeCatalogFeature.ToolName), all.Where(n => n.StartsWith(LargeCatalogFeature.ToolPrefix, StringComparison.Ordinal)));
        Assert.Contains("echo", first.Pages[0]);
        Assert.DoesNotContain("echo", first.Pages[1]);
    }

    [Fact]
    public async Task ResourcePages_CoverEveryGeneratedResourceOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartLargeAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var walk = await WalkAsync(cursor => client.ListResourcesAsync(new ListResourcesRequestParams { Cursor = cursor }, ct).AsTask(), r => r.Resources.Select(x => x.Uri), r => r.NextCursor);

        Assert.Equal(10, walk.Pages.Count);
        var all = walk.Pages.SelectMany(p => p).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(Enumerable.Range(0, 500).Select(LargeCatalogFeature.ResourceUri), all.Where(u => u.StartsWith(LargeCatalogFeature.ResourcePrefix, StringComparison.Ordinal)));
        Assert.Contains(ShowcaseResources.GuideUri, walk.Pages[0]);
    }

    [Fact]
    public async Task ConvenienceMethods_FollowCursorsToTheEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartLargeAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var tools = await client.ListToolsAsync(cancellationToken: ct);
        var resources = await client.ListResourcesAsync(cancellationToken: ct);

        Assert.Equal(100, tools.Count(t => t.Name.StartsWith(LargeCatalogFeature.ToolPrefix, StringComparison.Ordinal)));
        Assert.Equal(500, resources.Count(r => r.Uri.StartsWith(LargeCatalogFeature.ResourcePrefix, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task GeneratedItems_CanBeCalledAndRead_AndUnknownOnesFail()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartLargeAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var call = await client.CallToolAsync("catalog_tool_042", cancellationToken: ct);
        Assert.Equal("catalog_tool_042 called.", Assert.IsType<TextContentBlock>(Assert.Single(call.Content)).Text);

        var read = await client.ReadResourceAsync("showcase://catalog/499", cancellationToken: ct);
        Assert.Equal("Catalog entry 499.", Assert.IsType<TextResourceContents>(Assert.Single(read.Contents)).Text);

        Assert.Equal("hi", Assert.IsType<TextContentBlock>(Assert.Single((await client.CallToolAsync("echo", new Dictionary<string, object?> { ["message"] = "hi" }, cancellationToken: ct)).Content)).Text);

        await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("catalog_tool_100", cancellationToken: ct));
        await Assert.ThrowsAsync<McpProtocolException>(async () => await client.ReadResourceAsync("showcase://catalog/500", cancellationToken: ct));
    }

    [Theory]
    [InlineData("not base64!")]
    [InlineData("dG9vbHM6OTk5")] // "tools:999", past the end
    [InlineData("cmVzb3VyY2VzOjUw")] // "resources:50", a resources cursor on tools/list
    public async Task InvalidCursor_IsInvalidParams(string cursor)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartLargeAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var ex = await Assert.ThrowsAsync<McpProtocolException>(async () => await client.ListToolsAsync(new ListToolsRequestParams { Cursor = cursor }, ct));

        Assert.Equal(McpErrorCode.InvalidParams, ex.ErrorCode);
    }

    [Fact]
    public async Task ByDefault_TheCatalogIsOff_AndListsFitOnePage()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var page = await client.ListToolsAsync(new ListToolsRequestParams(), ct);

        Assert.Null(page.NextCursor);
        Assert.DoesNotContain(page.Tools, t => t.Name.StartsWith(LargeCatalogFeature.ToolPrefix, StringComparison.Ordinal));
    }

    private static async Task<(List<List<string>> Pages, List<string?> Cursors)> WalkAsync<TResult>(
        Func<string?, Task<TResult>> list, Func<TResult, IEnumerable<string>> items, Func<TResult, string?> next)
    {
        var pages = new List<List<string>>();
        var cursors = new List<string?>();
        string? cursor = null;
        do
        {
            var result = await list(cursor);
            pages.Add([.. items(result)]);
            cursor = next(result);
            cursors.Add(cursor);
        }
        while (cursor is not null && pages.Count < 100);

        return (pages, cursors);
    }
}
