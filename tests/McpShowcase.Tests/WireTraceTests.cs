using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpShowcase.Server.WireTrace;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class WireTraceTests
{
    private static readonly (string, string) TraceOn = (WireTraceFeature.EnabledKey, "true");

    [Fact]
    public async Task Trace_IsNotMappedByDefault()
    {
        await using var server = await ShowcaseServer.StartAsync();
        using var http = server.CreateHttpClient();

        var response = await http.GetAsync(WireTraceEndpoint.Path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Trace_IsNotMappedOutsideDevelopment_EvenWithTheFlag()
    {
        await using var server = await ShowcaseServer.StartAsync(TraceOn, ("environment", "Production"));
        using var http = server.CreateHttpClient();

        var response = await http.GetAsync(WireTraceEndpoint.Path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("Host", "showcase.example")]
    [InlineData("X-Forwarded-For", "203.0.113.7")]
    [InlineData("X-Forwarded-Host", "abc-5200.devtunnels.ms")]
    public async Task Trace_RefusesNonLocalCallers(string header, string value)
    {
        await using var server = await ShowcaseServer.StartAsync(TraceOn);
        using var http = server.CreateHttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, WireTraceEndpoint.Path);
        if (header == "Host")
        {
            request.Headers.Host = value;
        }
        else
        {
            request.Headers.Add(header, value);
        }

        var response = await http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Trace_StreamsRequestsResponsesAndNotifications_WithSecretsRedacted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync(TraceOn);
        const string secret = "hunter2-do-not-log";

        await server.Client.CallToolAsync(
            new CallToolRequestParams
            {
                Name = "echo",
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["message"] = JsonSerializer.SerializeToElement("hello wire"),
                    ["password"] = JsonSerializer.SerializeToElement(secret),
                    ["options"] = JsonSerializer.SerializeToElement(new { apiKey = secret, client_secret = secret }),
                },
            },
            ct);
        await server.Client.CallToolAsync(
            new CallToolRequestParams
            {
                Name = "long_running_task",
                Arguments = new Dictionary<string, JsonElement>
                {
                    ["steps"] = JsonSerializer.SerializeToElement(2),
                    ["stepDelayMs"] = JsonSerializer.SerializeToElement(10),
                },
                Meta = new JsonObject { ["progressToken"] = "trace-progress" },
            },
            ct);

        using var http = server.CreateHttpClient();
        var events = await ReadUntilAsync(http, evts =>
            evts.Any(e => e["kind"]!.GetValue<string>() == "notification" && (string?)e["progressToken"] == "trace-progress")
            && evts.Count(e => (string?)e["method"] == "tools/call" && (string?)e["kind"] == "response") >= 2, ct);

        var echoRequest = Assert.Single(events, e =>
            (string?)e["direction"] == "in" && (string?)e["kind"] == "request" && (string?)e["payload"]!["params"]!["name"] == "echo");
        Assert.Equal("tools/call", (string?)echoRequest["method"]);
        Assert.NotNull(echoRequest["id"]);
        var arguments = echoRequest["payload"]!["params"]!["arguments"]!;
        Assert.Equal("hello wire", (string?)arguments["message"]);
        Assert.Equal(WireTraceBuffer.Redacted, (string?)arguments["password"]);
        Assert.Equal(WireTraceBuffer.Redacted, (string?)arguments["options"]!["apiKey"]);
        Assert.Equal(WireTraceBuffer.Redacted, (string?)arguments["options"]!["client_secret"]);

        var echoResponse = Assert.Single(events, e =>
            (string?)e["direction"] == "out" && (string?)e["kind"] == "response" && (string?)e["id"] == (string?)echoRequest["id"]
            && (string?)e["sessionId"] == (string?)echoRequest["sessionId"]);
        Assert.Equal("tools/call", (string?)echoResponse["method"]);
        Assert.Contains("hello wire", echoResponse["payload"]!.ToJsonString());

        var progressRequest = Assert.Single(events, e => (string?)e["kind"] == "request" && (string?)e["progressToken"] == "trace-progress");
        Assert.Equal("in", (string?)progressRequest["direction"]);
        var progress = events.Where(e => (string?)e["method"] == "notifications/progress").ToList();
        Assert.NotEmpty(progress);
        Assert.All(progress, e => Assert.Equal("out", (string?)e["direction"]));

        Assert.DoesNotContain(events, e => e.ToJsonString().Contains(secret, StringComparison.Ordinal));
        Assert.True(events.Select(e => (long)e["seq"]!).SequenceEqual(events.Select(e => (long)e["seq"]!).Order()));
    }

    [Fact]
    public void Redact_KeepsProtocolFieldsThatOnlyLookLikeSecrets()
    {
        var node = JsonNode.Parse("""{"_meta":{"progressToken":"p1"},"nextCursor":"c","headers":{"Authorization":"Bearer x"},"items":[{"refresh_token":"r"}]}""");

        WireTraceBuffer.Redact(node);

        Assert.Equal("p1", (string?)node!["_meta"]!["progressToken"]);
        Assert.Equal("c", (string?)node["nextCursor"]);
        Assert.Equal(WireTraceBuffer.Redacted, (string?)node["headers"]!["Authorization"]);
        Assert.Equal(WireTraceBuffer.Redacted, (string?)node["items"]![0]!["refresh_token"]);
    }

    [Fact]
    public void Buffer_KeepsOnlyTheMostRecentEvents()
    {
        var buffer = new WireTraceBuffer(capacity: 3) { Enabled = true };
        for (var i = 0; i < 5; i++)
        {
            buffer.Record(WireTraceFeature.Inbound, new JsonRpcNotification { Method = $"n{i}" }, sessionId: null);
        }

        Assert.Equal(["n2", "n3", "n4"], buffer.Snapshot().Select(e => e.Method));
        Assert.Equal([3L, 4, 5], buffer.Snapshot().Select(e => e.Seq));
    }

    private static async Task<List<JsonNode>> ReadUntilAsync(HttpClient http, Func<List<JsonNode>, bool> done, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await http.GetAsync(WireTraceEndpoint.Path, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        var events = new List<JsonNode>();
        while (!done(events) && await reader.ReadLineAsync(timeout.Token) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                events.Add(JsonNode.Parse(line["data: ".Length..])!);
            }
        }

        return events;
    }
}
