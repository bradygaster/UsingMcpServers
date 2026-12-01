using System.ClientModel;
using McpShowcase.Server.Features;
using McpShowcase.Server.Mrtr;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;

namespace McpShowcase.Server.Sampling;

public sealed class SamplingFeature : IShowcaseFeature
{
    public string Name => "Sampling";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<RequestStateProtector>();

        // The recommended replacement for sampling: the server calls a model itself. Any OpenAI-compatible endpoint works,
        // for example GitHub Models (https://models.github.ai/inference) or Foundry Local. Unset means the tool reports it's unconfigured.
        services.TryAddSingleton(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>().GetSection("Sampling:Direct");
            if (config["Endpoint"] is not { Length: > 0 } endpoint || config["Model"] is not { Length: > 0 } model)
            {
                return new ServerModel(null);
            }

            var client = new OpenAIClient(new ApiKeyCredential(config["ApiKey"] ?? "unused"), new OpenAIClientOptions { Endpoint = new Uri(endpoint) });
            return new ServerModel(client.GetChatClient(model).AsIChatClient());
        });

        mcp.WithTools<SamplingTools>();
    }
}

/// <summary>The optional model the server calls directly; <see cref="Client"/> is null when nothing is configured.</summary>
public sealed record ServerModel(IChatClient? Client);
