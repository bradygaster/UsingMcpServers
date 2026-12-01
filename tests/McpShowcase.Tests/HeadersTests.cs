using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class HeadersTests
{
    private const string Modern = "2026-07-28";

    [Fact]
    public async Task ToolSchema_DeclaresXMcpHeader()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var tool = Assert.Single(await server.Client.ListToolsAsync(cancellationToken: ct), t => t.Name == "get_regional_status");

        Assert.Equal("Region", tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("region").GetProperty("x-mcp-header").GetString());
    }

    [Fact]
    public async Task SdkClient_SendsStandardAndParameterHeaders()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var recorder = new HeaderRecorder();
        await using var client = await server.ConnectAsync(options: null, recorder);

        await client.ListToolsAsync(cancellationToken: ct);
        var result = await client.CallToolAsync("get_regional_status", new Dictionary<string, object?> { ["region"] = "westus" }, cancellationToken: ct);

        Assert.Equal("Region 'westus' is healthy.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        var call = Assert.Single(recorder.Requests, r => r.GetValueOrDefault("Mcp-Method") == "tools/call");
        Assert.Equal("get_regional_status", call["Mcp-Name"]);
        Assert.Equal("westus", call["Mcp-Param-Region"]);
        Assert.Contains(recorder.Requests, r => r.GetValueOrDefault("Mcp-Method") == "tools/list" && !r.ContainsKey("Mcp-Name"));
    }

    [Theory]
    [InlineData("get_regional_status", "eastus")]
    [InlineData("echo", "westus")]
    public async Task MismatchedHeaders_ReturnHeaderMismatchError(string nameHeader, string regionHeader)
    {
        await using var server = await ShowcaseServer.StartAsync();

        var (status, body) = await CallRegionalStatusAsync(server, nameHeader, regionHeader);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(-32020, body["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task MatchingHeaders_Succeed()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var (status, body) = await CallRegionalStatusAsync(server, "get_regional_status", "westus");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Region 'westus' is healthy.", body["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    private static async Task<(HttpStatusCode Status, JsonNode Body)> CallRegionalStatusAsync(ShowcaseServer server, string nameHeader, string regionHeader)
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = server.CreateHttpClient();
        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = "get_regional_status",
                ["arguments"] = new JsonObject { ["region"] = "westus" },
                ["_meta"] = new JsonObject
                {
                    ["io.modelcontextprotocol/protocolVersion"] = Modern,
                    ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", Modern);
        request.Headers.Add("Mcp-Method", "tools/call");
        request.Headers.Add("Mcp-Name", nameHeader);
        request.Headers.Add("Mcp-Param-Region", regionHeader);

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var json = text.Split('\n').FirstOrDefault(l => l.StartsWith("data: ", StringComparison.Ordinal))?["data: ".Length..] ?? text;
        return (response.StatusCode, JsonNode.Parse(json)!);
    }

    private sealed class HeaderRecorder : DelegatingHandler
    {
        public ConcurrentBag<Dictionary<string, string>> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                Requests.Add(request.Headers
                    .Where(h => h.Key.StartsWith("Mcp-", StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase));
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
