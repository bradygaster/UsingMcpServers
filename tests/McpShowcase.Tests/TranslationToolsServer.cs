extern alias TranslationToolsAssembly;

using System.IO.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Tests;

/// <summary>
/// Hosts the TranslationTools ("hello MCP") tools in memory with the same
/// <c>WithToolsFromAssembly</c> registration its Program uses, connected over in-process pipes.
/// </summary>
public sealed class TranslationToolsServer : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly CancellationTokenSource _cts;

    private TranslationToolsServer(ServiceProvider services, CancellationTokenSource cts, McpClient client)
    {
        _services = services;
        _cts = cts;
        Client = client;
    }

    public McpClient Client { get; }

    public static async Task<TranslationToolsServer> StartAsync()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMcpServer()
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithToolsFromAssembly(typeof(TranslationToolsAssembly::TranslationTools.Tools.ReverseTool).Assembly);

        var provider = services.BuildServiceProvider();
        var server = provider.GetRequiredService<McpServer>();
        var cts = new CancellationTokenSource();
        _ = server.RunAsync(cts.Token);

        var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            cancellationToken: Xunit.TestContext.Current.CancellationToken);

        return new TranslationToolsServer(provider, cts, client);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _cts.CancelAsync();
        await _services.DisposeAsync();
        _cts.Dispose();
    }
}
