using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class TranslationToolTests
{
    [Fact]
    public async Task ListsAllThreeToolsByAdvertisedName()
    {
        await using var server = await TranslationToolsServer.StartAsync();

        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["reverse_string", "to_code_speak", "to_leet_speak"], tools.Select(t => t.Name).Order());
    }

    [Theory]
    [InlineData("reverse_string", "abc", "cba")]
    [InlineData("to_leet_speak", "hello", "h3110")]
    [InlineData("to_code_speak", "hello world", "ElLoHzX OrLdWzX")]
    public async Task InvokesTool(string tool, string input, string expected)
    {
        await using var server = await TranslationToolsServer.StartAsync();

        var result = await server.Client.CallToolAsync(
            tool,
            new Dictionary<string, object?> { ["input"] = input },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(expected, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }
}
