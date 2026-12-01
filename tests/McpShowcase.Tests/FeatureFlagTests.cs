using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ModelContextProtocol.Client;
using Xunit;

namespace McpShowcase.Tests;

public sealed class FeatureFlagTests
{
    [Fact]
    public async Task AllFeaturesEnabled_AdvertisesToolsResourcesAndPrompts()
    {
        await using var client = await ConnectAsync();

        Assert.Equal("2026-07-28", client.NegotiatedProtocolVersion);
        Assert.NotNull(client.ServerCapabilities.Tools);
        Assert.NotNull(client.ServerCapabilities.Resources);
        Assert.NotNull(client.ServerCapabilities.Prompts);
    }

    [Fact]
    public async Task DisabledFeatures_AreRemovedFromDiscoveredCapabilities()
    {
        await using var client = await ConnectAsync(("Features:Resources", "false"), ("Features:Prompts", "false"));

        Assert.NotNull(client.ServerCapabilities.Tools);
        Assert.Null(client.ServerCapabilities.Resources);
        Assert.Null(client.ServerCapabilities.Prompts);
    }

    private static async Task<McpClient> ConnectAsync(params (string Key, string Value)[] settings)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            foreach (var (key, value) in settings)
            {
                b.UseSetting(key, value);
            }
        });

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(factory.Server.BaseAddress, "/"),
                TransportMode = HttpTransportMode.StreamableHttp,
            },
            factory.CreateClient(),
            ownsHttpClient: true);

        return await McpClient.CreateAsync(transport, cancellationToken: TestContext.Current.CancellationToken);
    }
}
