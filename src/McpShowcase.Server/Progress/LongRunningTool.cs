using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Progress;

[McpServerToolType]
public sealed class LongRunningTool
{
    [McpServerTool(Name = "long_running_task", Title = "Long-running task", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Simulates slow work (about 30 seconds by default), reporting progress after each step and stopping promptly when cancelled.")]
    public static async Task<string> RunAsync(
        IProgress<ProgressNotificationValue> progress,
        LongRunningTaskMonitor monitor,
        [Description("Number of steps (1-100).")] int steps = 10,
        [Description("Milliseconds per step (0-10000).")] int stepDelayMs = 3000,
        CancellationToken cancellationToken = default)
    {
        steps = Math.Clamp(steps, 1, 100);
        stepDelayMs = Math.Clamp(stepDelayMs, 0, 10_000);
        var completed = 0;
        try
        {
            for (var step = 1; step <= steps; step++)
            {
                await Task.Delay(stepDelayMs, cancellationToken);
                completed = step;
                progress.Report(new ProgressNotificationValue
                {
                    Progress = step,
                    Total = steps,
                    Message = $"Step {step} of {steps}",
                });
            }
        }
        catch (OperationCanceledException)
        {
            monitor.Record(new LongRunningTaskOutcome(Cancelled: true, completed, DateTimeOffset.UtcNow));
            throw;
        }

        monitor.Record(new LongRunningTaskOutcome(Cancelled: false, completed, DateTimeOffset.UtcNow));
        return $"Completed {steps} steps.";
    }
}
