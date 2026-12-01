using Xunit;

namespace McpShowcase.Tests;

public sealed class FeatureFlagTests
{
    [Fact]
    public async Task AllFeaturesEnabled_AdvertisesToolsResourcesAndPrompts()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var client = server.Client;

        Assert.Equal(ProtocolRevision.Pinned ?? ProtocolRevision.Modern, client.NegotiatedProtocolVersion);
        Assert.NotNull(client.ServerCapabilities.Tools);
        Assert.NotNull(client.ServerCapabilities.Resources);
        Assert.NotNull(client.ServerCapabilities.Prompts);
    }

    [Fact]
    public async Task DisabledFeatures_AreRemovedFromDiscoveredCapabilities()
    {
        await using var server = await ShowcaseServer.StartAsync(("Features:Resources", "false"), ("Features:Prompts", "false"), ("Features:Apps", "false"), ("Features:Skills", "false"));
        var client = server.Client;

        Assert.NotNull(client.ServerCapabilities.Tools);
        Assert.Null(client.ServerCapabilities.Resources);
        Assert.Null(client.ServerCapabilities.Prompts);
    }
}
