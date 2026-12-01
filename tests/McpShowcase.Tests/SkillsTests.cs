#pragma warning disable MCPEXP005 // The Skills extension is experimental in SDK 2.4.0.

using McpShowcase.Server.Skills;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class SkillsTests
{
    [Fact]
    public async Task Server_AdvertisesSkillsExtension()
    {
        await using var server = await ShowcaseServer.StartAsync();

        Assert.True(server.Client.ServerCapabilities.SupportsSkills());
        Assert.Contains(SkillsProtocol.ExtensionId, server.Client.ServerCapabilities.Extensions!.Keys);
    }

    [Fact]
    public async Task ListSkills_ReturnsTourSkillWithFullManifest()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var skill = Assert.Single(await server.Client.ListSkillsAsync(cancellationToken: ct));

        Assert.Equal(SkillsFeature.TourSkillUri, skill.Uri);
        Assert.Equal("mcp-showcase-tour", skill.Name);
        Assert.StartsWith("Walk a user through", skill.Description);
        var entries = Assert.IsAssignableFrom<IReadOnlyList<SkillResource>>(skill.Resources.Entries);
        Assert.Equal([SkillsFeature.TourSkillUri, SkillsFeature.FeatureMapUri], entries.Select(e => e.Uri).Order(StringComparer.Ordinal));
        Assert.All(entries, e =>
        {
            Assert.StartsWith("sha256:", e.Digest);
            Assert.True(e.Size > 0);
        });
    }

    [Fact]
    public async Task GetSkill_ReturnsSameEntryAsListing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var listed = Assert.Single(await server.Client.ListSkillsAsync(cancellationToken: ct));
        var fetched = await server.Client.GetSkillAsync(SkillsFeature.TourSkillUri, cancellationToken: ct);

        Assert.Equal(listed.Uri, fetched.Uri);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(listed.Frontmatter, fetched.Frontmatter));
        Assert.Equal(listed.Resources.Entries!.Select(e => e.Digest), fetched.Resources.Entries!.Select(e => e.Digest));
    }

    [Fact]
    public async Task GetSkill_UnknownUri_IsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        await Assert.ThrowsAsync<McpProtocolException>(async () =>
            await server.Client.GetSkillAsync("skill://no-such-skill/SKILL.md", cancellationToken: ct));
    }

    [Theory]
    [InlineData(SkillsFeature.TourSkillUri, "name: mcp-showcase-tour")]
    [InlineData(SkillsFeature.FeatureMapUri, "| MCP Apps | `pick_color`")]
    public async Task ReadSkillResource_VerifiesAgainstManifest(string uri, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var skill = await server.Client.GetSkillAsync(SkillsFeature.TourSkillUri, cancellationToken: ct);

        var result = await server.Client.ReadSkillResourceAsync(skill, uri, cancellationToken: ct);

        var text = Assert.IsType<TextResourceContents>(Assert.Single(result.Contents));
        Assert.Contains(expected, text.Text);
    }

    [Fact]
    public async Task ReadSkillResource_RejectsContentThatDoesNotMatchTheManifest()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var skill = await server.Client.GetSkillAsync(SkillsFeature.TourSkillUri, cancellationToken: ct);

        var tampered = new Skill
        {
            Uri = skill.Uri,
            Frontmatter = skill.Frontmatter,
            Resources = SkillResources.FromResources(skill.Resources.Entries!
                .Select(e => new SkillResource { Uri = e.Uri, Digest = "sha256:" + new string('0', 64), Size = e.Size })),
        };

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await server.Client.ReadSkillResourceAsync(tampered, SkillsFeature.TourSkillUri, cancellationToken: ct));
    }

    [Fact]
    public async Task SkillFiles_AreOrdinaryResources()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var uris = (await server.Client.ListResourcesAsync(cancellationToken: ct)).Select(r => r.Uri).ToList();

        Assert.Contains(SkillsFeature.TourSkillUri, uris);
        Assert.Contains(SkillsFeature.FeatureMapUri, uris);
    }

    [Fact]
    public async Task DisabledFeature_RemovesExtensionAndFiles()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync(("Features:Skills", "false"));

        Assert.False(server.Client.ServerCapabilities.SupportsSkills());
        var uris = (await server.Client.ListResourcesAsync(cancellationToken: ct)).Select(r => r.Uri);
        Assert.DoesNotContain(uris, u => u.StartsWith("skill://", StringComparison.Ordinal));
    }
}
