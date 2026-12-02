using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.WireTrace;

/// <summary>
/// Records every JSON-RPC message the server receives and sends, using the SDK's message filters
/// (<c>WithMessageFilters</c>: <c>AddIncomingFilter</c> / <c>AddOutgoingFilter</c>), into a <see cref="WireTraceBuffer"/>.
/// Works for HTTP and stdio; only HTTP serves the feed (<c>GET /_showcase/trace</c>). Recording stays off unless
/// <see cref="IsEnabled"/>.
/// </summary>
public sealed class WireTraceFeature : IShowcaseFeature
{
    public const string Inbound = "in";
    public const string Outbound = "out";
    public const string EnabledKey = "Showcase:Trace:Enabled";
    public const string CapacityKey = "Showcase:Trace:Capacity";

    public string Name => "WireTrace";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.AddSingleton(sp => new WireTraceBuffer(
            sp.GetRequiredService<IConfiguration>().GetValue(CapacityKey, WireTraceBuffer.DefaultCapacity)));

        mcp.WithMessageFilters(filters =>
        {
            filters.AddIncomingFilter(next => (context, ct) =>
            {
                Buffer(context.Server.Services)?.Record(Inbound, context.JsonRpcMessage, context.Server.SessionId);
                return next(context, ct);
            });
            filters.AddOutgoingFilter(next => (context, ct) =>
            {
                Buffer(context.Server.Services)?.Record(Outbound, context.JsonRpcMessage, context.Server.SessionId);
                return next(context, ct);
            });
        });
    }

    /// <summary>The trace is on only when the environment is Development and <c>Showcase:Trace:Enabled</c> is true.</summary>
    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment) =>
        environment.IsDevelopment() && configuration.GetValue<bool>(EnabledKey);

    /// <summary>Turns recording on when <see cref="IsEnabled"/>. Returns whether the trace is on.</summary>
    public static bool Activate(IServiceProvider services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (services.GetService<WireTraceBuffer>() is not { } buffer || !IsEnabled(configuration, environment))
        {
            return false;
        }

        buffer.Enabled = true;
        return true;
    }

    private static WireTraceBuffer? Buffer(IServiceProvider? services) => services?.GetService<WireTraceBuffer>();
}
