using System.Text.Json;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;

namespace McpShowcase.Server.Tasks;

/// <summary>
/// <c>WithTasks</c> takes a store instance while services are still being registered, before configuration can be
/// read. This wrapper is handed to <c>WithTasks</c> and gets its real store once the service provider exists.
/// </summary>
internal sealed class DeferredMcpTaskStore : IMcpTaskStore
{
    private volatile IMcpTaskStore? _inner;

    public event Action<InputResponseReceivedEventArgs>? InputResponseReceived;

    public IMcpTaskStore Inner => _inner ?? throw new InvalidOperationException("The task store is used before the MCP server was configured.");

    public void Initialize(Func<IMcpTaskStore> create)
    {
        lock (_initializeLock)
        {
            if (_inner is not null)
            {
                return;
            }

            var inner = create();
            inner.InputResponseReceived += args => InputResponseReceived?.Invoke(args);
            _inner = inner;
        }
    }

    private readonly Lock _initializeLock = new();

    public Task<McpTaskInfo> CreateTaskAsync(CancellationToken cancellationToken = default) => Inner.CreateTaskAsync(cancellationToken);

    public Task<McpTaskInfo?> GetTaskAsync(string taskId, CancellationToken cancellationToken = default) => Inner.GetTaskAsync(taskId, cancellationToken);

    public Task SetCompletedAsync(string taskId, JsonElement result, CancellationToken cancellationToken = default) => Inner.SetCompletedAsync(taskId, result, cancellationToken);

    public Task SetFailedAsync(string taskId, JsonElement error, CancellationToken cancellationToken = default) => Inner.SetFailedAsync(taskId, error, cancellationToken);

    public Task<bool> SetCancelledAsync(string taskId, CancellationToken cancellationToken = default) => Inner.SetCancelledAsync(taskId, cancellationToken);

    public Task SetInputRequestsAsync(string taskId, IDictionary<string, InputRequest> inputRequests, CancellationToken cancellationToken = default) =>
        Inner.SetInputRequestsAsync(taskId, inputRequests, cancellationToken);

    public Task ResolveInputRequestsAsync(string taskId, IDictionary<string, InputResponse> inputResponses, CancellationToken cancellationToken = default) =>
        Inner.ResolveInputRequestsAsync(taskId, inputResponses, cancellationToken);
}
