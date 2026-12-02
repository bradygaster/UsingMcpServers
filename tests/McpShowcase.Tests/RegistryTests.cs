using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using McpShowcase.Server;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

/// <summary>
/// Keeps the MCP Registry metadata (<c>src/McpShowcase.Server/.mcp/server.json</c>) consistent with the
/// NuGet tool package it describes. JSON Schema validation runs in CI (see docs/registry.md); these
/// checks cover the official registry rules the schema does not encode.
/// </summary>
public sealed class RegistryTests
{
    private const string SchemaUrl = "https://static.modelcontextprotocol.io/schemas/2025-12-11/server.schema.json";

    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string ServerDir = Path.Combine(RepoRoot, "src", "McpShowcase.Server");
    private static readonly JsonNode ServerJson = JsonNode.Parse(File.ReadAllText(Path.Combine(ServerDir, ".mcp", "server.json")))!;
    private static readonly XElement Project = XDocument.Load(Path.Combine(ServerDir, "McpShowcase.Server.csproj")).Root!;

    private static string Prop(string name) => Assert.Single(Project.Descendants(name)).Value;

    [Fact]
    public void ServerJson_DescribesTheNuGetToolPackage()
    {
        Assert.Equal(SchemaUrl, ServerJson["$schema"]!.GetValue<string>());
        var package = Assert.Single(ServerJson["packages"]!.AsArray())!;

        // Official registry: NuGet packages must come from nuget.org.
        Assert.Equal("nuget", package["registryType"]!.GetValue<string>());
        Assert.Equal("https://api.nuget.org/v3/index.json", package["registryBaseUrl"]!.GetValue<string>());
        Assert.Equal("dnx", package["runtimeHint"]!.GetValue<string>());
        Assert.Equal("stdio", package["transport"]!["type"]!.GetValue<string>());
        Assert.Contains(package["packageArguments"]!.AsArray(), a => a!["value"]!.GetValue<string>() == "--stdio");

        Assert.Equal("true", Prop("PackAsTool"));
        Assert.Equal(Prop("PackageId"), package["identifier"]!.GetValue<string>());
        Assert.Equal(Prop("Version"), package["version"]!.GetValue<string>());
        Assert.Equal(Prop("Version"), ServerJson["version"]!.GetValue<string>());
        Assert.Equal(ShowcaseServerInfo.Version, ServerJson["version"]!.GetValue<string>());
    }

    [Fact]
    public void PackageReadme_ProvesNamespaceOwnership()
    {
        // The registry checks the NuGet README for "mcp-name: <server name>" followed by a boundary.
        var name = ServerJson["name"]!.GetValue<string>();
        Assert.StartsWith("io.github.bradygaster/", name);
        Assert.Equal("README.md", Prop("PackageReadmeFile"));

        var readme = File.ReadAllText(Path.Combine(ServerDir, "README.md"));
        Assert.Matches($@"mcp-name: {Regex.Escape(name)}(\s|-->|<)", readme);
    }

    /// <summary>
    /// Launches the tool installed from the locally packed .nupkg (CI's registry job sets
    /// <c>MCP_SHOWCASE_TOOL_COMMAND</c>) from an unrelated directory, like dnx would.
    /// </summary>
    [Fact]
    public async Task InstalledTool_ServesOverStdio()
    {
        var command = Environment.GetEnvironmentVariable("MCP_SHOWCASE_TOOL_COMMAND");
        Assert.SkipWhen(string.IsNullOrEmpty(command), "Set MCP_SHOWCASE_TOOL_COMMAND to an installed mcp-showcase tool.");

        var ct = TestContext.Current.CancellationToken;
        var package = ServerJson["packages"]![0]!;
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "registry-tool",
            Command = command!,
            Arguments = package["packageArguments"]!.AsArray().Select(a => a!["value"]!.GetValue<string>()).ToArray(),
            WorkingDirectory = Path.GetTempPath(),
        });

        await using var client = await McpClient.CreateAsync(
            transport, new McpClientOptions { ProtocolVersion = ProtocolRevision.Pinned }, cancellationToken: ct);

        Assert.Equal(ShowcaseServerInfo.Name, client.ServerInfo!.Name);
        Assert.Equal(ServerJson["version"]!.GetValue<string>(), client.ServerInfo!.Version);
        var tools = await client.ListToolsAsync(cancellationToken: ct);
        // appsettings.json (LargeCatalog off) must load even though the working directory is elsewhere.
        Assert.DoesNotContain(tools, t => t.Name.StartsWith("catalog_tool_", StringComparison.Ordinal));
        var result = await client.CallToolAsync("echo", new Dictionary<string, object?> { ["message"] = "registry" }, cancellationToken: ct);
        Assert.Equal("registry", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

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
