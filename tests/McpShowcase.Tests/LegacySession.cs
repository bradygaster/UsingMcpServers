using System.Threading.Channels;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

/// <summary>Helpers for <c>2025-11-25</c> (session-based) clients.</summary>
internal static class LegacySession
{
    private const string ProbeUri = "showcase://notes/todo";

    /// <summary>
    /// Waits until the session's standalone GET stream is delivering notifications.
    /// </summary>
    /// <remarks>
    /// The SDK client opens the GET stream in the background after <c>initialize</c>, and the server drops unsolicited
    /// notifications sent before it connects (see #77). The server doesn't flush the GET response until its first
    /// message, so the client can't observe the connection directly. Instead this subscribes to a note and rewrites it
    /// with its current text until a <c>notifications/resources/updated</c> arrives.
    /// </remarks>
    public static async Task WaitForStandaloneStreamAsync(McpClient client)
    {
        var ct = TestContext.Current.CancellationToken;
        var text = Assert.IsType<TextResourceContents>(Assert.Single((await client.ReadResourceAsync(ProbeUri, cancellationToken: ct)).Contents)).Text;

        var received = Channel.CreateUnbounded<string>();
        var subscription = await client.SubscribeToResourceAsync(ProbeUri, (n, _) =>
        {
            received.Writer.TryWrite(n.Uri);
            return ValueTask.CompletedTask;
        }, cancellationToken: ct);

        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            while (true)
            {
                await client.CallToolAsync("update_note", new Dictionary<string, object?> { ["id"] = "todo", ["text"] = text }, cancellationToken: deadline.Token);

                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                attempt.CancelAfter(TimeSpan.FromMilliseconds(250));
                try
                {
                    await received.Reader.ReadAsync(attempt.Token);
                    return;
                }
                catch (OperationCanceledException) when (!deadline.IsCancellationRequested)
                {
                }
            }
        }
        finally
        {
            await subscription.DisposeAsync();
        }
    }
}
