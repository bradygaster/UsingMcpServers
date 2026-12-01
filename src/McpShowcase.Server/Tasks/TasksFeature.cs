using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Tasks;

/// <summary>
/// The Tasks extension (<c>io.modelcontextprotocol/tasks</c>): tools that a <c>2026-07-28</c> client can run in the
/// background and poll with <c>tasks/get</c>, answer with <c>tasks/update</c> and stop with <c>tasks/cancel</c>.
/// </summary>
/// <remarks>
/// Settings: <c>Tasks:Store</c> is <c>sqlite</c> (default, durable) or <c>memory</c>; <c>Tasks:ConnectionString</c>
/// (default: a SQLite file in the temp directory); <c>Tasks:TimeToLiveMinutes</c> (default 60);
/// <c>Tasks:PollIntervalMilliseconds</c> (default 1000); <c>Tasks:StepDelayMilliseconds</c> (default 1000), how long
/// each step of <c>generate_report</c> takes.
/// </remarks>
public sealed class TasksFeature : IShowcaseFeature
{
    public string Name => "Tasks";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        var store = new DeferredMcpTaskStore();
        services.AddOptions<McpServerOptions>().Configure<IServiceProvider>((_, sp) => store.Initialize(() => CreateStore(sp)));

        mcp.WithTools<TaskTools>()
            .WithTasks(store, options => options.ExecutionModeSelector = request => TaskTools.ExecutionMode(request.Params?.Name));

        services.AddSingleton(sp => new TaskToolSettings(
            TimeSpan.FromMilliseconds(sp.GetRequiredService<IConfiguration>().GetValue("Tasks:StepDelayMilliseconds", 1000))));
    }

    private static IMcpTaskStore CreateStore(IServiceProvider services)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var timeToLive = TimeSpan.FromMinutes(configuration.GetValue("Tasks:TimeToLiveMinutes", 60));
        var pollInterval = configuration.GetValue("Tasks:PollIntervalMilliseconds", 1000L);

        return configuration["Tasks:Store"]?.ToLowerInvariant() switch
        {
            "memory" => new InMemoryMcpTaskStore { DefaultTimeToLive = timeToLive, DefaultPollIntervalMs = pollInterval },
            null or "sqlite" => new SqliteMcpTaskStore(
                configuration["Tasks:ConnectionString"] ?? DefaultConnectionString(),
                timeToLive,
                pollInterval,
                services.GetService<TimeProvider>() ?? TimeProvider.System),
            var other => throw new InvalidOperationException($"Tasks:Store must be 'sqlite' or 'memory', not '{other}'."),
        };
    }

    private static string DefaultConnectionString()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "McpShowcase"));
        return $"Data Source={Path.Combine(directory.FullName, "tasks.db")}";
    }
}

public sealed record TaskToolSettings(TimeSpan StepDelay);
