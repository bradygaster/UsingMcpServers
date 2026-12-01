using System.Threading.Channels;

namespace McpShowcase.Server.Progress;

/// <summary>Records how long_running_task invocations end, so the cancellation path is observable.</summary>
public sealed class LongRunningTaskMonitor
{
    private readonly Channel<LongRunningTaskOutcome> _outcomes = Channel.CreateUnbounded<LongRunningTaskOutcome>();

    public ChannelReader<LongRunningTaskOutcome> Outcomes => _outcomes.Reader;

    internal void Record(LongRunningTaskOutcome outcome) => _outcomes.Writer.TryWrite(outcome);
}

public sealed record LongRunningTaskOutcome(bool Cancelled, int CompletedSteps, DateTimeOffset EndedAt);
