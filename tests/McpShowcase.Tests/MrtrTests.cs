using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpShowcase.Server.Mrtr;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class MrtrTests
{
    private const string Modern = "2026-07-28";

    private static readonly JsonObject ElicitingClient = new() { ["elicitation"] = new JsonObject { ["form"] = new JsonObject() } };

    [Fact]
    public async Task BookTable_AsksForTwoInputsInOneRound_ThenCompletes()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var first = await CallAsync(server, "book_table", Args(), ElicitingClient);
        Assert.Equal("input_required", (string?)first["result"]!["resultType"]);
        var requests = first["result"]!["inputRequests"]!.AsObject();
        Assert.Equal([MrtrTools.ConfirmKey, MrtrTools.SeatingKey], requests.Select(r => r.Key).Order());
        Assert.All(requests, r => Assert.Equal("elicitation/create", (string?)r.Value!["method"]));

        var state = (string)first["result"]!["requestState"]!;
        var final = await CallAsync(server, "book_table", Args(), ElicitingClient, state, new JsonObject
        {
            [MrtrTools.SeatingKey] = Accept(MrtrTools.SeatingKey, "outdoor"),
            [MrtrTools.ConfirmKey] = Accept(MrtrTools.ConfirmKey, true),
        });

        Assert.Equal("complete", (string?)final["result"]!["resultType"]);
        Assert.Contains("seating: outdoor", Text(final));
    }

    [Fact]
    public async Task BookTable_PartialAnswers_AsksAgainOnlyForWhatIsMissing()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await CallAsync(server, "book_table", Args(), ElicitingClient);

        var second = await CallAsync(server, "book_table", Args(), ElicitingClient, (string)first["result"]!["requestState"]!,
            new JsonObject { [MrtrTools.SeatingKey] = Accept(MrtrTools.SeatingKey, "bar") });

        Assert.Equal("input_required", (string?)second["result"]!["resultType"]);
        Assert.Equal([MrtrTools.ConfirmKey], second["result"]!["inputRequests"]!.AsObject().Select(r => r.Key));

        var final = await CallAsync(server, "book_table", Args(), ElicitingClient, (string)second["result"]!["requestState"]!,
            new JsonObject { [MrtrTools.ConfirmKey] = Accept(MrtrTools.ConfirmKey, true) });
        Assert.Contains("seating: bar", Text(final));
    }

    [Fact]
    public async Task CreateWorkspace_TakesTwoSequentialRounds_WithTheSdkClientRetryingAutomatically()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var asked = new List<string>();
        await using var client = await server.ConnectAsync(new McpClientOptions
        {
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, _) =>
                {
                    var property = request!.RequestedSchema!.Properties.Keys.Single();
                    asked.Add(request.Message);
                    var value = property == MrtrTools.NameKey ? JsonSerializer.SerializeToElement("docs-team") : JsonSerializer.SerializeToElement(true);
                    return ValueTask.FromResult(new ElicitResult { Action = "accept", Content = new Dictionary<string, JsonElement> { [property] = value } });
                },
            },
        });

        var result = await client.CallToolAsync("create_workspace", new Dictionary<string, object?> { ["region"] = "westus" }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Created workspace 'docs-team' in westus.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(2, asked.Count);
        Assert.Contains("docs-team", asked[1]);
    }

    [Fact]
    public async Task RequestState_RoundTripsAcrossRounds()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var args = new JsonObject { ["region"] = "westus" };

        var round1 = await CallAsync(server, "create_workspace", args, ElicitingClient);
        var round2 = await CallAsync(server, "create_workspace", args, ElicitingClient, (string)round1["result"]!["requestState"]!,
            new JsonObject { [MrtrTools.NameKey] = Accept(MrtrTools.NameKey, "alpha") });
        var final = await CallAsync(server, "create_workspace", args, ElicitingClient, (string)round2["result"]!["requestState"]!,
            new JsonObject { [MrtrTools.ConfirmKey] = Accept(MrtrTools.ConfirmKey, true) });

        // The name chosen in round 1 is only carried in requestState by round 3.
        Assert.Equal("Created workspace 'alpha' in westus.", Text(final));
        Assert.Equal("complete", (string?)final["result"]!["resultType"]);
    }

    [Fact]
    public async Task TamperedRequestState_IsRejectedAsInvalidParams()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var args = new JsonObject { ["region"] = "westus" };
        var round1 = await CallAsync(server, "create_workspace", args, ElicitingClient);
        var round2 = await CallAsync(server, "create_workspace", args, ElicitingClient, (string)round1["result"]!["requestState"]!,
            new JsonObject { [MrtrTools.NameKey] = Accept(MrtrTools.NameKey, "alpha") });

        // Rewrite the carried name without re-signing it.
        var parts = ((string)round2["result"]!["requestState"]!).Split('.');
        var payload = Encoding.UTF8.GetString(Convert.FromBase64String(Pad(parts[0]))).Replace("alpha", "admin");
        var forged = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + "." + parts[1];

        var rejected = await CallAsync(server, "create_workspace", args, ElicitingClient, forged,
            new JsonObject { [MrtrTools.ConfirmKey] = Accept(MrtrTools.ConfirmKey, true) });

        Assert.Equal(-32602, (int)rejected["error"]!["code"]!);
        Assert.Contains("signature", (string)rejected["error"]!["message"]!);
    }

    [Fact]
    public async Task RequestState_FromADifferentRequest_IsRejected()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var round1 = await CallAsync(server, "create_workspace", new JsonObject { ["region"] = "westus" }, ElicitingClient);

        var rejected = await CallAsync(server, "create_workspace", new JsonObject { ["region"] = "eastus" }, ElicitingClient,
            (string)round1["result"]!["requestState"]!, new JsonObject { [MrtrTools.NameKey] = Accept(MrtrTools.NameKey, "alpha") });

        Assert.Equal(-32602, (int)rejected["error"]!["code"]!);
        Assert.Contains("different request", (string)rejected["error"]!["message"]!);
    }

    [Fact]
    public async Task ExpiredRequestState_IsRejected()
    {
        var time = new AdjustableTime();
        await using var server = await ShowcaseServer.StartAsync(s => s.AddSingleton<TimeProvider>(time));
        var round1 = await CallAsync(server, "book_table", Args(), ElicitingClient);

        time.Advance(TimeSpan.FromMinutes(6));
        var rejected = await CallAsync(server, "book_table", Args(), ElicitingClient, (string)round1["result"]!["requestState"]!,
            new JsonObject { [MrtrTools.SeatingKey] = Accept(MrtrTools.SeatingKey, "bar") });

        Assert.Equal(-32602, (int)rejected["error"]!["code"]!);
        Assert.Contains("expired", (string)rejected["error"]!["message"]!);
    }

    [Fact]
    public async Task ClientWithoutElicitation_GetsAToolErrorInsteadOfInputRequests()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await CallAsync(server, "book_table", Args(), new JsonObject());

        Assert.Null(response["result"]!["inputRequests"]);
        Assert.True((bool?)response["result"]!["isError"]);
        Assert.Contains("elicitation", Text(response));
    }

    [Fact]
    public async Task DeclinedInput_CompletesWithoutDoingAnything()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await CallAsync(server, "book_table", Args(), ElicitingClient);

        var final = await CallAsync(server, "book_table", Args(), ElicitingClient, (string)first["result"]!["requestState"]!,
            new JsonObject { [MrtrTools.SeatingKey] = new JsonObject { ["action"] = "decline" } });

        Assert.Equal("complete", (string?)final["result"]!["resultType"]);
        Assert.Contains("Nothing was done", Text(final));
    }

    [Fact]
    public async Task AuditLog_RecordsInputRequiredRoundsAsInputRequired_NotFailed()
    {
        await using var server = await ShowcaseServer.StartAsync();

        await CallAsync(server, "book_table", Args(), ElicitingClient);

        Assert.Contains(server.Services.GetRequiredService<McpShowcase.Server.Filters.AuditLog>().Entries,
            e => e is { Tool: "book_table", Outcome: "input_required" });
    }

    [Fact]
    public async Task OrdinaryToolResults_AreMarkedComplete()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await CallAsync(server, "echo", new JsonObject { ["message"] = "hi" }, new JsonObject());

        Assert.Equal("complete", (string?)response["result"]!["resultType"]);
    }

    private static JsonObject Args() => new() { ["restaurant"] = "Luigi's", ["partySize"] = 4 };

    private static JsonObject Accept(string property, JsonNode value) =>
        new() { ["action"] = "accept", ["content"] = new JsonObject { [property] = value } };

    private static string Text(JsonNode response) => (string)response["result"]!["content"]![0]!["text"]!;

    private static string Pad(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return s.PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '=');
    }

    private static int _nextId;

    private static async Task<JsonNode> CallAsync(ShowcaseServer server, string tool, JsonObject arguments, JsonObject capabilities,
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

    private sealed class AdjustableTime : TimeProvider
    {
        private TimeSpan _offset;

        public void Advance(TimeSpan by) => _offset += by;

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;
    }
}
