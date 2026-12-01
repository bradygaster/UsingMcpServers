using System.Text;
using System.Text.Json;
using McpShowcase.Server.Features;
using McpShowcase.Server.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Pagination;

public sealed class LargeCatalogOptions
{
    public int Tools { get; set; } = 100;
    public int Resources { get; set; } = 500;
    public int PageSize { get; set; } = 50;
}

/// <summary>
/// "Large catalog" mode: adds <see cref="LargeCatalogOptions.Tools"/> generated tools and
/// <see cref="LargeCatalogOptions.Resources"/> generated resources, served a page at a time with opaque cursors. Off by
/// default (<c>Features:LargeCatalog</c>) because it floods every client's tool list.
/// </summary>
/// <remarks>
/// The SDK only pages what a custom list handler returns. It appends every registered (non-generated) primitive to the
/// first page, so page one is a full page of generated items plus the normal catalog.
/// </remarks>
public sealed class LargeCatalogFeature : IShowcaseFeature
{
    public const string ToolPrefix = "catalog_tool_";
    public const string ResourcePrefix = "showcase://catalog/";

    private static readonly JsonElement EmptyObjectSchema = JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

    public string Name => "LargeCatalog";

    public static string ToolName(int i) => $"{ToolPrefix}{i:D3}";

    public static string ResourceUri(int i) => $"{ResourcePrefix}{i:D3}";

    /// <summary>Cursors are opaque to clients: base64 of <c>kind:offset</c>, so a tools cursor can't page resources.</summary>
    public static string EncodeCursor(string kind, int offset) => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{kind}:{offset}"));

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.AddOptions<LargeCatalogOptions>().BindConfiguration("LargeCatalog");

        mcp.WithListToolsHandler((request, _) =>
            {
                var options = OptionsOf(request.Services);
                var (offset, end) = Page(request, "tools", request.Params?.Cursor, options.Tools, options.PageSize);
                return ValueTask.FromResult(new ListToolsResult
                {
                    Tools = [.. Enumerable.Range(offset, end - offset).Select(i => new Tool
                    {
                        Name = ToolName(i),
                        Description = $"Generated tool {i} of {options.Tools}, to show paging through a large catalog. Returns its own name.",
                        InputSchema = EmptyObjectSchema,
                    })],
                    NextCursor = end < options.Tools ? EncodeCursor("tools", end) : null,
                });
            })
            .WithCallToolHandler((request, cancellationToken) =>
            {
                var name = request.Params?.Name ?? "";
                if (!TryIndex(name, ToolPrefix, OptionsOf(request.Services).Tools, out _))
                {
                    // Same error the SDK returns when no tool matches.
                    throw new McpProtocolException($"Unknown tool: '{name}'", McpErrorCode.InvalidParams);
                }

                return ValueTask.FromResult(new CallToolResult { Content = [new TextContentBlock { Text = $"{name} called." }] });
            })
            .WithListResourcesHandler((request, _) =>
            {
                var options = OptionsOf(request.Services);
                var (offset, end) = Page(request, "resources", request.Params?.Cursor, options.Resources, options.PageSize);
                return ValueTask.FromResult(new ListResourcesResult
                {
                    Resources = [.. Enumerable.Range(offset, end - offset).Select(i => new Resource
                    {
                        Uri = ResourceUri(i),
                        Name = $"catalog-{i:D3}",
                        MimeType = "text/plain",
                    })],
                    NextCursor = end < options.Resources ? EncodeCursor("resources", end) : null,
                });
            })
            .WithReadResourceHandler((request, _) =>
            {
                var uri = request.Params?.Uri ?? "";
                if (!TryIndex(uri, ResourcePrefix, OptionsOf(request.Services).Resources, out var i))
                {
                    throw ShowcaseResources.NotFound(request, uri);
                }

                return ValueTask.FromResult(new ReadResourceResult
                {
                    Contents = [new TextResourceContents { Uri = uri, MimeType = "text/plain", Text = $"Catalog entry {i}." }],
                });
            });
    }

    private static LargeCatalogOptions OptionsOf(IServiceProvider? services) =>
        services!.GetRequiredService<IOptions<LargeCatalogOptions>>().Value;

    private static (int Offset, int End) Page<TParams>(RequestContext<TParams> request, string kind, string? cursor, int total, int pageSize)
    {
        var offset = cursor is null ? 0 : DecodeCursor(kind, cursor, total);
        var end = Math.Min(offset + Math.Max(pageSize, 1), total);
        request.Services!.GetRequiredService<ILogger<LargeCatalogFeature>>()
            .LogInformation("{Kind}/list page cursor={Cursor} returned {Start}..{End} of {Total}", kind, cursor ?? "(none)", offset, end, total);
        return (offset, end);
    }

    private static int DecodeCursor(string kind, string cursor, int total)
    {
        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split(':');
            if (parts is [var k, var o] && k == kind && int.TryParse(o, out var offset) && offset > 0 && offset < total)
            {
                return offset;
            }
        }
        catch (FormatException)
        {
        }

        // The spec says an invalid cursor is an invalid-params error.
        throw new McpProtocolException($"Invalid cursor: '{cursor}'", McpErrorCode.InvalidParams);
    }

    private static bool TryIndex(string value, string prefix, int count, out int index)
    {
        index = -1;
        return value.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(value.AsSpan(prefix.Length), out index)
            && value == (prefix == ToolPrefix ? ToolName(index) : ResourceUri(index))
            && index >= 0 && index < count;
    }
}
