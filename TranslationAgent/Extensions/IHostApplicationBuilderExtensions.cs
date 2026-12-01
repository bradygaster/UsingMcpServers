using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Extensions.Hosting;

public static class IHostApplicationBuilderExtensions
{
    public static IHostApplicationBuilder AddAzureOpenAi(this IHostApplicationBuilder builder)
    {
        var endpointValue = builder.Configuration["AZURE_OPENAI_ENDPOINT"]!;
        var modelName = builder.Configuration["MODEL_NAME"]!;
        var endpoint = new Uri(endpointValue);
        var client = new AzureOpenAIClient(endpoint, new DefaultAzureCredential());

        var chatClient = BuildChatClient(client.GetChatClient(modelName).AsIChatClient());

        builder.Services.AddSingleton(chatClient);
        return builder;
    }

    public static IChatClient BuildChatClient(IChatClient innerClient) =>
        new ChatClientBuilder(innerClient)
            .UseFunctionInvocation()
            .Build();
}
