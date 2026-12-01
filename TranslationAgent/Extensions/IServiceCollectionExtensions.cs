using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using TranslationAgent;

namespace Microsoft.Extensions.DependencyInjection;

public static class IServiceCollectionExtensions
{
    public const string EndpointConfigurationKey = "McpServer:Endpoint";

    public static IServiceCollection AddMcpClient(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            var endpoint = sp.GetRequiredService<IConfiguration>()[EndpointConfigurationKey]
                ?? throw new InvalidOperationException($"Configuration value '{EndpointConfigurationKey}' is required.");

            return new McpClientProvider(cancellationToken =>
            {
                var transport = new HttpClientTransport(new()
                {
                    Name = "TranslationTools",
                    Endpoint = new Uri(endpoint),
                    TransportMode = HttpTransportMode.StreamableHttp
                }, loggerFactory);

                McpClientOptions options = new()
                {
                    ClientInfo = new() { Name = "TranslationAgent", Version = "1.0.0" }
                };

                return McpClient.CreateAsync(transport, options, loggerFactory, cancellationToken);
            });
        });

        return services;
    }
}
