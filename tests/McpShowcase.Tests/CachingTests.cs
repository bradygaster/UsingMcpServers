using System.Text;
using System.Text.Json.Nodes;
using McpShowcase.Server.Caching;
using McpShowcase.Server.Resources;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class CachingTests
{
    private const string Modern = "2026-07-28";

    [Fact]
    public async Task ServerDiscover_CarriesPublicTenMinuteHints()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var result = await PostAsync(server, "server/discover");

        Assert.Equal((long)CachingFeature.DiscoverTtl.TotalMilliseconds, result["ttlMs"]!.GetValue<long>());
        Assert.Equal("public", result["cacheScope"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("prompts/list")]
    [InlineData("resources/list")]
    [InlineData("resources/templates/list")]
    public async Task SharedLists_ArePublicWithListTtl(string method)
    {
        await using var server = await ShowcaseServer.StartAsync();

        var result = await PostAsync(server, method);

        Assert.Equal((long)CachingFeature.ListTtl.TotalMilliseconds, result["ttlMs"]!.GetValue<long>());
        Assert.Equal("public", result["cacheScope"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsList_KeepsListTtlButStaysPrivate_BecauseVisibilityDependsOnTheCaller()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var result = await PostAsync(server, "tools/list");

        Assert.Equal((long)CachingFeature.ListTtl.TotalMilliseconds, result["ttlMs"]!.GetValue<long>());
        Assert.Equal("private", result["cacheScope"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("showcase://guide", 3_600_000L, "public")]
    [InlineData("showcase://logo.png", 3_600_000L, "public")]
    [InlineData("showcase://about", 3_600_000L, "public")]
    [InlineData("showcase://notes/welcome", 30_000L, "public")]
    [InlineData("showcase://me", 60_000L, "private")]
    public async Task ResourcesRead_CarriesPerResourceHints(string uri, long ttlMs, string scope)
    {
        await using var server = await ShowcaseServer.StartAsync();

        var result = await PostAsync(server, "resources/read", new JsonObject { ["uri"] = uri });

        Assert.Equal(ttlMs, result["ttlMs"]!.GetValue<long>());
        Assert.Equal(scope, result["cacheScope"]!.GetValue<string>());
    }

    [Fact]
    public async Task PerUserResource_NamesTheCaller()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var result = await client.ReadResourceAsync(ShowcaseResources.MeUri, cancellationToken: ct);

        Assert.Equal(ProtocolRevision.IsLegacy ? null : CacheScope.Private, result.CacheScope);
        Assert.Equal("You are anonymous.", Assert.IsType<TextResourceContents>(Assert.Single(result.Contents)).Text);
    }

    [Fact]
    public async Task ToolsList_ReturnsTheSameOrderEveryTime()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var first = (await client.ListToolsAsync(new ListToolsRequestParams(), ct)).Tools.Select(t => t.Name).ToList();
        for (var i = 0; i < 5; i++)
        {
            var again = (await client.ListToolsAsync(new ListToolsRequestParams(), ct)).Tools.Select(t => t.Name).ToList();
            Assert.Equal(first, again);
        }
    }

    [Fact]
    public async Task LegacyClients_GetNoCacheHints()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions { ProtocolVersion = "2025-11-25" });

        var resources = await client.ListResourcesAsync(new ListResourcesRequestParams(), ct);
        var read = await client.ReadResourceAsync(ShowcaseResources.MeUri, cancellationToken: ct);

        var tools = await client.ListToolsAsync(new ListToolsRequestParams(), ct);
        Assert.Null(tools.CacheScope);
        Assert.Null(resources.TimeToLive);
        Assert.Null(resources.CacheScope);
        Assert.Null(read.TimeToLive);
        Assert.Null(read.CacheScope);
    }

    private static async Task<JsonNode> PostAsync(ShowcaseServer server, string method, JsonObject? parameters = null)
    {
        using var http = server.CreateHttpClient();
        parameters ??= [];
        parameters["_meta"] = new JsonObject
        {
            ["io.modelcontextprotocol/protocolVersion"] = Modern,
            ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
        };
        var payload = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = parameters };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", Modern);
        request.Headers.Add("Mcp-Method", method);
        if (parameters["uri"] is { } uri)
        {
            request.Headers.Add("Mcp-Name", uri.GetValue<string>());
        }

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var json = text.Split('\n').FirstOrDefault(l => l.StartsWith("data: ", StringComparison.Ordinal))?["data: ".Length..] ?? text;
        var body = JsonNode.Parse(json)!;
        return body["result"] ?? throw new InvalidOperationException($"{method} failed: {json}");
    }
}
