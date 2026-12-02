using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace McpShowcase.Server.WireTrace;

/// <summary>
/// Bounded in-memory record of recent JSON-RPC traffic plus live fan-out to subscribers. Recording is a no-op until
/// <see cref="Enabled"/> is set, which only happens in Development with <c>Showcase:Trace:Enabled=true</c>.
/// </summary>
public sealed class WireTraceBuffer(int capacity = WireTraceBuffer.DefaultCapacity)
{
    public const int DefaultCapacity = 500;
    public const string Redacted = "[redacted]";

    private static readonly HashSet<string> SecretKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "authorization", "proxy-authorization", "cookie", "set-cookie", "token", "access_token", "accessToken",
        "refresh_token", "refreshToken", "id_token", "idToken", "bearer", "apikey", "api_key", "apiKey", "x-api-key",
        "client_secret", "clientSecret", "password", "passphrase", "secret", "privateKey", "private_key",
    };

    private readonly Lock _gate = new();
    private readonly Queue<WireTraceEvent> _events = new();
    private readonly List<Channel<WireTraceEvent>> _subscribers = [];
    private readonly ConcurrentDictionary<(string? Session, string Direction, string Id), string> _pendingMethods = new();
    private long _seq;

    public int Capacity { get; } = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    public volatile bool Enabled;

    public void Record(string direction, JsonRpcMessage message, string? sessionId)
    {
        if (!Enabled)
        {
            return;
        }

        var payload = JsonSerializer.SerializeToNode(message, McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(JsonRpcMessage)))!;
        Redact(payload);

        string kind;
        string? id = null, method = null;
        switch (message)
        {
            case JsonRpcRequest request:
                (kind, id, method) = ("request", request.Id.ToString(), request.Method);
                TrackPending(sessionId, direction, id, method);
                break;
            case JsonRpcNotification notification:
                (kind, method) = ("notification", notification.Method);
                break;
            case JsonRpcError error:
                (kind, id) = ("error", error.Id.ToString());
                method = TakePending(sessionId, Opposite(direction), id);
                break;
            case JsonRpcResponse response:
                (kind, id) = ("response", response.Id.ToString());
                method = TakePending(sessionId, Opposite(direction), id);
                break;
            default:
                kind = "unknown";
                break;
        }

        var parameters = payload["params"] as JsonObject;
        var meta = parameters?["_meta"] as JsonObject;

        lock (_gate)
        {
            var evt = new WireTraceEvent
            {
                Seq = ++_seq,
                Timestamp = DateTimeOffset.UtcNow,
                Direction = direction,
                Kind = kind,
                Id = id,
                Method = method,
                SessionId = sessionId,
                ProgressToken = AsString(meta?["progressToken"]) ?? (method == NotificationMethods.ProgressNotification ? AsString(parameters?["progressToken"]) : null),
                Traceparent = AsString(meta?["traceparent"]),
                Payload = payload,
            };

            _events.Enqueue(evt);
            while (_events.Count > Capacity)
            {
                _events.Dequeue();
            }

            foreach (var subscriber in _subscribers)
            {
                subscriber.Writer.TryWrite(evt);
            }
        }
    }

    /// <summary>Events currently held, oldest first.</summary>
    public IReadOnlyList<WireTraceEvent> Snapshot()
    {
        lock (_gate)
        {
            return [.. _events];
        }
    }

    /// <summary>Atomically returns the replay buffer and a reader for everything recorded after it.</summary>
    public (IReadOnlyList<WireTraceEvent> Replay, ChannelReader<WireTraceEvent> Live, IDisposable Subscription) Subscribe()
    {
        var channel = Channel.CreateBounded<WireTraceEvent>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });

        lock (_gate)
        {
            _subscribers.Add(channel);
            return ([.. _events], channel.Reader, new Unsubscriber(this, channel));
        }
    }

    /// <summary>Replaces values under secret-looking keys anywhere in <paramref name="node"/>.</summary>
    public static void Redact(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (IsSecretKey(key))
                    {
                        obj[key] = Redacted;
                    }
                    else
                    {
                        Redact(obj[key]);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    Redact(item);
                }

                break;
        }
    }

    // progressToken, nextCursor and similar protocol fields aren't secrets, so match whole keys, not substrings,
    // except for the unambiguous "password" and "secret".
    private static bool IsSecretKey(string key) =>
        SecretKeys.Contains(key)
        || key.Contains("password", StringComparison.OrdinalIgnoreCase)
        || key.Contains("secret", StringComparison.OrdinalIgnoreCase);

    private void TrackPending(string? sessionId, string direction, string id, string method)
    {
        // Responses that never arrive (cancelled calls, dropped streams) must not grow this without bound.
        if (_pendingMethods.Count >= Capacity * 4)
        {
            _pendingMethods.Clear();
        }

        _pendingMethods[(sessionId, direction, id)] = method;
    }

    private string? TakePending(string? sessionId, string direction, string id) =>
        _pendingMethods.TryRemove((sessionId, direction, id), out var method) ? method : null;

    private static string Opposite(string direction) => direction == WireTraceFeature.Inbound ? WireTraceFeature.Outbound : WireTraceFeature.Inbound;

    private static string? AsString(JsonNode? node) => node is JsonValue value ? value.ToJsonString().Trim('"') : null;

    private sealed class Unsubscriber(WireTraceBuffer buffer, Channel<WireTraceEvent> channel) : IDisposable
    {
        public void Dispose()
        {
            lock (buffer._gate)
            {
                buffer._subscribers.Remove(channel);
            }

            channel.Writer.TryComplete();
        }
    }
}
