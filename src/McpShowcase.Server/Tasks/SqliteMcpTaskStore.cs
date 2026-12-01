using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;

namespace McpShowcase.Server.Tasks;

/// <summary>
/// A durable <see cref="IMcpTaskStore"/> backed by SQLite, so <c>tasks/get</c> keeps answering after a restart.
/// </summary>
/// <remarks>
/// <para>
/// The work behind a task runs in this process and can't survive a restart. When the store first opens the database it
/// marks every task still <c>working</c> or <c>input_required</c> as <c>failed</c> with an "interrupted" error, so a
/// client polling an old task gets a terminal answer instead of <c>working</c> forever. Completed, failed and cancelled
/// tasks keep their stored result until their time-to-live passes.
/// </para>
/// <para>
/// Writes are serialized with an in-process lock, which is enough for one server process. Several instances sharing
/// one database would also need <see cref="InputResponseReceived"/> propagated between them.
/// </para>
/// </remarks>
public sealed class SqliteMcpTaskStore : IMcpTaskStore
{
    public const string InterruptedMessage = "The server restarted before this task finished, so its work was lost. Start the tool call again.";

    private static readonly JsonSerializerOptions Json = McpJsonUtilities.DefaultOptions;

    private readonly string _connectionString;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _initialized;

    public SqliteMcpTaskStore(string connectionString, TimeSpan timeToLive, long pollIntervalMs, TimeProvider time)
    {
        _connectionString = connectionString;
        TimeToLive = timeToLive;
        PollIntervalMs = pollIntervalMs;
        _time = time;
    }

    public TimeSpan TimeToLive { get; }

    public long PollIntervalMs { get; }

    public event Action<InputResponseReceivedEventArgs>? InputResponseReceived;

