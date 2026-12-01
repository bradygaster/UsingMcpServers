using System.Collections.Concurrent;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Resources;

/// <summary>
/// <c>resources/subscribe</c> and <c>resources/unsubscribe</c> for <c>2025-11-25</c> sessions (and stdio). They're
/// removed in <c>2026-07-28</c>, where clients use <c>resourceSubscriptions</c> on <c>subscriptions/listen</c>.
/// </summary>
public sealed class LegacyResourceSubscriptions
{
    // uri -> session ID -> a server for that session. The SDK hands each request its own McpServer wrapper, so
    // sessions are keyed by ID. A stored wrapper can still send after its request ends: the SDK falls back to the
    // session's stream (the GET stream on HTTP).
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, McpServer>> _byUri = new(StringComparer.Ordinal);

    public void Subscribe(string uri, McpServer session) => _byUri.GetOrAdd(uri, _ => new())[KeyFor(session)] = session;

    public void Unsubscribe(string uri, McpServer session)
    {
        if (_byUri.TryGetValue(uri, out var sessions))
        {
            sessions.TryRemove(KeyFor(session), out _);
        }
    }

    // stdio has a single session and no session ID.
    private static string KeyFor(McpServer session) => session.SessionId ?? "stdio";

    /// <summary>Sends <c>notifications/resources/updated</c> to every session subscribed to <paramref name="uri"/>.</summary>
    public async Task<int> NotifyUpdatedAsync(string uri, CancellationToken cancellationToken)
    {
        if (!_byUri.TryGetValue(uri, out var sessions))
        {
            return 0;
        }

        var sent = 0;
        foreach (var (key, session) in sessions)
        {
            try
            {
                await session.SendNotificationAsync(NotificationMethods.ResourceUpdatedNotification, new ResourceUpdatedNotificationParams { Uri = uri }, cancellationToken: cancellationToken);
                sent++;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // The session has gone away; forget it.
                sessions.TryRemove(key, out _);
            }
        }

        return sent;
    }
}
