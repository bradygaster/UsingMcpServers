using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Subscriptions;

public sealed record PublishResult(string Kind, string? Uri, int Streams);

/// <summary>
/// A controlled event source for demos and tests. Real catalog changes are owned by later features;
/// this tool only publishes the notification so clients' reactions can be observed.
/// </summary>
[McpServerToolType]
public sealed class SubscriptionFixtureTools
{
    [McpServerTool(Name = "subscriptions_publish", UseStructuredContent = true)]
    [Description("Publishes a change notification to every open subscriptions/listen stream that opted in to it. Returns how many open streams received the event.")]
    public static PublishResult Publish(
        SubscriptionHub hub,
        [Description("tools, prompts, resources (list changed) or resource (one resource updated).")] string kind,
        [Description("Resource URI; required when kind is resource.")] string? uri = null)
    {
        var change = kind switch
        {
            "tools" => new ChangeEvent(ChangeKind.ToolsListChanged),
            "prompts" => new ChangeEvent(ChangeKind.PromptsListChanged),
            "resources" => new ChangeEvent(ChangeKind.ResourcesListChanged),
            "resource" when !string.IsNullOrWhiteSpace(uri) => new ChangeEvent(ChangeKind.ResourceUpdated, uri),
            "resource" => throw new McpException("A uri is required when kind is 'resource'."),
            _ => throw new McpException($"Unknown kind '{kind}'. Use tools, prompts, resources or resource."),
        };

        return new PublishResult(kind, change.Uri, hub.Publish(change));
    }
}
