#pragma warning disable MCP9005
using System.Text.Json.Nodes;
using McpShowcase.Server.Roots;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class RootsTests : IDisposable
{
    private static readonly JsonObject RootsClient = new() { ["roots"] = new JsonObject() };
    private readonly string _project = Directory.CreateTempSubdirectory("roots-").FullName;

    public RootsTests()
    {
        File.WriteAllText(Path.Combine(_project, "a.txt"), "synthetic");
        File.WriteAllText(Path.Combine(_project, "b.txt"), "synthetic");
        Directory.CreateDirectory(Path.Combine(_project, "src"));
    }

    public void Dispose() => Directory.Delete(_project, recursive: true);

    private string ProjectUri => new Uri(_project + Path.DirectorySeparatorChar).AbsoluteUri;

    [Fact]
    public async Task Roots_AsksForRootsList()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var first = await RawToolCall.CallAsync(server, "count_files_in_roots", new JsonObject(), RootsClient);

        Assert.Equal("input_required", (string?)first["result"]!["resultType"]);
        Assert.Equal("roots/list", (string?)first["result"]!["inputRequests"]![RootsTools.RootsKey]!["method"]);
    }

    [Fact]
    public async Task Roots_Retry_CountsEntriesInEachFileRoot()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await RawToolCall.CallAsync(server, "count_files_in_roots", new JsonObject(), RootsClient);

        var final = await RawToolCall.CallAsync(server, "count_files_in_roots", new JsonObject(), RootsClient,
            (string)first["result"]!["requestState"]!,
            new JsonObject
            {
                [RootsTools.RootsKey] = new JsonObject
                {
                    ["roots"] = new JsonArray(
                        new JsonObject { ["uri"] = ProjectUri, ["name"] = "project" },
                        new JsonObject { ["uri"] = "https://example.com/repo" }),
                },
            });

        Assert.Equal(
            $"The client reported 2 root(s):\n- project ({ProjectUri}): 2 file(s), 1 folder(s)\n- https://example.com/repo: not a file:// root, skipped",
            Text(final));
    }

    [Fact]
    public async Task Roots_WithoutRootsCapability_ReturnsToolError()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await RawToolCall.CallAsync(server, "count_files_in_roots", new JsonObject(), new JsonObject());

        Assert.True((bool?)response["result"]!["isError"]);
        Assert.Contains("count_files_in_directory", Text(response));
    }

    [Fact]
    public async Task Roots_LegacyClient_UsesRootsList()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var asked = false;
        await using var client = await server.ConnectAsync(new McpClientOptions
        {
            ProtocolVersion = "2025-11-25",
            Handlers = new McpClientHandlers
            {
                RootsHandler = (_, _) =>
                {
                    asked = true;
                    return ValueTask.FromResult(new ListRootsResult { Roots = [new Root { Uri = ProjectUri }] });
                },
            },
        });

        var result = await client.CallToolAsync("count_files_in_roots", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(asked);
        Assert.Equal($"The client reported 1 root(s):\n- {ProjectUri}: 2 file(s), 1 folder(s)",
            Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task Directory_CountsEntriesWithoutAskingTheClient()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await RawToolCall.CallAsync(server, "count_files_in_directory", new JsonObject { ["directory"] = _project }, new JsonObject());

        Assert.Equal($"{_project}: 2 file(s), 1 folder(s)", Text(response));
    }

    [Theory]
    [InlineData("relative/path", "is not an absolute path")]
    [InlineData("/definitely/missing/roots-demo", "not found on the server")]
    public async Task Directory_ReportsBadInput(string directory, string expected)
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await RawToolCall.CallAsync(server, "count_files_in_directory", new JsonObject { ["directory"] = directory }, new JsonObject());

        Assert.Contains(expected, Text(response));
    }

    private static string Text(JsonNode response) => (string)response["result"]!["content"]![0]!["text"]!;
}
