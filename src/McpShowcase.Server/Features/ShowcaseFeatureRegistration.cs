using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Features;

public static class ShowcaseFeatureRegistration
{
    public const string ConfigurationSection = "Features";

    /// <summary>All feature modules defined in this assembly, ordered by name.</summary>
    public static IReadOnlyList<IShowcaseFeature> DiscoverFeatures() =>
        typeof(IShowcaseFeature).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IShowcaseFeature).IsAssignableFrom(t))
            .Select(t => (IShowcaseFeature)Activator.CreateInstance(t)!)
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .ToList();

    public static bool IsEnabled(IConfiguration configuration, string featureName) =>
        configuration.GetValue($"{ConfigurationSection}:{featureName}", defaultValue: true);

    /// <summary>Registers every enabled feature module.</summary>
    public static IMcpServerBuilder AddShowcaseFeatures(this IMcpServerBuilder mcp, IConfiguration configuration)
    {
        foreach (var feature in DiscoverFeatures().Where(f => IsEnabled(configuration, f.Name)))
        {
            feature.Configure(mcp, mcp.Services);
        }

        return mcp;
    }
}
