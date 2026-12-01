using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Xunit;

namespace McpShowcase.AppHost.Tests;

public class AppHostSmokeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    [Fact]
    public async Task AppHost_StartsServer_AndServerDiscoverAnswers()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.McpShowcase_AppHost>(ct);

        // The Inspector is a browser tool fetched with npx; the smoke test only needs the server.
        var inspector = builder.Resources.Single(r => r.Name == "inspector");
        builder.Resources.Remove(inspector);

        await using var app = await builder.BuildAsync(ct).WaitAsync(Timeout, ct);
        await app.StartAsync(ct).WaitAsync(Timeout, ct);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("mcp-server", ct).WaitAsync(Timeout, ct);

        using var http = app.CreateHttpClient("mcp-server");
        const string version = "2026-07-28";
        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "server/discover",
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
        request.Headers.Add("Mcp-Method", "server/discover");

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = text.Split('\n').FirstOrDefault(l => l.StartsWith("data: ", StringComparison.Ordinal))?["data: ".Length..] ?? text;
        var result = JsonNode.Parse(json)!["result"]!;
        Assert.Equal("McpShowcase.Server", (string?)result["_meta"]?["io.modelcontextprotocol/serverInfo"]?["name"]);
        Assert.Contains(result["supportedVersions"]!.AsArray(), v => (string?)v == version);
    }
}
