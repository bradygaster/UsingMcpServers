using System.Collections.Concurrent;
using System.Threading.Channels;

namespace McpShowcase.Server.Subscriptions;

public enum ChangeKind
{
    ToolsListChanged,
    PromptsListChanged,
    ResourcesListChanged,
    ResourceUpdated,
}

public sealed record ChangeEvent(ChangeKind Kind, string? Uri = null);

/// <summary>
/// In-process event source for <c>subscriptions/listen</c> streams. Each open stream gets its own
/// unbounded channel, so a slow client never blocks publishers or other streams.
/// </summary>
public sealed class SubscriptionHub
{
    private readonly ConcurrentDictionary<Guid, Channel<ChangeEvent>> _listeners = new();

    public int ListenerCount => _listeners.Count;

    public Listener Listen()
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateUnbounded<ChangeEvent>(new() { SingleReader = true });
        _listeners[id] = channel;
        return new Listener(this, id, channel.Reader);
    }

    /// <summary>Publishes an event to every open stream and returns how many streams received it.</summary>
    public int Publish(ChangeEvent change)
    {
        var delivered = 0;
        foreach (var channel in _listeners.Values)
        {
            if (channel.Writer.TryWrite(change))
            {
                delivered++;
            }
        }

        return delivered;
    }

    public sealed class Listener(SubscriptionHub hub, Guid id, ChannelReader<ChangeEvent> reader) : IDisposable
    {
        public ChannelReader<ChangeEvent> Reader => reader;

        public void Dispose()
        {
            if (hub._listeners.TryRemove(id, out var channel))
            {
                channel.Writer.TryComplete();
            }
        }
    }
}
