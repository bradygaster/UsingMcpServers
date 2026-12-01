using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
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

    /// <summary>The server's service provider, for observing server-side state in tests.</summary>
    public IServiceProvider Services => _factory.Services;

    public static Task<ShowcaseServer> StartAsync(params (string Key, string Value)[] settings) =>
        StartAsync(configureServices: null, settings);

    /// <summary>Starts the server with extra service registrations, for example an in-memory telemetry exporter.</summary>
    public static Task<ShowcaseServer> StartAsync(Action<IServiceCollection>? configureServices, params (string Key, string Value)[] settings) =>
        StartAsync(configureServices, clientHandlers: [], settings);

    /// <summary>Starts the server and connects the initial client through <paramref name="clientHandlers"/>, for example to add a bearer token.</summary>
    public static async Task<ShowcaseServer> StartAsync(Action<IServiceCollection>? configureServices, DelegatingHandler[] clientHandlers, params (string Key, string Value)[] settings)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            foreach (var (key, value) in settings)
            {
                b.UseSetting(key, value);
            }

            if (configureServices is not null)
            {
                b.ConfigureServices(configureServices);
            }
        });

        var client = await ConnectAsync(factory, options: null, clientHandlers);
        return new ShowcaseServer(factory, client);
    }

    /// <summary>Connects an additional client, for example one pinned to an older protocol revision.</summary>
    public Task<McpClient> ConnectAsync(McpClientOptions options) => ConnectAsync(_factory, options);

    /// <summary>Connects an additional client whose HTTP pipeline includes <paramref name="handlers"/>, for observing outgoing requests.</summary>
    public Task<McpClient> ConnectAsync(McpClientOptions? options, params DelegatingHandler[] handlers) =>
        ConnectAsync(_factory, options, handlers);

    /// <summary>Raw HTTP access to the MCP endpoint for wire-level assertions.</summary>
    public HttpClient CreateHttpClient() => _factory.CreateClient();

    private static Task<McpClient> ConnectAsync(WebApplicationFactory<Program> factory, McpClientOptions? options, params DelegatingHandler[] handlers)
    {
        if (ProtocolRevision.Pinned is { } pinned && options?.ProtocolVersion is null)
        {
            options ??= new McpClientOptions();
            options.ProtocolVersion = pinned;
        }

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(factory.Server.BaseAddress, "/"),
                TransportMode = HttpTransportMode.StreamableHttp,
            },
            handlers.Length == 0 ? factory.CreateClient() : factory.CreateDefaultClient(handlers),
            ownsHttpClient: true);

        return McpClient.CreateAsync(transport, options, cancellationToken: Xunit.TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _factory.DisposeAsync();
    }
}
