using ModelContextProtocol.Client;

namespace TranslationAgent;

/// <summary>
/// Creates the MCP client once, on first use, and disposes it when the host shuts down.
/// </summary>
public sealed class McpClientProvider(Func<CancellationToken, Task<McpClient>> connect) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private McpClient? _client;
    private bool _disposed;

    public async Task<McpClient> GetClientAsync(CancellationToken cancellationToken = default)
    {
        if (_client is { } existing)
        {
            return existing;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _client ??= await connect(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_client is not null)
            {
                await _client.DisposeAsync();
                _client = null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
