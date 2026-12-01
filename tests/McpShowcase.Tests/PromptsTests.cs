using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class PromptsTests
{
    [Fact]
    public async Task PromptsList_AdvertisesRequiredAndOptionalArguments()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var prompts = (await server.Client.ListPromptsAsync(cancellationToken: ct)).ToDictionary(p => p.Name, p => p.ProtocolPrompt);

        Assert.Equal(["code_review", "explain_server", "greeting"], prompts.Keys.Order(StringComparer.Ordinal));
        var args = prompts["code_review"].Arguments!.ToDictionary(a => a.Name);
        Assert.True(args["code"].Required);
        Assert.NotEqual(true, args["language"].Required);
        Assert.NotEqual(true, args["focus"].Required);
        Assert.Equal("Review code", prompts["code_review"].Title);
        Assert.NotEqual(true, Assert.Single(prompts["explain_server"].Arguments!).Required);
    }

    [Fact]
    public async Task Greeting_RendersWithArgument()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var result = await server.Client.GetPromptAsync("greeting", new Dictionary<string, object?> { ["name"] = "Ada" }, cancellationToken: ct);

        var message = Assert.Single(result.Messages);
        Assert.Equal(Role.User, message.Role);
        Assert.Contains("Ada", Assert.IsType<TextContentBlock>(message.Content).Text);
    }

    [Fact]
    public async Task CodeReview_UsesOptionalArgumentsWhenSuppliedAndDefaultsOtherwise()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var withAll = await server.Client.GetPromptAsync("code_review",
            new Dictionary<string, object?> { ["code"] = "x = 1", ["language"] = "Python", ["focus"] = "security" }, cancellationToken: ct);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(withAll.Messages).Content).Text;
        Assert.Contains("Python", text);
        Assert.Contains("security", text);
        Assert.Contains("x = 1", text);

        var requiredOnly = await server.Client.GetPromptAsync("code_review", new Dictionary<string, object?> { ["code"] = "y = 2" }, cancellationToken: ct);
        Assert.Contains("correctness", Assert.IsType<TextContentBlock>(Assert.Single(requiredOnly.Messages).Content).Text);
    }

    [Fact]
    public async Task CodeReview_MissingRequiredArgument_IsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.GetPromptAsync("code_review", cancellationToken: ct).AsTask());
    }

    [Fact]
    public async Task ExplainServer_ReturnsMultipleMessagesWithEmbeddedResource()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var result = await server.Client.GetPromptAsync("explain_server", new Dictionary<string, object?> { ["audience"] = "expert" }, cancellationToken: ct);

        Assert.Equal([Role.User, Role.Assistant, Role.User], result.Messages.Select(m => m.Role));
        var embedded = Assert.IsType<EmbeddedResourceBlock>(result.Messages[0].Content);
        Assert.Equal("showcase://about", embedded.Resource.Uri);
        Assert.Contains("expert", Assert.IsType<TextContentBlock>(result.Messages[2].Content).Text);
    }
}
