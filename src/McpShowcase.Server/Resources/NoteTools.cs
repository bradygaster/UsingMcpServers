using System.ComponentModel;
using McpShowcase.Server.Subscriptions;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Resources;

[McpServerToolType]
public sealed class NoteTools
{
    [McpServerTool(Name = "update_note", Title = "Update note", Idempotent = true, OpenWorld = false)]
    [Description("Replaces the text of a showcase://notes/{id} note (welcome or todo) and tells subscribed clients it changed.")]
    public static async Task<string> UpdateNote(
        IServiceProvider services,
        NoteStore store,
        LegacyResourceSubscriptions legacy,
        [Description("The note ID: welcome or todo.")] string id,
        [Description("The new text.")] string text,
        CancellationToken cancellationToken)
    {
        if (!store.TryUpdate(id, text, out _))
        {
            throw new McpException($"There's no note '{id}'. Notes: {string.Join(", ", store.Ids)}.");
        }

        var uri = NoteStore.UriFor(id);

        // 2026-07-28 clients hear about it on subscriptions/listen; the hub exists only when that feature is on.
        var streams = services.GetService<SubscriptionHub>()?.Publish(new ChangeEvent(ChangeKind.ResourceUpdated, uri)) ?? 0;
        var sessions = await legacy.NotifyUpdatedAsync(uri, cancellationToken);
        return $"Updated {uri}. Offered to {streams} open listen stream(s) (each forwards it only if it subscribed to this URI). Notified {sessions} resources/subscribe session(s).";
    }
}
