// This demo intentionally uses the deprecated sampling APIs (SEP-2577) to show how clients still handle them.
#pragma warning disable MCP9005
using System.ComponentModel;
using McpShowcase.Server.Mrtr;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Sampling;

/// <summary>
/// Sampling is deprecated in <c>2026-07-28</c> (SEP-2577) but still works during the deprecation window. On <c>2026-07-28</c>
/// the request travels as an MRTR <c>inputRequests</c> entry; on <c>2025-11-25</c> it's a nested <c>sampling/createMessage</c>.
/// </summary>
[McpServerToolType]
public sealed class SamplingTools
{
    public const string SummaryKey = "summary";
    public const string SystemPrompt = "You summarize text in one sentence of at most 25 words. Reply with the summary only.";
    public const int MaxTokens = 120;

    [McpServerTool(Name = "summarize_with_client_model")]
    [Description("Summarizes text by asking the client's model through MCP sampling (deprecated in 2026-07-28).")]
    public static async Task<string> SummarizeWithClientModel(
        RequestContext<CallToolRequestParams> request,
        RequestStateProtector protector,
        [Description("Text to summarize.")] string text,
        CancellationToken cancellationToken)
    {
        if (request.Server.ClientCapabilities?.Sampling is null)
        {
            throw new McpException("This client doesn't support sampling. Try summarize_with_server_model, which calls a model directly.");
        }

        if (!request.Server.IsMrtrSupported)
        {
            return Describe(await request.Server.SampleAsync(Request(text), cancellationToken));
        }

        var binding = MrtrBinding.For(request.User, request.Params);
        if (request.Params?.RequestState is { } requestState)
        {
            protector.Unprotect(binding, requestState);
            if (request.Params.InputResponses?.TryGetValue(SummaryKey, out var response) == true)
            {
                return Describe(response.Deserialize(InputResponse.CreateMessageResultJsonTypeInfo)
                    ?? throw new McpProtocolException($"inputResponses['{SummaryKey}'] is not a sampling result.", McpErrorCode.InvalidParams));
            }
        }

        throw new InputRequiredException(
            new Dictionary<string, InputRequest> { [SummaryKey] = InputRequest.ForSampling(Request(text)) },
            protector.Protect(binding, new MrtrState(1, [])));
    }

    [McpServerTool(Name = "summarize_with_server_model")]
    [Description("Summarizes text by calling a model directly from the server through Microsoft.Extensions.AI (the recommended replacement for sampling).")]
    public static async Task<string> SummarizeWithServerModel(
        ServerModel serverModel,
        [Description("Text to summarize.")] string text,
        CancellationToken cancellationToken)
    {
        if (serverModel.Client is not { } chatClient)
        {
            throw new McpException("No server model is configured. Set Sampling:Direct:Endpoint, Sampling:Direct:Model and Sampling:Direct:ApiKey.");
        }

        var response = await chatClient.GetResponseAsync(
            [new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, text)],
            new ChatOptions { MaxOutputTokens = MaxTokens, Temperature = 0.2f },
            cancellationToken);
        return $"Summary from server model '{response.ModelId ?? "unknown"}': {response.Text}";
    }

    private static CreateMessageRequestParams Request(string text) => new()
    {
        Messages = [new SamplingMessage { Role = Role.User, Content = [new TextContentBlock { Text = text }] }],
        SystemPrompt = SystemPrompt,
        MaxTokens = MaxTokens,
        Temperature = 0.2f,
        ModelPreferences = new ModelPreferences
        {
            Hints = [new ModelHint { Name = "claude-haiku" }, new ModelHint { Name = "gpt-4o-mini" }],
            CostPriority = 0.8f,
            SpeedPriority = 0.8f,
            IntelligencePriority = 0.3f,
        },
    };

    private static string Describe(CreateMessageResult result) =>
        $"Summary from client model '{result.Model}': {string.Join(" ", result.Content.OfType<TextContentBlock>().Select(c => c.Text))}";
}
