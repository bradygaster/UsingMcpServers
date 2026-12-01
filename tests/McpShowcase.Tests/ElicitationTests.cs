using System.Text.Json;
using System.Text.Json.Nodes;
using McpShowcase.Server.Elicitation;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class ElicitationTests
{
    private static readonly JsonObject FormClient = new() { ["elicitation"] = new JsonObject { ["form"] = new JsonObject() } };

    private static readonly JsonObject FormAndUrlClient = new()
    {
        ["elicitation"] = new JsonObject { ["form"] = new JsonObject(), ["url"] = new JsonObject() },
    };

    private static JsonObject Event() => new() { ["eventName"] = "MCP Dev Days" };

    private static JsonObject AllFields() => new()
    {
        ["name"] = "Ada Lovelace",
        ["email"] = "ada@example.com",
        ["guests"] = 2,
        ["ticket"] = "vip",
        ["shirt"] = "M",
        ["sessions"] = new JsonArray("mcp", "security"),
        ["dietary"] = new JsonArray("vegan"),
        ["newsletter"] = true,
    };

    [Fact]
    public async Task RegisterAttendee_AsksWithOneFormCoveringEveryFieldType()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var first = await RawToolCall.CallAsync(server, "register_attendee", Event(), FormClient);

        Assert.Equal("input_required", (string?)first["result"]!["resultType"]);
        var form = first["result"]!["inputRequests"]![ElicitationTools.FormKey]!;
        Assert.Equal("elicitation/create", (string?)form["method"]);
        Assert.Equal("form", (string?)form["params"]!["mode"]);
        var props = form["params"]!["requestedSchema"]!["properties"]!;
        Assert.Equal("email", (string?)props["email"]!["format"]);
        Assert.Equal(2, (int?)props["name"]!["minLength"]);
        Assert.Equal("integer", (string?)props["guests"]!["type"]);
        Assert.Equal(4, (int?)props["guests"]!["maximum"]);
        Assert.Equal(0, (int?)props["guests"]!["default"]);
        Assert.Equal("VIP (front rows)", (string?)props["ticket"]!["oneOf"]![1]!["title"]);
        Assert.Equal("general", (string?)props["ticket"]!["default"]);
        Assert.Equal(4, props["shirt"]!["enum"]!.AsArray().Count);
        Assert.Equal("array", (string?)props["sessions"]!["type"]);
        Assert.Equal(3, (int?)props["sessions"]!["maxItems"]);
        Assert.Equal("Keynote", (string?)props["sessions"]!["items"]!["anyOf"]![0]!["title"]);
        Assert.Equal("keynote", (string?)props["sessions"]!["default"]![0]);
        Assert.Equal(4, props["dietary"]!["items"]!["enum"]!.AsArray().Count);
        Assert.Equal("boolean", (string?)props["newsletter"]!["type"]);
        Assert.False((bool?)props["newsletter"]!["default"]);
        Assert.NotNull(first["result"]!["requestState"]);
    }

    [Fact]
    public async Task RegisterAttendee_Accept_ReadsEveryFieldType()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await RawToolCall.CallAsync(server, "register_attendee", Event(), FormClient);

        var final = await Retry(server, first, new JsonObject { ["action"] = "accept", ["content"] = AllFields() });

        Assert.Equal("complete", (string?)final["result"]!["resultType"]);
        Assert.Equal(
            "Registered Ada Lovelace <ada@example.com> for MCP Dev Days: ticket=vip, guests=2, shirt=M, sessions=[mcp, security], dietary=[vegan], newsletter=true.",
            Text(final));
    }

    [Fact]
    public async Task RegisterAttendee_Accept_FillsDefaultsForOmittedOptionalFields()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await RawToolCall.CallAsync(server, "register_attendee", Event(), FormClient);

        var final = await Retry(server, first, new JsonObject
        {
            ["action"] = "accept",
            ["content"] = new JsonObject { ["name"] = "Grace", ["email"] = "grace@example.com" },
        });

        Assert.Contains("ticket=general, guests=0, shirt=none, sessions=[keynote], dietary=[], newsletter=false", Text(final));
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("cancel")]
    public async Task RegisterAttendee_DeclineOrCancel_RegistersNothing(string action)
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await RawToolCall.CallAsync(server, "register_attendee", Event(), FormClient);

        var final = await Retry(server, first, new JsonObject { ["action"] = action });

        Assert.Equal("complete", (string?)final["result"]!["resultType"]);
        Assert.Null(final["result"]!["isError"]);
        Assert.Equal($"The user chose '{action}'. Nothing was registered for MCP Dev Days.", Text(final));
    }

    [Fact]
    public async Task RegisterAttendee_InvalidAnswers_AreAskedForAgainWithReasons()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var first = await RawToolCall.CallAsync(server, "register_attendee", Event(), FormClient);
        var bad = AllFields();
        bad["guests"] = 9;
        bad["email"] = "not-an-email";
        bad["sessions"] = new JsonArray("mcp", "agents", "security", "keynote");
        bad["shirt"] = "XXL";

        var again = await Retry(server, first, new JsonObject { ["action"] = "accept", ["content"] = bad });

        Assert.Equal("input_required", (string?)again["result"]!["resultType"]);
        var message = (string)again["result"]!["inputRequests"]![ElicitationTools.FormKey]!["params"]!["message"]!;
        Assert.Contains("guests must be a whole number from 0 to 4", message);
        Assert.Contains("email must be an email address", message);
        Assert.Contains("pick one to three listed sessions", message);
        Assert.Contains("shirt must be S, M, L or XL", message);

        var final = await Retry(server, again, new JsonObject { ["action"] = "accept", ["content"] = AllFields() });
        Assert.StartsWith("Registered Ada Lovelace", Text(final));
    }

    [Fact]
    public async Task RegisterAttendee_LegacyClient_UsesElicitationCreate()
    {
        await using var server = await ShowcaseServer.StartAsync();
        ElicitRequestParams? received = null;
        await using var client = await server.ConnectAsync(new McpClientOptions
        {
            ProtocolVersion = "2025-11-25",
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, _) =>
                {
                    received = request;
                    return ValueTask.FromResult(new ElicitResult
                    {
                        Action = "accept",
                        Content = new Dictionary<string, JsonElement>
                        {
                            ["name"] = JsonSerializer.SerializeToElement("Linus"),
                            ["email"] = JsonSerializer.SerializeToElement("linus@example.com"),
                            ["ticket"] = JsonSerializer.SerializeToElement("general"),
                            ["sessions"] = JsonSerializer.SerializeToElement(new[] { "agents" }),
                        },
                    });
                },
            },
        });

        var result = await client.CallToolAsync("register_attendee", new Dictionary<string, object?> { ["eventName"] = "MCP Dev Days" },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("2025-11-25", client.NegotiatedProtocolVersion);
        Assert.Equal("form", received!.Mode);
        Assert.Equal(8, received.RequestedSchema!.Properties.Count);
        Assert.StartsWith("Registered Linus <linus@example.com> for MCP Dev Days: ticket=general, guests=0",
            Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task ConnectAccount_SendsAUrlRequest_AndDetectsCompletionOnRetry()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var args = new JsonObject { ["service"] = "Contoso Calendar" };

        var first = await RawToolCall.CallAsync(server, "connect_account", args, FormAndUrlClient);
        var ask = first["result"]!["inputRequests"]![ElicitationTools.ConnectKey]!["params"]!;
        Assert.Equal("url", (string?)ask["mode"]);
        var url = new Uri((string)ask["url"]!);
        Assert.StartsWith(OutOfBandConnectionPages.PathPrefix, url.AbsolutePath);
        Assert.DoesNotContain(url.ToString(), (string)ask["message"]!);

        // The user agreed to open the page but hasn't finished: no completion notification exists, so the server asks again.
        var accepted = new JsonObject { ["action"] = "accept" };
        var notYet = await RawToolCall.CallAsync(server, "connect_account", args, FormAndUrlClient, (string)first["result"]!["requestState"]!,
            new JsonObject { [ElicitationTools.ConnectKey] = accepted.DeepClone() });
        Assert.Equal("input_required", (string?)notYet["result"]!["resultType"]);
        Assert.Contains("hasn't been completed", (string)notYet["result"]!["inputRequests"]![ElicitationTools.ConnectKey]!["params"]!["message"]!);

        using var http = server.CreateHttpClient();
        var page = await http.GetStringAsync(url.PathAndQuery, TestContext.Current.CancellationToken);
        Assert.Contains("Connect Contoso Calendar", page);
        (await http.PostAsync(url.PathAndQuery, null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var done = await RawToolCall.CallAsync(server, "connect_account", args, FormAndUrlClient, (string)notYet["result"]!["requestState"]!,
            new JsonObject { [ElicitationTools.ConnectKey] = accepted.DeepClone() });
        Assert.Equal("complete", (string?)done["result"]!["resultType"]);
        Assert.Equal("Connected Contoso Calendar.", Text(done));
    }

    [Fact]
    public async Task ConnectAccount_GivesUpAfterMaxAttempts()
    {
        await using var server = await ShowcaseServer.StartAsync();
        var args = new JsonObject { ["service"] = "Contoso Calendar" };
        var response = await RawToolCall.CallAsync(server, "connect_account", args, FormAndUrlClient);

        for (var i = 0; i < ElicitationTools.MaxConnectAttempts; i++)
        {
            response = await RawToolCall.CallAsync(server, "connect_account", args, FormAndUrlClient, (string)response["result"]!["requestState"]!,
                new JsonObject { [ElicitationTools.ConnectKey] = new JsonObject { ["action"] = "accept" } });
        }

        Assert.Equal("complete", (string?)response["result"]!["resultType"]);
        Assert.Contains("still hasn't been completed", Text(response));
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("cancel")]
    public async Task ConnectAccount_DeclineOrCancel_ConnectsNothing(string action)
    {
        await using var server = await ShowcaseServer.StartAsync();
        var args = new JsonObject { ["service"] = "Contoso Calendar" };
        var first = await RawToolCall.CallAsync(server, "connect_account", args, FormAndUrlClient);

        var final = await RawToolCall.CallAsync(server, "connect_account", args, FormAndUrlClient, (string)first["result"]!["requestState"]!,
            new JsonObject { [ElicitationTools.ConnectKey] = new JsonObject { ["action"] = action } });

        Assert.Equal($"The user chose '{action}'. Contoso Calendar was not connected.", Text(final));
    }

    [Fact]
    public async Task ConnectAccount_ClientWithoutUrlMode_GetsAToolError()
    {
        await using var server = await ShowcaseServer.StartAsync();

        var response = await RawToolCall.CallAsync(server, "connect_account", new JsonObject { ["service"] = "Contoso" }, FormClient);

        Assert.True((bool?)response["result"]!["isError"]);
        Assert.Contains("URL-mode", Text(response));
    }

    private static Task<JsonNode> Retry(ShowcaseServer server, JsonNode previous, JsonObject formResponse) =>
        RawToolCall.CallAsync(server, "register_attendee", Event(), FormClient, (string)previous["result"]!["requestState"]!,
            new JsonObject { [ElicitationTools.FormKey] = formResponse });

    private static string Text(JsonNode response) => (string)response["result"]!["content"]![0]!["text"]!;
}
