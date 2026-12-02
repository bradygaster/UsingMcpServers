using Aspire.Hosting;
using Aspire.Hosting.DevTunnels;
using Aspire.Hosting.Testing;
using Xunit;

namespace McpShowcase.AppHost.Tests;

public class PublicTunnelTests
{
    [Fact]
    public async Task ByDefault_NoTunnelIsDeclared()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.McpShowcase_AppHost>(TestContext.Current.CancellationToken);

        Assert.Empty(builder.Resources.OfType<DevTunnelResource>());
    }

    [Theory]
    [InlineData(new[] { "--PublicTunnel:Enabled=true" }, false)]
    [InlineData(new[] { "--PublicTunnel:Enabled=true", "--PublicTunnel:AllowAnonymous=true" }, true)]
    public async Task Enabled_DeclaresTunnel_AnonymousOnlyWhenRequested(string[] args, bool anonymous)
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.McpShowcase_AppHost>(args, TestContext.Current.CancellationToken);

        var tunnel = Assert.Single(builder.Resources.OfType<DevTunnelResource>());
        Assert.Equal("public-mcp", tunnel.Name);
        Assert.Equal(anonymous, tunnel.Options.AllowAnonymous);
    }
}
