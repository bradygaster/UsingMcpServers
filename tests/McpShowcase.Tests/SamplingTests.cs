#pragma warning disable MCP9005
using System.Text.Json.Nodes;
using McpShowcase.Server.Sampling;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class SamplingTests
{
    private static readonly JsonObject SamplingClient = new() { ["sampling"] = new JsonObject() };
    private static JsonObject Args() => new() { ["text"] = "MCP lets models call tools on servers." };

    [Fact]
    public async Task ClientModel_AsksForSamplingWithModelPreferences()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var first = await RawToolCall.CallAsync(server, "summarize_with_client_model", Args(), SamplingClient);

        Assert.Equal("input_required", (string?)first["result"]!["resultType"]);
        var request = first["result"]!["inputRequests"]![SamplingTools.SummaryKey]!;
        Assert.Equal("sampling/createMessage", (string?)request["method"]);
        var p = request["params"]!;
        Assert.Equal(SamplingTools.SystemPrompt, (string?)p["systemPrompt"]);
        Assert.Equal(SamplingTools.MaxTokens, (int?)p["maxTokens"]);
        Assert.Equal("claude-haiku", (string?)p["modelPreferences"]!["hints"]![0]!["name"]);
        Assert.Equal(0.8, (double)p["modelPreferences"]!["costPriority"]!, 3);
        Assert.Equal("MCP lets models call tools on servers.", (string?)p["messages"]![0]!["content"]!["text"]);
    }

    [Fact]
    public async Task ClientModel_Retry_ReturnsTheClientsSummary()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await RawToolCall.CallAsync(server, "summarize_with_client_model", Args(), SamplingClient);

        var final = await RawToolCall.CallAsync(server, "summarize_with_client_model", Args(), SamplingClient,
            (string)first["result"]!["requestState"]!,
            new JsonObject
            {
                [SamplingTools.SummaryKey] = new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = new JsonObject { ["type"] = "text", ["text"] = "MCP connects models to tools." },
                    ["model"] = "fake-haiku",
                    ["stopReason"] = "endTurn",
                },
            });

        Assert.Equal("complete", (string?)final["result"]!["resultType"]);
        Assert.Equal("Summary from client model 'fake-haiku': MCP connects models to tools.", Text(final));
    }

    [Fact]
    public async Task ClientModel_WithoutSamplingCapability_ReturnsToolError()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await RawToolCall.CallAsync(server, "summarize_with_client_model", Args(), new JsonObject());

        Assert.True((bool?)response["result"]!["isError"]);
        Assert.Contains("doesn't support sampling", Text(response));
    }

    [Fact]
    public async Task ClientModel_LegacyClient_UsesSamplingCreateMessage()
    {
        await using var server = await ShowcaseServer.StartAsync();
        CreateMessageRequestParams? received = null;
        await using var client = await server.ConnectAsync(new McpClientOptions
        {
            ProtocolVersion = "2025-11-25",
            Handlers = new McpClientHandlers
            {
                SamplingHandler = (request, _, _) =>
                {
                    received = request;
                    return ValueTask.FromResult(new CreateMessageResult
                    {
                        Role = Role.Assistant,
                        Model = "legacy-model",
                        Content = [new TextContentBlock { Text = "Legacy summary." }],
                    });
                },
            },
        });

        var result = await client.CallToolAsync("summarize_with_client_model", new Dictionary<string, object?> { ["text"] = "Some text." },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(SamplingTools.SystemPrompt, received!.SystemPrompt);
        Assert.Equal("Summary from client model 'legacy-model': Legacy summary.",
            Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task ServerModel_Unconfigured_ReturnsToolError()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await RawToolCall.CallAsync(server, "summarize_with_server_model", Args(), new JsonObject());

        Assert.True((bool?)response["result"]!["isError"]);
        Assert.Contains("Sampling:Direct:Endpoint", Text(response));
    }

    [Fact]
    public async Task ServerModel_Configured_CallsTheChatClientWithoutTheClient()
    {
        var fake = new FakeChatClient();
        await using var server = await ShowcaseServer.StartAsync(services => services.AddSingleton(new ServerModel(fake)));

        var response = await RawToolCall.CallAsync(server, "summarize_with_server_model", Args(), new JsonObject());

        Assert.Equal("Summary from server model 'fake-direct': Models call tools via MCP.", Text(response));
        Assert.Equal(SamplingTools.SystemPrompt, fake.Messages![0].Text);
        Assert.Equal("MCP lets models call tools on servers.", fake.Messages[1].Text);
    }

    [Fact]
    public async Task ToolSchemas_DoNotExposeInjectedServices()
    {
        await using var server = await ShowcaseServer.StartAsync();
        await using var client = await server.ConnectAsync(new McpClientOptions());

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        foreach (var name in new[] { "summarize_with_client_model", "summarize_with_server_model" })
        {
            var props = tools.Single(t => t.Name == name).JsonSchema.GetProperty("properties");
            Assert.Equal(["text"], props.EnumerateObject().Select(p => p.Name));
        }
    }

    private static string Text(JsonNode response) => (string)response["result"]!["content"]![0]!["text"]!;

    private sealed class FakeChatClient : IChatClient
    {
        public IList<ChatMessage>? Messages { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Messages = [.. messages];
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Models call tools via MCP.")) { ModelId = "fake-direct" });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
