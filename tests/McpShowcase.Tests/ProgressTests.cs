using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpShowcase.Server.Progress;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class ProgressTests
{
    private sealed class CollectingProgress(Action<ProgressNotificationValue>? onReport = null) : IProgress<ProgressNotificationValue>
    {
        public ConcurrentQueue<ProgressNotificationValue> Values { get; } = new();

        public void Report(ProgressNotificationValue value)
        {
            Values.Enqueue(value);
            onReport?.Invoke(value);
        }
    }

    [Fact]
    public async Task LongRunningTask_ReportsProgressForEveryStep()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var received = new ConcurrentQueue<ProgressNotificationValue>();
        const string token = "every-step";

        // CallToolAsync(..., IProgress) disposes its progress handler as soon as the response arrives, so a
        // notification still being dispatched can be dropped (#66). A session-scoped handler outlives the call.
        await using var handler = server.Client.RegisterNotificationHandler(NotificationMethods.ProgressNotification, (notification, _) =>
        {
            var p = JsonSerializer.Deserialize<ProgressNotificationParams>(notification.Params, McpJsonUtilities.DefaultOptions);
            if (p?.ProgressToken.ToString() == token)
            {
                received.Enqueue(p.Progress);
            }

            return default;
        });

        var result = await server.Client.CallToolAsync(
            new CallToolRequestParams
            {
                Name = "long_running_task",
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["steps"] = JsonSerializer.SerializeToElement(6),
                    ["stepDelayMs"] = JsonSerializer.SerializeToElement(20),
                },
                Meta = new JsonObject { ["progressToken"] = token },
            },
            ct);

        Assert.NotEqual(true, result.IsError);
        // The server sends notifications in order, but the SDK client may invoke IProgress callbacks
        // concurrently, so arrival order is not guaranteed (#57). Assert the reported set instead.
        var values = (await WaitForCountAsync(received, 6, ct)).OrderBy(v => v.Progress).ToArray();
        Assert.Equal([1d, 2, 3, 4, 5, 6], values.Select(v => (double)v.Progress));
        Assert.All(values, v => Assert.Equal(6, v.Total));
        Assert.Equal("Step 6 of 6", values[^1].Message);
    }

    [Fact]
    public async Task Cancelling_StopsTheToolWithinOneSecond()
    {
        Assert.SkipWhen(ProtocolRevision.IsLegacy, "Known failure on 2025-11-25: the SDK client never sends notifications/cancelled for streamed calls (#87).");
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var monitor = server.Services.GetRequiredService<LongRunningTaskMonitor>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var firstProgress = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new CollectingProgress(_ => firstProgress.TrySetResult());

        var call = server.Client.CallToolAsync(
            "long_running_task",
            new Dictionary<string, object?> { ["steps"] = 100, ["stepDelayMs"] = 200 },
            progress,
            cancellationToken: cts.Token).AsTask();

        await firstProgress.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        var cancelledAt = DateTimeOffset.UtcNow;
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        var outcome = await monitor.Outcomes.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(outcome.Cancelled);
        Assert.InRange(outcome.CompletedSteps, 1, 99);
        Assert.True(outcome.EndedAt - cancelledAt < TimeSpan.FromSeconds(1), $"Tool stopped {(outcome.EndedAt - cancelledAt).TotalMilliseconds} ms after cancellation.");
    }

    private static async Task<ProgressNotificationValue[]> WaitForCountAsync(ConcurrentQueue<ProgressNotificationValue> values, int count, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (values.Count < count && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, ct);
        }

        return values.ToArray();
    }
}
