using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class ProtocolNegotiationTests
{
    private const string Modern = "2026-07-28";
    private const string Legacy = "2025-11-25";

    [Fact]
    public async Task ServerDiscover_ReturnsVersionsCapabilitiesAndServerInfo()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var (status, body) = await PostAsync(server, "server/discover", Modern);

        Assert.Equal(HttpStatusCode.OK, status);
        var result = body["result"]!;
        Assert.Contains(Modern, result["supportedVersions"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Equal("McpShowcase.Server", result["_meta"]!["io.modelcontextprotocol/serverInfo"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Results_CarryServerInfoInMeta()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var (_, body) = await PostAsync(server, "tools/list", Modern);

        Assert.Equal("McpShowcase.Server", body["result"]!["_meta"]!["io.modelcontextprotocol/serverInfo"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task UnsupportedVersion_ReturnsUnsupportedProtocolVersionError()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var (status, body) = await PostAsync(server, "tools/list", "1999-01-01");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(-32022, body["error"]!["code"]!.GetValue<int>());
        Assert.Contains(Modern, body["error"]!["data"]!["supported"]!.AsArray().Select(v => v!.GetValue<string>()));
    }

    [Theory]
    [InlineData(null, Modern)]
    [InlineData(Legacy, Legacy)]
    public async Task ModernAndInitializeEraClients_CanListAndCallTools(string? pinnedVersion, string expectedVersion)
    {
        Assert.SkipWhen(pinnedVersion is null && ProtocolRevision.Pinned is not null, "N/A: the suite pins every unpinned client.");
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions { ProtocolVersion = pinnedVersion });

        Assert.Equal(expectedVersion, client.NegotiatedProtocolVersion);
        Assert.Contains(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "echo");

        var result = await client.CallToolAsync("echo", new Dictionary<string, object?> { ["message"] = "hi" }, cancellationToken: ct);
        Assert.Equal("hi", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static async Task<(HttpStatusCode Status, JsonNode Body)> PostAsync(ShowcaseServer server, string method, string version)
    {
        using var http = server.CreateHttpClient();
        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = method,
            ["params"] = new JsonObject
            {
                ["_meta"] = new JsonObject
                {
                    ["io.modelcontextprotocol/protocolVersion"] = version,
                    ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", version);
        request.Headers.Add("Mcp-Method", method);

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Successful responses arrive as a single SSE "message" event; errors as plain JSON.
        var json = text.Split('\n').FirstOrDefault(l => l.StartsWith("data: ", StringComparison.Ordinal))?["data: ".Length..] ?? text;
        return (response.StatusCode, JsonNode.Parse(json)!);
    }
}
