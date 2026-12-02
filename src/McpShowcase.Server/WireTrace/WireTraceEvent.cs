using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace McpShowcase.Server.WireTrace;

/// <summary>One JSON-RPC message the server received (<c>in</c>) or sent (<c>out</c>), as served by <c>GET /_showcase/trace</c>.</summary>
public sealed record WireTraceEvent
{
    /// <summary>Monotonic sequence number; also the SSE event <c>id</c>, so <c>Last-Event-ID</c> resumes after it.</summary>
    public required long Seq { get; init; }

    public required DateTimeOffset Timestamp { get; init; }

    /// <summary><c>in</c> (client to server) or <c>out</c> (server to client).</summary>
    public required string Direction { get; init; }

    /// <summary><c>request</c>, <c>response</c>, <c>error</c> or <c>notification</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>JSON-RPC id for requests, responses and errors.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    /// <summary>Method name. For responses and errors, the method of the request they answer, when it was traced.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Method { get; init; }

    /// <summary>The MCP session (the <c>Mcp-Session-Id</c> header) when the transport has one; stateless requests have none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SessionId { get; init; }

    /// <summary><c>params._meta.progressToken</c> on a request, or <c>params.progressToken</c> on a progress notification.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProgressToken { get; init; }

    /// <summary>W3C trace context from <c>params._meta.traceparent</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Traceparent { get; init; }

    /// <summary>The full message with secret-looking values replaced by <c>[redacted]</c>.</summary>
    public required JsonNode Payload { get; init; }
}
