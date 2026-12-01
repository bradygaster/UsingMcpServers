using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public class ProtocolRevisionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DroppedResponseStream_IsRecoveredByReissuingTheRequest()
    {
        ProtocolRevision.RequireModern("stateless requests without SSE resumability");
        await using var server = await ShowcaseServer.StartAsync();
        var dropper = new DropFirstToolCallStream();
        await using var client = await server.ConnectAsync(new McpClientOptions(), dropper);
        Assert.Equal(ProtocolRevision.Modern, client.NegotiatedProtocolVersion);

        var arguments = new Dictionary<string, object?> { ["steps"] = 3, ["stepDelayMs"] = 50 };
        var progress = new Progress<ProgressNotificationValue>();

        // 2026-07-28 has no Last-Event-ID resumability, so the SDK surfaces the broken stream instead of resuming it.
        var dropped = await Assert.ThrowsAsync<McpException>(() => client.CallToolAsync("long_running_task", arguments, progress, cancellationToken: Ct).AsTask());
        Assert.Contains("completed without a reply", dropped.Message);
        Assert.True(dropper.Dropped);

        // Recovery is the client re-issuing the same request, which the stateless server serves from scratch.
        var retried = await client.CallToolAsync("long_running_task", arguments, progress, cancellationToken: Ct);
        Assert.NotEqual(true, retried.IsError);
        Assert.Equal("Completed 3 steps.", Assert.IsType<TextContentBlock>(retried.Content[0]).Text);
    }

    /// <summary>Ends the first <c>tools/call</c> SSE response right after its first event, as if the connection broke.</summary>
    private sealed class DropFirstToolCallStream : DelegatingHandler
    {
        private int _dropped;

        public bool Dropped => _dropped == 1;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var isToolCall = request.Content is not null && (await request.Content.ReadAsStringAsync(cancellationToken)).Contains("\"tools/call\"");
            var response = await base.SendAsync(request, cancellationToken);
            if (isToolCall && response.Content.Headers.ContentType?.MediaType == "text/event-stream" && Interlocked.Exchange(ref _dropped, 1) == 0)
            {
                var inner = await response.Content.ReadAsStreamAsync(cancellationToken);
                var truncated = new StreamContent(new FirstEventOnlyStream(inner));
                foreach (var header in response.Content.Headers)
                {
                    truncated.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }

                response.Content = truncated;
            }

            return response;
        }
    }

    private sealed class FirstEventOnlyStream(Stream inner) : Stream
    {
        private readonly MemoryStream _buffered = new();
        private bool _ended;

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_ended)
            {
                return 0;
            }

            var chunk = new byte[buffer.Length];
            var read = await inner.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                _ended = true;
                return 0;
            }

            var before = (int)_buffered.Length;
            _buffered.Write(chunk, 0, read);
            var end = Encoding.UTF8.GetString(_buffered.ToArray()).IndexOf("\n\n", StringComparison.Ordinal);
            if (end >= 0)
            {
                _ended = true;
                read = Math.Max(0, end + 2 - before);
            }

            chunk.AsMemory(0, read).CopyTo(buffer);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                _buffered.Dispose();
            }

            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
