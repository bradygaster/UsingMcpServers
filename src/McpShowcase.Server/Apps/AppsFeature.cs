#pragma warning disable MCPEXP003 // MCP Apps is experimental in SDK 2.4.0.

using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Apps;

/// <summary>
/// MCP Apps (SEP-1865): a tool linked to an HTML view served as a <c>ui://</c> resource, plus an
/// app-only tool that the view calls through the host.
/// </summary>
public sealed class AppsFeature : IShowcaseFeature
{
    public const string ColorPickerUri = "ui://showcase/color-picker.html";

    public string Name => "Apps";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithTools<AppTools>()
            .WithResources([CreateColorPickerResource()])
            .WithMcpApps();

    public static string ColorPickerHtml { get; } = LoadHtml();

    private static McpServerResource CreateColorPickerResource()
    {
        var resource = McpServerResource.Create(
            () => new ReadResourceResult
            {
                Contents = [new TextResourceContents { Uri = ColorPickerUri, MimeType = McpApps.HtmlMimeType, Text = ColorPickerHtml }],
            },
            new()
            {
                UriTemplate = ColorPickerUri,
                Name = "color-picker",
                Title = "Color picker",
                MimeType = McpApps.HtmlMimeType,
                Description = "Interactive view for pick_color. Rendered by MCP Apps hosts.",
                // Seed Meta so SetResourceUi's write reaches resources/list (SDK 2.4.0 bug, #84).
                Meta = new JsonObject(),
            });

        return McpApps.SetResourceUi(resource, new McpUiResourceMeta { PrefersBorder = true });
    }

    private static string LoadHtml()
    {
        using var stream = typeof(AppsFeature).Assembly.GetManifestResourceStream("McpShowcase.Server.Apps.color-picker.html")
            ?? throw new InvalidOperationException("color-picker.html is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

[McpServerToolType]
public sealed partial class AppTools(ILogger<AppTools> logger)
{
    public static readonly string[] Palette = ["#3366ff", "#22aa55", "#ff8800", "#cc2244", "#8844cc", "#222222"];

    [McpServerTool(Name = "pick_color", ReadOnly = true), Description("Let the user pick a color. Hosts that support MCP Apps show an interactive picker.")]
    [McpAppUi(ResourceUri = AppsFeature.ColorPickerUri)]
    public string PickColor(McpServer server, [Description("Color to preselect, as #rrggbb.")] string initial = "#3366ff")
    {
        var ui = McpApps.GetUiCapability(server.ClientCapabilities);
        logger.LogInformation("pick_color called; client MCP Apps support: {Supported} (mimeTypes: {MimeTypes})",
            ui is not null, ui?.MimeTypes is { } types ? string.Join(",", types) : "none");

        return ui is null
            ? $"This client can't show the color picker. Ask the user to choose one of: {string.Join(", ", Palette)}."
            : $"Showing the color picker with {initial} preselected. The user applies a color from the picker.";
    }

    [McpServerTool(Name = "apply_color"), Description("Apply the color the user picked. Called by the color picker view, not the model.")]
    [McpAppUi(ResourceUri = AppsFeature.ColorPickerUri, Visibility = [McpUiToolVisibility.App])]
    public string ApplyColor([Description("Color as #rrggbb.")] string color)
    {
        if (!HexColor().IsMatch(color))
        {
            throw new McpProtocolException($"'{color}' is not a #rrggbb color.", McpErrorCode.InvalidParams);
        }

        logger.LogInformation("apply_color called with {Color}", color);
        return $"Applied {color.ToLowerInvariant()}.";
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();
}
