using System.Net;
using System.Text.Json;

namespace McpShowcase.Server.WireTrace;

public static class WireTraceEndpoint
{
    public const string Path = "/_showcase/trace";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Maps <c>GET /_showcase/trace</c> (server-sent events) when the wire trace is on. Otherwise maps nothing, so the
    /// path is a 404. Each event replays the buffer first, then streams live; <c>Last-Event-ID</c> skips what the
    /// caller has already seen.
    /// </summary>
    public static WebApplication MapShowcaseWireTrace(this WebApplication app)
    {
        if (!WireTraceFeature.Activate(app.Services, app.Configuration, app.Environment))
        {
            return app;
        }

        app.MapGet(Path, async (HttpContext http, WireTraceBuffer buffer) =>
        {
            if (!IsLocal(http.Request, http.Connection.RemoteIpAddress))
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            long.TryParse(http.Request.Headers["Last-Event-ID"].ToString(), out var after);

            http.Response.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";

            var ct = http.RequestAborted;
            var (replay, live, subscription) = buffer.Subscribe();
            using (subscription)
            {
                try
                {
                    await http.Response.WriteAsync(": wire trace\n\n", ct);
                    foreach (var evt in replay.Where(e => e.Seq > after))
                    {
                        await WriteAsync(http.Response, evt, ct);
                    }

                    await http.Response.Body.FlushAsync(ct);
                    await foreach (var evt in live.ReadAllAsync(ct))
                    {
                        await WriteAsync(http.Response, evt, ct);
                        await http.Response.Body.FlushAsync(ct);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                }
            }
        }).ExcludeFromDescription();

        return app;
    }

    /// <summary>
    /// Loopback callers only. A <c>localhost</c>-style Host header blocks DNS rebinding, and refusing forwarded
    /// requests keeps the feed off reverse proxies such as the opt-in Dev Tunnel, which connect from loopback.
    /// In-memory test hosts have no remote address.
    /// </summary>
    internal static bool IsLocal(HttpRequest request, IPAddress? remote)
    {
        if (remote is not null && !IPAddress.IsLoopback(remote))
        {
            return false;
        }

        if (request.Headers.ContainsKey("X-Forwarded-For") || request.Headers.ContainsKey("X-Forwarded-Host") || request.Headers.ContainsKey("Forwarded"))
        {
            return false;
        }

        var host = request.Host.Host;
        return host is "localhost" or "127.0.0.1" or "[::1]" or "::1";
    }

    private static Task WriteAsync(HttpResponse response, WireTraceEvent evt, CancellationToken ct) =>
        response.WriteAsync($"id: {evt.Seq}\nevent: trace\ndata: {JsonSerializer.Serialize(evt, JsonOptions)}\n\n", ct);
}
