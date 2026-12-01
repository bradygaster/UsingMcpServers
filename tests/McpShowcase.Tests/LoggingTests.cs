// MCP logging is deprecated in 2026-07-28 (SEP-2577); these tests cover it on purpose.
#pragma warning disable MCP9005

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpShowcase.Server.Logging;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OpenTelemetry.Logs;
using Xunit;

namespace McpShowcase.Tests;

public sealed class LoggingTests
{
    private static IAsyncDisposable Collect(McpClient client, ConcurrentQueue<LoggingMessageNotificationParams> received) =>
        client.RegisterNotificationHandler(NotificationMethods.LoggingMessageNotification, (n, _) =>
        {
            received.Enqueue(n.Params!.Deserialize<LoggingMessageNotificationParams>(McpJsonUtilities.DefaultOptions)!);
            return ValueTask.CompletedTask;
        });

    private static async Task WaitForAsync(ConcurrentQueue<LoggingMessageNotificationParams> received, int count, CancellationToken ct)
    {
        for (var i = 0; i < 50 && received.Count < count; i++)
        {
            await Task.Delay(100, ct);
        }
    }

    /// <summary>
    /// Adds <c>_meta</c> logLevel to <c>tools/call</c> requests on the wire. The SDK 2.4.0 client strips that key
    /// from <see cref="RequestOptions.Meta"/> on <c>2026-07-28</c> sessions, so a test can't set it through the API.
    /// </summary>
    private sealed class LogLevelHandler(string level) : DelegatingHandler
    {
        /// <summary>The raw SSE body of the last <c>tools/call</c> response, which keeps the server's send order.</summary>
        public string? LastToolsCallResponse { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is { } content && JsonNode.Parse(await content.ReadAsStringAsync(cancellationToken)) is JsonObject body
                && (string?)body["method"] == RequestMethods.ToolsCall)
            {
                body["params"]!["_meta"]![MetaKeys.LogLevel] = level;
                var replaced = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                foreach (var header in content.Headers.Where(h => h.Key != "Content-Type" && h.Key != "Content-Length"))
                {
                    replaced.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }

                request.Content = replaced;

                var response = await base.SendAsync(request, cancellationToken);
                LastToolsCallResponse = await response.Content.ReadAsStringAsync(cancellationToken);
                var buffered = new StringContent(LastToolsCallResponse);
                foreach (var header in response.Content.Headers)
                {
                    buffered.Headers.Remove(header.Key);
                    buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }

                response.Content = buffered;
                return response;
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }

    [Fact]
    public async Task ModernRequest_WithMetaLogLevel_SendsOnlyThatLevelAndAbove()
    {
        ProtocolRevision.RequireModern("the per-request _meta logLevel");
        var ct = TestContext.Current.CancellationToken;
        var wire = new LogLevelHandler("warning");
        await using var server = await ShowcaseServer.StartAsync(null, [wire]);
        ConcurrentQueue<LoggingMessageNotificationParams> received = [];
        await using var handler = Collect(server.Client, received);

        var result = await server.Client.CallToolAsync("import_records", new Dictionary<string, object?> { ["count"] = 6 }, cancellationToken: ct);

        Assert.Contains("'warning' and above", ((TextContentBlock)result.Content[0]).Text);
        await WaitForAsync(received, 2, ct);
        Assert.Equal(2, received.Count);
        Assert.All(received, n => Assert.Equal(LoggingLevel.Warning, n.Level));
        Assert.All(received, n => Assert.Equal(LoggingTools.Category, n.Logger));
        Assert.Equal(["Skipped record 3: it has no email address.", "Skipped record 6: it has no email address."], received.Select(n => n.Data.GetString()).Order());

        // The SDK client handles incoming messages concurrently, so check the order the server sent them in.
        var body = wire.LastToolsCallResponse!;
        Assert.True(body.IndexOf("Skipped record 3", StringComparison.Ordinal) < body.IndexOf("Skipped record 6", StringComparison.Ordinal));
        Assert.True(body.IndexOf("Skipped record 6", StringComparison.Ordinal) < body.IndexOf("\"result\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ModernRequest_WithoutLogLevel_SendsNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        ConcurrentQueue<LoggingMessageNotificationParams> received = [];
        await using var handler = Collect(server.Client, received);

        var result = await server.Client.CallToolAsync("import_records", cancellationToken: ct);

        Assert.Contains("none were sent", ((TextContentBlock)result.Content[0]).Text);
        await Task.Delay(500, ct);
        Assert.Empty(received);
    }

    [Fact]
    public async Task LegacyClient_UsesSetLevel()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions { ProtocolVersion = "2025-11-25" });
        ConcurrentQueue<LoggingMessageNotificationParams> received = [];
        await using var handler = Collect(client, received);

        await client.SetLoggingLevelAsync(LoggingLevel.Info, cancellationToken: ct);
        await client.CallToolAsync("import_records", new Dictionary<string, object?> { ["count"] = 3 }, cancellationToken: ct);

        await WaitForAsync(received, 2, ct);
        Assert.Equal([LoggingLevel.Info, LoggingLevel.Warning], received.Select(n => n.Level).Order());
    }

    [Fact]
    public async Task EveryEvent_ReachesServerLogs()
    {
        var ct = TestContext.Current.CancellationToken;
        List<LogRecord> exported = [];
        await using var server = await ShowcaseServer.StartAsync(services =>
            services.ConfigureOpenTelemetryLoggerProvider(l => l.AddInMemoryExporter(exported)));

        await server.Client.CallToolAsync("import_records", new Dictionary<string, object?> { ["count"] = 3 }, cancellationToken: ct);

        LogRecord[] records;
        lock (exported)
        {
            records = exported.Where(r => r.CategoryName == LoggingTools.Category).ToArray();
        }

        // Debug records depend on the configured minimum level; warnings and info always arrive.
        Assert.Contains(records, r => r.LogLevel == LogLevel.Warning && r.FormattedMessage!.Contains("Skipped record 3"));
        Assert.Contains(records, r => r.LogLevel == LogLevel.Information && r.FormattedMessage!.Contains("Import finished"));
    }
}
