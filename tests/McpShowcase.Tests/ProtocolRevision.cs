using Xunit;

namespace McpShowcase.Tests;

/// <summary>
/// Selects the protocol revision the test clients request. Set <c>MCP_TEST_PROTOCOL_VERSION</c>
/// (for example <c>2025-11-25</c>) to run the whole suite against an older revision. Clients that
/// pin a revision themselves are left alone.
/// </summary>
public static class ProtocolRevision
{
    public const string Modern = "2026-07-28";
    public const string Legacy = "2025-11-25";

    public static string? Pinned { get; } =
        Environment.GetEnvironmentVariable("MCP_TEST_PROTOCOL_VERSION") is { Length: > 0 } v ? v : null;

    public static bool IsLegacy => Pinned is not null && string.CompareOrdinal(Pinned, Modern) < 0;

    /// <summary>Skips the current test when the suite runs against a revision that lacks <paramref name="mechanism"/>.</summary>
    public static void RequireModern(string mechanism) =>
        Assert.SkipWhen(IsLegacy, $"N/A on {Pinned}: {mechanism} is new in {Modern}.");
}
