#pragma warning disable MCPEXP005 // The Skills extension is experimental in SDK 2.4.0.

using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Skills;

namespace McpShowcase.Server.Skills;

/// <summary>
/// Skills extension (SEP-2640): serves the Agent Skills under <c>Skills/content</c>. Each immediate
/// subdirectory with a <c>SKILL.md</c> becomes a skill listed by <c>skills/list</c> and <c>skills/get</c>,
/// and every file in it is served as an ordinary <c>skill://</c> resource.
/// </summary>
public sealed class SkillsFeature : IShowcaseFeature
{
    public const string TourSkillUri = "skill://mcp-showcase-tour/SKILL.md";
    public const string FeatureMapUri = "skill://mcp-showcase-tour/references/feature-map.md";

    public static string ContentDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "Skills", "content");

    public string Name => "Skills";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithSkillsFromSubdirectories(ContentDirectory);
}
