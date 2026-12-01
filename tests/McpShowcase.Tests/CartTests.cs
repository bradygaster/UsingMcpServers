using System.Text.Json;
using McpShowcase.Server.Carts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class CartTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 7, 28, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _database.Dispose();

    private Task<ShowcaseServer> StartAsync(DelegatingHandler[]? clientHandlers = null, params (string Key, string Value)[] settings) =>
        ShowcaseServer.StartAsync(
            services => services.AddSingleton<TimeProvider>(_time),
            clientHandlers ?? [],
            [("Carts:ConnectionString", _database.ConnectionString), ("Carts:LifetimeMinutes", "30"), .. settings]);

    private static async Task<CallToolResult> CallAsync(McpClient client, string tool, Dictionary<string, object?>? arguments = null) =>
        await client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);

    private static Cart Read(CallToolResult result)
    {
        Assert.NotEqual(true, result.IsError);
        return result.StructuredContent!.Value.Deserialize<Cart>(JsonSerializerOptions.Web)!;
    }

    private static string ErrorText(CallToolResult result)
    {
        Assert.True(result.IsError);
        return Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
    }

    private static async Task<string> CreateCartAsync(McpClient client) => Read(await CallAsync(client, "cart_create")).CartId;

    [Fact]
    public async Task Handle_CarriesStateAcrossCalls()
    {
        await using var server = await StartAsync();
        var cartId = await CreateCartAsync(server.Client);

        await CallAsync(server.Client, "cart_add_item", new() { ["cartId"] = cartId, ["sku"] = "MUG-001", ["quantity"] = 2 });
        await CallAsync(server.Client, "cart_add_item", new() { ["cartId"] = cartId, ["sku"] = "MUG-001", ["quantity"] = 1 });
        var cart = Read(await CallAsync(server.Client, "cart_view", new() { ["cartId"] = cartId }));

        Assert.StartsWith(CartStore.HandlePrefix, cartId);
        Assert.Equal(new CartItem("MUG-001", 3), Assert.Single(cart.Items));
        Assert.Equal(_time.GetUtcNow().AddMinutes(30), cart.ExpiresAt);
    }

    [Theory]
    [InlineData("12345", "is not a cart handle")]
    [InlineData("cart_AAAAAAAAAAAAAAAAAAAAAA", "was not found")]
    public async Task InvalidHandle_IsToolError(string cartId, string expected)
    {
        await using var server = await StartAsync();

        var result = await CallAsync(server.Client, "cart_view", new() { ["cartId"] = cartId });

        Assert.Contains(expected, ErrorText(result));
    }

    [Fact]
    public async Task InvalidQuantity_IsToolError()
    {
        await using var server = await StartAsync();
        var cartId = await CreateCartAsync(server.Client);

        var result = await CallAsync(server.Client, "cart_add_item", new() { ["cartId"] = cartId, ["sku"] = "MUG-001", ["quantity"] = 0 });

        Assert.Contains("between 1 and 99", ErrorText(result));
    }

    [Fact]
    public async Task ExpiredHandle_IsRejected()
    {
        await using var server = await StartAsync();
        var cartId = await CreateCartAsync(server.Client);

        _time.Advance(TimeSpan.FromMinutes(29));
        Read(await CallAsync(server.Client, "cart_view", new() { ["cartId"] = cartId }));
        _time.Advance(TimeSpan.FromMinutes(1));
        var expired = await CallAsync(server.Client, "cart_view", new() { ["cartId"] = cartId });

        Assert.Contains("has expired", ErrorText(expired));
    }

    [Fact]
    public async Task Handle_IsIsolatedToTheUserWhoCreatedIt()
    {
        await using var server = await StartAsync([new BearerHandler(TestAuthentication.MintToken("alice"))], TestAuthentication.Settings);
        await using var bob = await server.ConnectAsync(options: null, new BearerHandler(TestAuthentication.MintToken("bob")));
        var aliceCart = await CreateCartAsync(server.Client);

        var bobView = await CallAsync(bob, "cart_view", new() { ["cartId"] = aliceCart });
        var bobAdd = await CallAsync(bob, "cart_add_item", new() { ["cartId"] = aliceCart, ["sku"] = "MUG-001" });

        Assert.Contains("was not found", ErrorText(bobView));
        Assert.Contains("was not found", ErrorText(bobAdd));
        Assert.Empty(Read(await CallAsync(server.Client, "cart_view", new() { ["cartId"] = aliceCart })).Items);
    }

    [Fact]
    public async Task Handle_SurvivesServerRestart()
    {
        string cartId;
        await using (var first = await StartAsync())
        {
            cartId = await CreateCartAsync(first.Client);
            await CallAsync(first.Client, "cart_add_item", new() { ["cartId"] = cartId, ["sku"] = "TEE-042", ["quantity"] = 4 });
        }

        await using var second = await StartAsync();
        var cart = Read(await CallAsync(second.Client, "cart_view", new() { ["cartId"] = cartId }));

        Assert.Equal(new CartItem("TEE-042", 4), Assert.Single(cart.Items));
    }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
