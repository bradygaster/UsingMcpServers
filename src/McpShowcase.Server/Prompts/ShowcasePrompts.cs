using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Prompts;

[McpServerPromptType]
public sealed class ShowcasePrompts
{
    [McpServerPrompt(Name = "code_review", Title = "Review code")]
    [Description("Asks the model to review a code snippet. 'code' is required; 'language' and 'focus' are optional.")]
    public static string CodeReview(
        [Description("The code to review.")] string code,
        [Description("Programming language of the code.")] string? language = null,
        [Description("What to focus on, for example 'security' or 'performance'.")] string focus = "correctness")
    {
        var lang = string.IsNullOrWhiteSpace(language) ? "the" : language;
        return $"Review the following {lang} code with a focus on {focus}. List concrete issues and suggested fixes.\n\n```\n{code}\n```";
    }

    [McpServerPrompt(Name = "explain_server", Title = "Explain this server")]
    [Description("A multi-message prompt: embeds the showcase://about resource, seeds an assistant turn, then asks a follow-up.")]
    public static IEnumerable<PromptMessage> ExplainServer(
        [Description("Audience for the explanation, for example 'beginner' or 'expert'.")] string audience = "beginner") =>
    [
        new PromptMessage
        {
            Role = Role.User,
            Content = new EmbeddedResourceBlock
            {
                Resource = new TextResourceContents
                {
                    Uri = "showcase://about",
                    MimeType = "text/plain",
                    Text = Resources.AboutResource.About(),
                },
            },
        },
        new PromptMessage
        {
            Role = Role.Assistant,
            Content = new TextContentBlock { Text = "I have read the server description above." },
        },
        new PromptMessage
        {
            Role = Role.User,
            Content = new TextContentBlock { Text = $"Explain what this MCP server is for to a {audience}, in three sentences." },
        },
    ];
}
