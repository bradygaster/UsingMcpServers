using Xunit;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;

namespace TranslationAgent.Tests;

public class ChatClientWiringTests
{
    [Fact]
    public async Task FunctionInvocation_CallsRequestedTool_AndReturnsFinalAnswer()
    {
        var invoked = new List<string>();
        var tool = AIFunctionFactory.Create(
            (string input) => { invoked.Add(input); return new string(input.Reverse().ToArray()); },
            "reverse_string");

        var fake = new ScriptedChatClient();
        var client = IHostApplicationBuilderExtensions.BuildChatClient(fake);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "reverse hello")],
            new ChatOptions { Tools = [tool] },
            TestContext.Current.CancellationToken);

        Assert.Equal(["hello"], invoked);
        Assert.Equal("Result: olleh", response.Text);
        Assert.Equal(2, fake.Calls);
    }

    private sealed class ScriptedChatClient : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            var toolResult = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().FirstOrDefault();
            var reply = toolResult is null
                ? new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "reverse_string", new Dictionary<string, object?> { ["input"] = "hello" })])
                : new ChatMessage(ChatRole.Assistant, $"Result: {toolResult.Result}");
            return Task.FromResult(new ChatResponse(reply));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
            {
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