    public async Task<McpTaskInfo> CreateTaskAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var task = new McpTaskInfo(
            "task_" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)),
            McpTaskStatus.Working,
            now,
            now,
            TimeToLive,
            PollIntervalMs);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var connection = Open();
            Write(connection, task, insert: true);
        }
        finally
        {
            _gate.Release();
        }

        return task;
    }

    public async Task<McpTaskInfo?> GetTaskAsync(string taskId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var connection = Open();
            return Read(connection, taskId);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SetCompletedAsync(string taskId, JsonElement result, CancellationToken cancellationToken = default) =>
        UpdateAsync(taskId, t => IsTerminal(t.Status) ? null : t with { Status = McpTaskStatus.Completed, Result = result, InputRequests = null }, cancellationToken);

    public Task SetFailedAsync(string taskId, JsonElement error, CancellationToken cancellationToken = default) =>
        UpdateAsync(taskId, t => IsTerminal(t.Status) ? null : t with { Status = McpTaskStatus.Failed, Error = error, InputRequests = null }, cancellationToken);

    public async Task<bool> SetCancelledAsync(string taskId, CancellationToken cancellationToken = default) =>
        await UpdateAsync(taskId, t => IsTerminal(t.Status) ? null : t with { Status = McpTaskStatus.Cancelled, InputRequests = null }, cancellationToken) is not null;

    public Task SetInputRequestsAsync(string taskId, IDictionary<string, InputRequest> inputRequests, CancellationToken cancellationToken = default) =>
        UpdateAsync(taskId, t =>
        {
            if (IsTerminal(t.Status))
            {
                return null;
            }

            var merged = t.InputRequests is null
                ? new Dictionary<string, InputRequest>(StringComparer.Ordinal)
                : new Dictionary<string, InputRequest>(t.InputRequests, StringComparer.Ordinal);
            foreach (var (key, request) in inputRequests)
            {
                merged[key] = request;
            }

            return t with { Status = McpTaskStatus.InputRequired, InputRequests = merged };
        }, cancellationToken);

    public async Task ResolveInputRequestsAsync(string taskId, IDictionary<string, InputResponse> inputResponses, CancellationToken cancellationToken = default)
    {
        var resolved = new List<string>();
        await UpdateAsync(taskId, t =>
        {
            // Responses for keys that aren't outstanding, or for a finished task, are ignored.
            if (IsTerminal(t.Status) || t.InputRequests is not { Count: > 0 } outstanding)
            {
                return null;
            }

            var remaining = new Dictionary<string, InputRequest>(outstanding, StringComparer.Ordinal);
            foreach (var key in inputResponses.Keys)
            {
                if (remaining.Remove(key))
                {
                    resolved.Add(key);
                }
            }

            if (resolved.Count == 0)
            {
                return null;
            }

            return remaining.Count == 0
                ? t with { Status = McpTaskStatus.Working, InputRequests = null }
                : t with { InputRequests = remaining };
        }, cancellationToken);

        // Persist first, then wake the tool code waiting on these answers.
        foreach (var key in resolved)
        {
            InputResponseReceived?.Invoke(new InputResponseReceivedEventArgs { TaskId = taskId, RequestId = key, Response = inputResponses[key] });
        }
    }

    private static bool IsTerminal(McpTaskStatus status) =>
        status is McpTaskStatus.Completed or McpTaskStatus.Failed or McpTaskStatus.Cancelled;

    /// <summary>Applies <paramref name="change"/> atomically. A null change leaves the task alone.</summary>
    private async Task<McpTaskInfo?> UpdateAsync(string taskId, Func<McpTaskInfo, McpTaskInfo?> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            using var connection = Open();
            if (Read(connection, taskId) is not { } current || change(current) is not { } next)
            {
                return null;
            }

            next = next with { LastUpdatedAt = _time.GetUtcNow() };
            Write(connection, next, insert: false);
            return next;
        }
        finally
        {
            _gate.Release();
        }
    }

    private McpTaskInfo? Read(SqliteConnection connection, string taskId)
    {
        using var select = connection.CreateCommand();
        select.CommandText = "SELECT status, created_at, updated_at, ttl_ms, poll_ms, status_message, result, error, input_requests FROM tasks WHERE id = $id";
        select.Parameters.AddWithValue("$id", taskId);
        using var reader = select.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var lastUpdated = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2));
        TimeSpan? ttl = reader.IsDBNull(3) ? null : TimeSpan.FromMilliseconds(reader.GetInt64(3));
        if (ttl is { } lifetime && _time.GetUtcNow() > lastUpdated + lifetime)
        {
            reader.Close();
            using var delete = connection.CreateCommand();
            delete.CommandText = "DELETE FROM tasks WHERE id = $id";
            delete.Parameters.AddWithValue("$id", taskId);
            delete.ExecuteNonQuery();
            return null;
        }

        return new McpTaskInfo(
            taskId,
            Enum.Parse<McpTaskStatus>(reader.GetString(0)),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1)),
            lastUpdated,
            ttl,
            reader.IsDBNull(4) ? null : reader.GetInt64(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : ParseJson(reader.GetString(6)),
            reader.IsDBNull(7) ? null : ParseJson(reader.GetString(7)),
            reader.IsDBNull(8) ? null : JsonSerializer.Deserialize<Dictionary<string, InputRequest>>(reader.GetString(8), Json)!);
    }

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static void Write(SqliteConnection connection, McpTaskInfo task, bool insert)
    {
        using var command = connection.CreateCommand();
        command.CommandText = insert
            ? """
              INSERT INTO tasks (id, status, created_at, updated_at, ttl_ms, poll_ms, status_message, result, error, input_requests)
              VALUES ($id, $status, $created, $updated, $ttl, $poll, $message, $result, $error, $inputs)
              """
            : """
              UPDATE tasks SET status = $status, updated_at = $updated, status_message = $message,
                result = $result, error = $error, input_requests = $inputs
              WHERE id = $id
              """;
        command.Parameters.AddWithValue("$id", task.TaskId);
        command.Parameters.AddWithValue("$status", task.Status.ToString());
        command.Parameters.AddWithValue("$created", task.CreatedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$updated", task.LastUpdatedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$ttl", task.TimeToLive is { } ttl ? (long)ttl.TotalMilliseconds : DBNull.Value);
        command.Parameters.AddWithValue("$poll", task.PollIntervalMs is { } poll ? poll : DBNull.Value);
        command.Parameters.AddWithValue("$message", (object?)task.StatusMessage ?? DBNull.Value);
        command.Parameters.AddWithValue("$result", task.Result is { } result ? result.GetRawText() : DBNull.Value);
        command.Parameters.AddWithValue("$error", task.Error is { } error ? error.GetRawText() : DBNull.Value);
        command.Parameters.AddWithValue("$inputs", task.InputRequests is { Count: > 0 } inputs ? JsonSerializer.Serialize(inputs, Json) : DBNull.Value);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS tasks (
                  id TEXT PRIMARY KEY,
                  status TEXT NOT NULL,
                  created_at INTEGER NOT NULL,
                  updated_at INTEGER NOT NULL,
                  ttl_ms INTEGER,
                  poll_ms INTEGER,
                  status_message TEXT,
                  result TEXT,
                  error TEXT,
                  input_requests TEXT);
                """;
            create.ExecuteNonQuery();
            MarkInterrupted(connection);
        }

        return connection;
    }

    private void MarkInterrupted(SqliteConnection connection)
    {
        var error = new JsonRpcErrorDetail { Code = (int)McpErrorCode.InternalError, Message = InterruptedMessage };
        using var update = connection.CreateCommand();
        update.CommandText = """
            UPDATE tasks SET status = $failed, error = $error, input_requests = NULL, updated_at = $now
            WHERE status IN ($working, $inputRequired)
            """;
        update.Parameters.AddWithValue("$failed", nameof(McpTaskStatus.Failed));
        update.Parameters.AddWithValue("$working", nameof(McpTaskStatus.Working));
        update.Parameters.AddWithValue("$inputRequired", nameof(McpTaskStatus.InputRequired));
        update.Parameters.AddWithValue("$error", JsonSerializer.Serialize(error, Json));
        update.Parameters.AddWithValue("$now", _time.GetUtcNow().ToUnixTimeMilliseconds());
        update.ExecuteNonQuery();
    }
}
