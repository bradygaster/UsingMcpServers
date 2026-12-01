using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading.RateLimiting;
using McpShowcase.Server.Caching;
using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Filters;

/// <summary>
/// Cross-cutting concerns with SDK request filters: audit logging and per-user rate limiting around
/// <c>tools/call</c>, plus per-user tool visibility through <c>[Authorize]</c> and <c>AddAuthorizationFilters</c>.
/// </summary>
public sealed class FiltersFeature : IShowcaseFeature
{
    public const string AnonymousUser = "anonymous";

    public string Name => "Filters";

    public static string UserOf(ClaimsPrincipal? user) => user?.FindFirst("sub")?.Value ?? AnonymousUser;

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.AddAuthorization();
        services.AddSingleton<AuditLog>();
        services.AddSingleton(sp =>
        {
            var permits = sp.GetRequiredService<IConfiguration>().GetValue("Filters:RateLimit:PermitsPerMinute", 30);
            return new ToolCallRateLimiter(PartitionedRateLimiter.Create<string, string>(user =>
                RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permits,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                })));
        });

        mcp.WithTools<IdentityTools>()
            .WithRequestFilters(filters =>
            {
                // Registered first, so it runs outermost and records rate-limited and denied calls too.
                filters.AddCallToolFilter(next => async (context, cancellationToken) =>
                {
                    var audit = context.Services!.GetRequiredService<AuditLog>();
                    var started = Stopwatch.GetTimestamp();
                    var user = UserOf(context.User);
                    try
                    {
                        var result = await next(context, cancellationToken);
                        audit.Record(new AuditEntry(user, context.Params!.Name, result.IsError == true ? "error" : "ok", Stopwatch.GetElapsedTime(started)));
                        return result;
                    }
                    catch (InputRequiredException)
                    {
                        // MRTR: the tool is asking the client for input and expects a retry. Not a failure.
                        audit.Record(new AuditEntry(user, context.Params!.Name, "input_required", Stopwatch.GetElapsedTime(started)));
                        throw;
                    }
                    catch (McpException ex) when (ex is not McpProtocolException)
                    {
                        // The SDK turns a tool's McpException into an isError result after the filters return.
                        audit.Record(new AuditEntry(user, context.Params!.Name, "error", Stopwatch.GetElapsedTime(started)));
                        throw;
                    }
                    catch (Exception ex)
                    {
                        audit.Record(new AuditEntry(user, context.Params!.Name, $"failed: {ex.GetType().Name}", Stopwatch.GetElapsedTime(started)));
                        throw;
                    }
                });

                filters.AddCallToolFilter(next => async (context, cancellationToken) =>
                {
                    var limiter = context.Services!.GetRequiredService<ToolCallRateLimiter>();
                    using var lease = limiter.Limiter.AttemptAcquire(UserOf(context.User));
                    if (!lease.IsAcquired)
                    {
                        var retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromMinutes(1);
                        return new CallToolResult
                        {
                            IsError = true,
                            Content = [new TextContentBlock { Text = $"Rate limit exceeded for '{context.Params!.Name}'. Retry after {Math.Ceiling(retryAfter.TotalSeconds)} seconds." }],
                        };
                    }

                    return await next(context, cancellationToken);
                });

                // Tool visibility depends on who is asking, so shared caches must not reuse one user's list for another.
                filters.AddListToolsFilter(next => async (context, cancellationToken) =>
                {
                    var result = await next(context, cancellationToken);
                    if (CachingFeature.IsModern(context.JsonRpcRequest, context.Server))
                    {
                        result.CacheScope = CacheScope.Private;
                    }
                    return result;
                });
            })
            .AddAuthorizationFilters();
    }
}

public sealed record AuditEntry(string User, string Tool, string Outcome, TimeSpan Duration);

/// <summary>Keeps the most recent tool calls in memory and writes each one to the log.</summary>
public sealed class AuditLog(ILogger<AuditLog> logger)
{
    private readonly ConcurrentQueue<AuditEntry> _entries = new();

    public IReadOnlyList<AuditEntry> Entries => [.. _entries];

    public void Record(AuditEntry entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > 200 && _entries.TryDequeue(out _))
        {
        }

        logger.LogInformation("audit user={User} tool={Tool} outcome={Outcome} durationMs={DurationMs:F1}", entry.User, entry.Tool, entry.Outcome, entry.Duration.TotalMilliseconds);
    }
}

public sealed record ToolCallRateLimiter(PartitionedRateLimiter<string> Limiter);
