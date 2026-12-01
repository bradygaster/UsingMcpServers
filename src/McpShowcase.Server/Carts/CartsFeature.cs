using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Carts;

/// <summary>
/// Server-minted handles for cross-call state. Configure with <c>Carts:ConnectionString</c> (default: a SQLite file
/// in the temp directory) and <c>Carts:LifetimeMinutes</c> (default 30).
/// </summary>
public sealed class CartsFeature : IShowcaseFeature
{
    public string Name => "Carts";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        mcp.WithTools<CartTools>();
        services.AddSingleton(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["Carts:ConnectionString"] ?? DefaultConnectionString();
            var lifetime = TimeSpan.FromMinutes(configuration.GetValue("Carts:LifetimeMinutes", 30));
            return new CartStore(connectionString, lifetime, sp.GetService<TimeProvider>() ?? TimeProvider.System);
        });
    }

    private static string DefaultConnectionString()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "McpShowcase"));
        return $"Data Source={Path.Combine(directory.FullName, "carts.db")}";
    }
}
