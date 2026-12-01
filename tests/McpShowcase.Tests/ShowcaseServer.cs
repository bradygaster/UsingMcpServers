using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ModelContextProtocol.Client;

namespace McpShowcase.Tests;

/// <summary>
/// Hosts McpShowcase.Server in memory and connects a real <see cref="McpClient"/> over Streamable HTTP.
/// Pass configuration overrides such as <c>("Features:Prompts", "false")</c> to shape the server.
/// </summary>
public sealed class ShowcaseServer : IAsyncDisposable
{
    private readonly WebApplicationFactory<Program> _factory;

    private ShowcaseServer(WebApplicationFactory<Program> factory, McpClient client)
    {
        _factory = factory;
        Client = client;
    }

    public McpClient Client { get; }

    public static async Task<ShowcaseServer> StartAsync(params (string Key, string Value)[] settings)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            foreach (var (key, value) in settings)
            {
                b.UseSetting(key, value);
            }
        });

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(factory.Server.BaseAddress, "/"),
                TransportMode = HttpTransportMode.StreamableHttp,
            },
            factory.CreateClient(),
            ownsHttpClient: true);

        var client = await McpClient.CreateAsync(transport, cancellationToken: Xunit.TestContext.Current.CancellationToken);
        return new ShowcaseServer(factory, client);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _factory.DisposeAsync();
    }
}
