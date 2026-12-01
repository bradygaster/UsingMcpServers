using Microsoft.Data.Sqlite;

namespace McpShowcase.Tests;

/// <summary>A throwaway SQLite file for tests that need state to outlive a server instance.</summary>
public sealed class SqliteTestDatabase : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"mcp-showcase-test-{Guid.NewGuid():N}.db");

    public string ConnectionString => $"Data Source={_path}";

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }
}
