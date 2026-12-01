using System.Text.Json.Nodes;
using McpShowcase.Server.Features;
using McpShowcase.Server.Resources;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Caching;

/// <summary>
/// Stamps <c>ttlMs</c> and <c>cacheScope</c> (SEP-2549) on every cacheable result: <c>server/discover</c>, the four
/// list results and <c>resources/read</c>. Without this the SDK fills in "immediately stale, private" defaults, which
/// tell clients never to cache. The per-user <c>showcase://me</c> resource (Resources feature) is marked
/// <c>private</c> so shared caches never serve one user's copy to another.
/// </summary>
public sealed class CachingFeature : IShowcaseFeature
{
    public static readonly TimeSpan DiscoverTtl = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ListTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan StaticResourceTtl = TimeSpan.FromHours(1);
    public static readonly TimeSpan NoteTtl = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MeTtl = TimeSpan.FromMinutes(1);

    public string Name => "Caching";

    /// <summary>The cache hints for a <c>resources/read</c> URI, or <see langword="null"/> to keep the SDK default.</summary>
    public static (TimeSpan Ttl, CacheScope Scope)? HintsFor(string uri) => uri switch
    {
        ShowcaseResources.MeUri => (MeTtl, CacheScope.Private),
        ShowcaseResources.GuideUri or ShowcaseResources.LogoUri or "showcase://about" => (StaticResourceTtl, CacheScope.Public),
        _ when uri.StartsWith("showcase://notes/", StringComparison.Ordinal) => (NoteTtl, CacheScope.Public),
        _ => null,
    };

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        mcp.WithRequestFilters(filters =>
            {
                // Lists are the same for everyone unless another feature says otherwise (the Filters feature marks
                // tools/list private because tool visibility depends on the caller), so only fill in what's unset.
                filters.AddListToolsFilter(next => async (context, ct) => Stamp(context, await next(context, ct), ListTtl));
                filters.AddListPromptsFilter(next => async (context, ct) => Stamp(context, await next(context, ct), ListTtl));
                filters.AddListResourcesFilter(next => async (context, ct) => Stamp(context, await next(context, ct), ListTtl));
                filters.AddListResourceTemplatesFilter(next => async (context, ct) => Stamp(context, await next(context, ct), ListTtl));
                filters.AddReadResourceFilter(next => async (context, ct) =>
                {
                    var result = await next(context, ct);
                    if (IsModern(context.JsonRpcRequest, context.Server) && HintsFor(context.Params!.Uri) is { } hints)
                    {
                        result.TimeToLive = hints.Ttl;
                        result.CacheScope = hints.Scope;
                    }

                    return result;
                });
            })
            .WithMessageFilters(filters => filters.AddOutgoingFilter(next => (context, ct) =>
            {
                // The SDK hardcodes server/discover to ttlMs 0 / private. Its result is identical for every
                // caller, so rewrite it on the way out. It's the only result that carries supportedVersions.
                if (context.JsonRpcMessage is JsonRpcResponse { Result: JsonObject result } && result.ContainsKey("supportedVersions"))
                {
                    result["ttlMs"] = (long)DiscoverTtl.TotalMilliseconds;
                    result["cacheScope"] = "public";
                }

                return next(context, ct);
            }));
    }

    private static TResult Stamp<TParams, TResult>(RequestContext<TParams> context, TResult result, TimeSpan ttl)
        where TResult : ICacheableResult
    {
        if (IsModern(context.JsonRpcRequest, context.Server))
        {
            result.TimeToLive ??= ttl;
            result.CacheScope ??= CacheScope.Public;
        }

        return result;
    }

    /// <summary>
    /// <c>ttlMs</c> and <c>cacheScope</c> are 2026-07-28 fields; 2025-11-25 clients may reject them as unknown keys,
    /// so only set them when this returns <see langword="true"/>.
    /// </summary>
    public static bool IsModern(JsonRpcRequest? request, McpServer server) =>
        string.CompareOrdinal(request?.Context?.ProtocolVersion ?? server.NegotiatedProtocolVersion, "2026-07-28") >= 0;
}
