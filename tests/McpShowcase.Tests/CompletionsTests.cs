using McpShowcase.Server.Completions;
using McpShowcase.Server.Resources;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class CompletionsTests
{
    [Fact]
    public async Task Server_AdvertisesCompletions()
    {
        await using var server = await ShowcaseServer.StartAsync();
        Assert.NotNull(server.Client.ServerCapabilities.Completions);
    }

    [Theory]
    [InlineData("language", "c", new[] { "c", "cpp", "csharp" })]
    [InlineData("language", "TYPE", new[] { "typescript" })]
    [InlineData("focus", "", new[] { "correctness", "performance", "readability", "security", "testing" })]
    [InlineData("language", "cobol", new string[0])]
    public async Task PromptArgument_IsFilteredByPrefix(string argument, string value, string[] expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var result = await server.Client.CompleteAsync(new PromptReference { Name = "code_review" }, argument, value, cancellationToken: ct);

        Assert.Equal(expected, result.Completion.Values);
        Assert.Equal(expected.Length, result.Completion.Total);
        Assert.False(result.Completion.HasMore);
    }

    [Fact]
    public async Task ResourceTemplateVariable_CompletesNoteIds()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var all = await server.Client.CompleteAsync(new ResourceTemplateReference { Uri = ShowcaseResources.NotesTemplate }, "id", "", cancellationToken: ct);
        Assert.Equal(["todo", "welcome"], all.Completion.Values);

        var partial = await server.Client.CompleteAsync(new ResourceTemplateReference { Uri = ShowcaseResources.NotesTemplate }, "id", "w", cancellationToken: ct);
        Assert.Equal(["welcome"], partial.Completion.Values);
    }

    [Fact]
    public async Task UnknownReference_ReturnsNoValues()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var result = await server.Client.CompleteAsync(new PromptReference { Name = "greeting" }, "name", "a", cancellationToken: ct);
        Assert.Empty(result.Completion.Values);
    }

    [Fact]
    public void Filter_CapsAt100Values_AndReportsMore()
    {
        var completion = CompletionsFeature.Filter(Enumerable.Range(0, 150).Select(i => $"v{i}"), "v");

        Assert.Equal(100, completion.Values.Count);
        Assert.Equal(150, completion.Total);
        Assert.True(completion.HasMore);
    }
}
