using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.DynamicTools;

public sealed record BetaToolsState(bool Enabled, bool Changed, IReadOnlyList<string> Tools);

/// <summary>The always-on switch that adds or removes the beta tools.</summary>
[McpServerToolType]
public sealed class DynamicToolsSwitch
{
    [McpServerTool(Name = "set_beta_tools", UseStructuredContent = true)]
    [Description("Turns the beta tools (beta_word_count, beta_reverse_text) on or off for this server. Clients are told the tool list changed, so list the tools again afterwards.")]
    public static BetaToolsState SetBetaTools(
        DynamicToolCatalog catalog,
        [Description("true to add the beta tools, false to remove them.")] bool enabled)
    {
        var changed = catalog.SetBetaEnabled(enabled);
        return new BetaToolsState(enabled, changed, DynamicToolCatalog.BetaToolNames);
    }
}

/// <summary>Tools that only appear in tools/list while the beta tools are on.</summary>
[McpServerToolType]
public sealed class BetaTools
{
    [McpServerTool(Name = "beta_word_count", ReadOnly = true)]
    [Description("Beta: counts the words in the text.")]
    public static string WordCount([Description("The text to count.")] string text) =>
        $"{text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length} word(s)";

    [McpServerTool(Name = "beta_reverse_text", ReadOnly = true)]
    [Description("Beta: reverses the text.")]
    public static string ReverseText([Description("The text to reverse.")] string text) =>
        new(text.Reverse().ToArray());
}
