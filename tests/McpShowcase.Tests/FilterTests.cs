using System.Text.Json;
using McpShowcase.Server.Filters;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class FilterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BearerHandler Bearer(string subject, params string[] roles) =>
        new(TestAuthentication.MintToken(subject, roles));

    private static Task<ShowcaseServer> StartProtectedAsync(params (string Key, string Value)[] settings) =>
        ShowcaseServer.StartAsync(null, [Bearer("alice", IdentityTools.AdminRole)], [.. TestAuthentication.Settings, .. settings]);

    [Fact]
    public async Task AuditFilter_RecordsEveryToolCallWithUserAndOutcome()
    {
        await using var server = await StartProtectedAsync();

        await server.Client.CallToolAsync("whoami", cancellationToken: Ct);
        await server.Client.CallToolAsync("cart_view", new Dictionary<string, object?> { ["cartId"] = "nope" }, cancellationToken: Ct);

        var entries = server.Services.GetRequiredService<AuditLog>().Entries;
        Assert.Contains(entries, e => e is { User: "alice", Tool: "whoami", Outcome: "ok" });
        Assert.Contains(entries, e => e is { User: "alice", Tool: "cart_view", Outcome: "error" });
    }

    [Fact]
    public async Task RateLimitFilter_ReturnsToolErrorPerUser()
    {
        await using var server = await StartProtectedAsync(("Filters:RateLimit:PermitsPerMinute", "2"));
        await using var bob = await server.ConnectAsync(options: null, Bearer("bob"));

        Assert.NotEqual(true, (await server.Client.CallToolAsync("whoami", cancellationToken: Ct)).IsError);
        Assert.NotEqual(true, (await server.Client.CallToolAsync("whoami", cancellationToken: Ct)).IsError);
        var limited = await server.Client.CallToolAsync("whoami", cancellationToken: Ct);

        Assert.True(limited.IsError);
        Assert.Contains("Rate limit exceeded", Assert.IsType<TextContentBlock>(Assert.Single(limited.Content)).Text);
        Assert.NotEqual(true, (await bob.CallToolAsync("whoami", cancellationToken: Ct)).IsError);
        Assert.Contains(server.Services.GetRequiredService<AuditLog>().Entries, e => e is { User: "alice", Outcome: "error" });
    }

    [Fact]
    public async Task ToolVisibility_IsFilteredPerUserAndMarkedPrivate()
    {
        await using var server = await StartProtectedAsync();
        await using var bob = await server.ConnectAsync(options: null, Bearer("bob"));

        var aliceTools = await server.Client.ListToolsAsync(cancellationToken: Ct);
        var bobResult = await bob.ListToolsAsync(new ListToolsRequestParams(), Ct);

        Assert.Contains(aliceTools, t => t.Name == "admin_report");
        Assert.DoesNotContain(bobResult.Tools, t => t.Name == "admin_report");
        Assert.Contains(bobResult.Tools, t => t.Name == "whoami");
        Assert.Equal(ProtocolRevision.IsLegacy ? null : CacheScope.Private, bobResult.CacheScope);
    }

    [Fact]
    public async Task UnauthorizedCall_IsDeniedEvenWhenToolNameIsKnown()
    {
        await using var server = await StartProtectedAsync();
        await using var bob = await server.ConnectAsync(options: null, Bearer("bob"));

        var alice = await server.Client.CallToolAsync("admin_report", cancellationToken: Ct);
        Assert.NotEqual(true, alice.IsError);

        var denied = await Assert.ThrowsAsync<McpProtocolException>(() => bob.CallToolAsync("admin_report", cancellationToken: Ct).AsTask());
        Assert.Contains("Access forbidden", denied.Message);
    }

    [Fact]
    public async Task Identity_ComesFromTheAuthenticatedToken()
    {
        await using var server = await StartProtectedAsync();
        await using var bob = await server.ConnectAsync(options: null, Bearer("bob"));

        var alice = (await server.Client.CallToolAsync("whoami", cancellationToken: Ct)).StructuredContent!.Value.Deserialize<Identity>(JsonSerializerOptions.Web)!;
        var bobIdentity = (await bob.CallToolAsync("whoami", cancellationToken: Ct)).StructuredContent!.Value.Deserialize<Identity>(JsonSerializerOptions.Web)!;

        Assert.Equal("alice", alice.User);
        Assert.True(alice.IsAuthenticated);
        Assert.Equal([IdentityTools.AdminRole], alice.Roles);
        Assert.Equal("bob", bobIdentity.User);
        Assert.Empty(bobIdentity.Roles);
    }
}
