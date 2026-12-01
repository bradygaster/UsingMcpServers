using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace McpShowcase.Tests;

/// <summary>Sends a single stateless <c>2026-07-28</c> <c>tools/call</c> over raw HTTP, so tests control MRTR retries.</summary>
internal static class RawToolCall
{
    public const string Modern = "2026-07-28";

    private static int _nextId;

    public static async Task<JsonNode> CallAsync(ShowcaseServer server, string tool, JsonObject arguments, JsonObject capabilities,
        string? requestState = null, JsonObject? inputResponses = null)
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = server.CreateHttpClient();
        var @params = new JsonObject
        {
            ["name"] = tool,
            ["arguments"] = arguments.DeepClone(),
            ["_meta"] = new JsonObject
            {
                ["io.modelcontextprotocol/protocolVersion"] = Modern,
                ["io.modelcontextprotocol/clientCapabilities"] = capabilities.DeepClone(),
            },
        };
        if (requestState is not null)
        {
            @params["requestState"] = requestState;
        }

        if (inputResponses is not null)
        {
            @params["inputResponses"] = inputResponses;
        }

        // Each retry is an independent request with a new JSON-RPC id.
        var payload = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref _nextId), ["method"] = "tools/call", ["params"] = @params };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", Modern);
        request.Headers.Add("Mcp-Method", "tools/call");
        request.Headers.Add("Mcp-Name", tool);

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var json = text.Split('\n').FirstOrDefault(l => l.StartsWith("data: ", StringComparison.Ordinal))?["data: ".Length..] ?? text;
        return JsonNode.Parse(json)!;
    }
}
