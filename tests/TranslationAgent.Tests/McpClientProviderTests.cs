using System.IO.Pipelines;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TranslationAgent;
using Xunit;

namespace TranslationAgent.Tests;

public sealed class McpClientProviderTests
{
    [Fact]
    public async Task CreatesClientOnce_AndDisposesItOnShutdown()
    {
        var ct = TestContext.Current.CancellationToken;
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        await using var server = McpServer.Create(
            new StreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream()),
            new McpServerOptions());
        _ = server.RunAsync(ct);

        var connects = 0;
        var provider = new McpClientProvider(token =>
        {
            Interlocked.Increment(ref connects);
            return McpClient.CreateAsync(
                new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
                cancellationToken: token);
        });

        var clients = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => provider.GetClientAsync(ct)));

        Assert.Equal(1, connects);
        Assert.All(clients, c => Assert.Same(clients[0], c));

        await provider.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct);

        await Assert.ThrowsAsync<ObjectDisposedException>(() => provider.GetClientAsync(ct));
        await Assert.ThrowsAnyAsync<Exception>(() => clients[0].PingAsync(cancellationToken: ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct));
    }

    [Fact]
    public async Task AddMcpClient_RegistersSingletonProvider()
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["McpServer:Endpoint"] = "http://localhost:5999/" })
                .Build())
            .AddSingleton(typeof(Microsoft.Extensions.Logging.ILoggerFactory), NullLoggerFactory.Instance)
            .AddMcpClient();

        await using var sp = services.BuildServiceProvider();

        Assert.Same(sp.GetRequiredService<McpClientProvider>(), sp.GetRequiredService<McpClientProvider>());
    }
}
