using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using McpShowcase.Server.Authentication;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Client;
using Xunit;

namespace McpShowcase.Tests;

public sealed class AuthenticationTests
{
    private const string Modern = "2026-07-28";
    // RFC 9728 inserts the well-known segment before the resource path; the MCP endpoint path is "/".
    private const string ResourceMetadataUrl = "http://localhost/.well-known/oauth-protected-resource/";

    private static readonly (string Key, string Value)[] Protected =
    [
        ("Authentication:Enabled", "true"),
        ("Authentication:Issuer", "https://issuer.showcase.test/"),
        ("Authentication:Audience", "http://localhost/"),
        ("Authentication:SigningKey", "synthetic-test-signing-key-0123456789abcdef"),
    ];

    private static string MintToken(params (string Key, string Value)[] overrides)
    {
        var settings = Protected.ToDictionary(s => s.Key, s => (string?)s.Value);
        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return ShowcaseAuthentication.MintDevelopmentToken(configuration);
    }

    private static Task<ShowcaseServer> StartProtectedAsync(string token) =>
        ShowcaseServer.StartAsync(configureServices: null, [new BearerHandler(token)], Protected);

    private static async Task<HttpResponseMessage> PostToolsListAsync(HttpClient http, string? token)
    {
        var payload = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/list",
            ["params"] = new JsonObject
            {
                ["_meta"] = new JsonObject
                {
                    ["io.modelcontextprotocol/protocolVersion"] = Modern,
                    ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                },
            },
        };
        var request = new HttpRequestMessage(HttpMethod.Post, "/")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", Modern);
        request.Headers.Add("Mcp-Method", "tools/list");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task UnauthenticatedRequest_Gets401WithResourceMetadataPointer()
    {
        await using var server = await StartProtectedAsync(MintToken());
        using var http = server.CreateHttpClient();

        using var response = await PostToolsListAsync(http, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains($"resource_metadata=\"{ResourceMetadataUrl}\"", challenge.Parameter);
    }

    [Fact]
    public async Task AdvertisedResourceMetadata_NamesIssuerResourceAndScopes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartProtectedAsync(MintToken());
        using var http = server.CreateHttpClient();

        var metadata = JsonNode.Parse(await http.GetStringAsync(ResourceMetadataUrl, ct))!;

        Assert.Equal("http://localhost/", metadata["resource"]!.GetValue<string>());
        Assert.Equal("https://issuer.showcase.test/", Assert.Single(metadata["authorization_servers"]!.AsArray())!.GetValue<string>());
        Assert.Equal(ShowcaseAuthentication.ToolsScope, Assert.Single(metadata["scopes_supported"]!.AsArray())!.GetValue<string>());
    }

    [Fact]
    public async Task AuthenticatedClient_CanListAndCallTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartProtectedAsync(MintToken());

        var tools = await server.Client.ListToolsAsync(cancellationToken: ct);
        var result = await server.Client.CallToolAsync("echo", new Dictionary<string, object?> { ["message"] = "hi" }, cancellationToken: ct);

        Assert.Contains(tools, t => t.Name == "echo");
        Assert.NotEqual(true, result.IsError);
    }

    [Theory]
    [InlineData("Authentication:Audience", "http://some-other-resource/")]
    [InlineData("Authentication:Issuer", "https://untrusted-issuer.test/")]
    [InlineData("Authentication:SigningKey", "a-different-synthetic-signing-key-abcdef0123")]
    public async Task TokenForAnotherAudienceIssuerOrKey_IsRejected(string key, string value)
    {
        await using var server = await StartProtectedAsync(MintToken());
        using var http = server.CreateHttpClient();

        using var response = await PostToolsListAsync(http, MintToken((key, value)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DefaultProfile_StaysUnauthenticated()
    {
        await using var server = await ShowcaseServer.StartAsync();
        using var http = server.CreateHttpClient();

        using var response = await PostToolsListAsync(http, token: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class BearerHandler(string token) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
