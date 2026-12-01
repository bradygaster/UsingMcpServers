using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

/// <summary>
/// Smoke checks for the checked-in client configurations (<c>.mcp.json</c> and <c>.vscode/mcp.json</c>).
/// They prove the snippets point at a working server; they do not prove how any Copilot surface behaves.
/// </summary>
public sealed class ClientConfigTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static readonly string[] StdioArgs =
        ["run", "--project", "src/McpShowcase.Server", "--no-launch-profile", "-v", "q", "--", "--stdio"];

    [Theory]
    [InlineData(".mcp.json", "mcpServers", "src/McpShowcase.Server")]
    [InlineData(".vscode/mcp.json", "servers", "${workspaceFolder}/src/McpShowcase.Server")]
    public void Config_DeclaresHttpAndStdioServers(string file, string rootKey, string projectPath)
    {
        var servers = ReadServers(file, rootKey);

        var http = servers["showcase-http"]!;
        Assert.Equal("http", http["type"]!.GetValue<string>());
        Assert.Equal(LaunchProfileUrl() + "/", http["url"]!.GetValue<string>());

        var stdio = servers["showcase-stdio"]!;
        Assert.Equal("stdio", stdio["type"]!.GetValue<string>());
        Assert.Equal("dotnet", stdio["command"]!.GetValue<string>());
        var expected = StdioArgs.Select(a => a == "src/McpShowcase.Server" ? projectPath : a);
        Assert.Equal(expected, stdio["args"]!.AsArray().Select(a => a!.GetValue<string>()));
    }

    [Fact]
    public async Task HttpSnippet_EndpointPath_ServesEcho()
    {
        var ct = TestContext.Current.CancellationToken;
        var url = new Uri(ReadServers(".mcp.json", "mcpServers")["showcase-http"]!["url"]!.GetValue<string>());
        Assert.Equal("/", url.AbsolutePath);

        await using var server = await ShowcaseServer.StartAsync();
        var result = await server.Client.CallToolAsync("echo", new Dictionary<string, object?> { ["message"] = "http" }, cancellationToken: ct);

        Assert.Equal("http", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task StdioSnippet_ServerSpeaksCleanJsonRpcOnStdout()
    {
        var ct = TestContext.Current.CancellationToken;
        // Same server and --stdio switch as the snippet, but the already-built DLL so tests don't rebuild.
        var dll = Path.Combine(AppContext.BaseDirectory, "McpShowcase.Server.dll");
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "showcase-stdio",
            Command = "dotnet",
            Arguments = [dll, "--stdio"],
            WorkingDirectory = RepoRoot,
        });

        await using var client = await McpClient.CreateAsync(
            transport, new McpClientOptions { ProtocolVersion = ProtocolRevision.Pinned }, cancellationToken: ct);

        Assert.Contains(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "echo");
        var result = await client.CallToolAsync("echo", new Dictionary<string, object?> { ["message"] = "stdio" }, cancellationToken: ct);
        Assert.Equal("stdio", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static JsonObject ReadServers(string file, string rootKey) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot, file)))![rootKey]!.AsObject();

    private static string LaunchProfileUrl() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot, "src/McpShowcase.Server/Properties/launchSettings.json")))!
            ["profiles"]!["http"]!["applicationUrl"]!.GetValue<string>();

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, ".mcp.json")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not locate the repository root (.mcp.json).");
    }
}
