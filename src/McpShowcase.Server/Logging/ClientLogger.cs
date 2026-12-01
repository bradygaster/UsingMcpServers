// MCP logging is deprecated in 2026-07-28 (SEP-2577); this feature demonstrates it on purpose.
#pragma warning disable MCP9005

using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Logging;

/// <summary>
/// Writes every event to the server's own <see cref="ILogger"/> (console/stderr and OpenTelemetry), and
/// also sends it to the client as <c>notifications/message</c> when the client asked for that level.
/// </summary>
/// <remarks>
/// On <c>2026-07-28</c>, the level comes from the request's <c>_meta</c> <c>io.modelcontextprotocol/logLevel</c>
/// (<see cref="JsonRpcMessageContext.LogLevel"/>), and without it nothing is sent. On <c>2025-11-25</c>, the level
/// comes from <c>logging/setLevel</c> (<see cref="McpServer.LoggingLevel"/>). MCP C# SDK 2.4.0 parses the
/// per-request level but its <c>AsClientLoggerProvider</c> only reads <see cref="McpServer.LoggingLevel"/>, so it
/// sends nothing for stateless <c>2026-07-28</c> requests. This logger reads both.
/// </remarks>
public sealed class ClientLogger(McpServer server, LoggingLevel? clientLevel, ILogger serverLogger, string category) : ILogger
{
    public static ClientLogger For<TParams>(RequestContext<TParams> request, ILogger serverLogger, string category)
    {
        var level = request.JsonRpcRequest.Context?.LogLevel ?? request.Server.LoggingLevel;
        return new ClientLogger(request.Server, level, serverLogger, category);
    }

    /// <summary>The level the client asked for, or null when it gets no log notifications.</summary>
    public LoggingLevel? ClientLevel => clientLevel;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => serverLogger.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => serverLogger.IsEnabled(logLevel) || SendsToClient(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        serverLogger.Log(logLevel, eventId, state, exception, formatter);

        if (SendsToClient(logLevel))
        {
            var notification = new LoggingMessageNotificationParams
            {
                Level = ToMcp(logLevel),
                Logger = category,
                Data = JsonSerializer.SerializeToElement(formatter(state, exception)),
            };

            // Not awaited, so a log line never blocks or fails the request, but chained so lines arrive in order.
            lock (_gate)
            {
                _pending = SendAfterAsync(_pending, notification);
            }
        }
    }

    /// <summary>
    /// Waits for queued notifications. Call it before returning: on a stateless request, the response stream closes
    /// with the result, and anything sent after that is lost.
    /// </summary>
    public Task FlushAsync()
    {
        lock (_gate)
        {
            return _pending;
        }
    }

    private readonly Lock _gate = new();
    private Task _pending = Task.CompletedTask;

    private async Task SendAfterAsync(Task previous, LoggingMessageNotificationParams notification)
    {
        try
        {
            await previous.ConfigureAwait(false);
            await server.SendNotificationAsync(NotificationMethods.LoggingMessageNotification, notification).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            serverLogger.LogDebug(ex, "Couldn't send a log notification to the client.");
        }
    }

    private bool SendsToClient(LogLevel logLevel) =>
        logLevel != LogLevel.None && clientLevel is { } minimum && ToMcp(logLevel) >= minimum;

    /// <summary>Maps .NET levels to RFC 5424 MCP levels, as the SDK documents (Trace becomes debug).</summary>
    public static LoggingLevel ToMcp(LogLevel level) => level switch
    {
        LogLevel.Trace or LogLevel.Debug => LoggingLevel.Debug,
        LogLevel.Information => LoggingLevel.Info,
        LogLevel.Warning => LoggingLevel.Warning,
        LogLevel.Error => LoggingLevel.Error,
        _ => LoggingLevel.Critical,
    };
}
