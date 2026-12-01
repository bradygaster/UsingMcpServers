using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;

namespace McpShowcase.Server.Elicitation;

/// <summary>
/// Tracks synthetic out-of-band flows started by URL-mode elicitation. The user finishes them in a browser,
/// outside the MCP client, so nothing sensitive passes through the client.
/// </summary>
public sealed class OutOfBandConnections
{
    private readonly ConcurrentDictionary<string, Connection> _connections = new();

    public string Start(string service)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _connections[id] = new Connection(service, Completed: false);
        return id;
    }

    public bool IsCompleted(string id) => _connections.TryGetValue(id, out var c) && c.Completed;

    public bool TryComplete(string id) =>
        _connections.TryGetValue(id, out var c) && _connections.TryUpdate(id, c with { Completed = true }, c);

    public string? ServiceFor(string id) => _connections.TryGetValue(id, out var c) ? c.Service : null;

    private sealed record Connection(string Service, bool Completed);
}

public static class OutOfBandConnectionPages
{
    public const string PathPrefix = "/elicitation/connect/";

    /// <summary>Maps the browser page that a URL-mode elicitation sends the user to.</summary>
    public static IEndpointRouteBuilder MapOutOfBandConnectionPages(this IEndpointRouteBuilder app)
    {
        app.MapGet(PathPrefix + "{id}", (string id, OutOfBandConnections connections) =>
            connections.ServiceFor(id) is { } service
                ? Page($"Connect {service}", $"""
                    <p>This synthetic page stands in for a sign-in or payment flow. Nothing you enter here goes through your MCP client.</p>
                    <form method="post"><button type="submit">Connect {WebUtility.HtmlEncode(service)}</button></form>
                    """)
                : Results.NotFound());

        app.MapPost(PathPrefix + "{id}", (string id, OutOfBandConnections connections) =>
            connections.TryComplete(id)
                ? Page("Connected", "<p>Done. Return to your MCP client and continue.</p>")
                : Results.NotFound()).DisableAntiforgery();

        return app;
    }

    private static IResult Page(string title, string body) => Results.Content(
        $"<!doctype html><html><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(title)}</title></head><body><h1>{WebUtility.HtmlEncode(title)}</h1>{body}</body></html>",
        "text/html");
}
