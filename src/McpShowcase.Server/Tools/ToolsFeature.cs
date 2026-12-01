using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace McpShowcase.Server.Tools;

public sealed class ToolsFeature : IShowcaseFeature
{
    public string Name => "Tools";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithTools<EchoTool>()
            .WithTools<AnnotatedTools>()
            .WithTools<StructuredOutputTools>()
            .WithTools<ContentTools>()
            .WithTools<ErrorTools>();
}
