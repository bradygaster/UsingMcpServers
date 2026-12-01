using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

namespace Microsoft.Extensions.DependencyInjection;

public static class IServiceCollectionExtensions
{
    public static IServiceCollection AddMcpClient(this IServiceCollection services)
    {
        services.AddTransient(sp =>
        {
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();

            McpClientOptions mcpClientOptions = new()
            {
                ClientInfo = new()
                {
                    Name = "TranslationAgent",
                    Version = "1.0.0"
                }
            };

            var clientTransport = new HttpClientTransport(new()
            {
                Name = "TranslationTools",
                Endpoint = new Uri("http://localhost:5106/"),
                TransportMode = HttpTransportMode.StreamableHttp
            }, loggerFactory);

            // Not ideal pattern but should be enough to get it working (#6 replaces it).
            var mcpClient = McpClient.CreateAsync(clientTransport, mcpClientOptions, loggerFactory).GetAwaiter().GetResult();

            return mcpClient;
        });

        return services;
    }
}
