using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Prompts;

[McpServerPromptType]
public sealed class GreetingPrompt
{
    [McpServerPrompt(Name = "greeting", Title = "Greeting"), Description("Asks the model to greet someone.")]
    public static string Greeting([Description("Who to greet.")] string name) =>
        $"Write a one-sentence friendly greeting for {name}.";
}
