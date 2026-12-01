using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Prompts;

public sealed class PromptsFeature : IShowcaseFeature
{
    public string Name => "Prompts";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithPrompts<GreetingPrompt>().WithPrompts<ShowcasePrompts>();
}
