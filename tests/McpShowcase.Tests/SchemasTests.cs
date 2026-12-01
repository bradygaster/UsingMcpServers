using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class SchemasTests
{
    private static async Task<JsonElement> GetInputSchemaAsync(McpClient client, string name, CancellationToken ct) =>
        Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == name).ProtocolTool.InputSchema;

    private static Dictionary<string, object?> ValidShipment() => new()
    {
        ["origin"] = new { street = "1 Main St", city = "Springfield", country = "US", postalCode = "12345" },
        ["destination"] = new { street = "9 Elm Ave", city = "Shelbyville", country = "US", postalCode = "54321" },
        ["items"] = new object[] { new { sku = "WIDGET", quantity = 2 }, new { sku = "GADGET", quantity = 3 } },
        ["speed"] = "Express",
        ["payment"] = new { kind = "card", last4 = "4242" },
        ["shipDate"] = "2026-12-01T09:00:00Z",
    };

    [Fact]
    public async Task GeneratedSchema_AdvertisesNestedEnumUnionAndConstraintKeywords()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var props = (await GetInputSchemaAsync(server.Client, "quote_shipment", ct)).GetProperty("properties");

        Assert.Equal(@"^\d{5}$", props.GetProperty("origin").GetProperty("properties").GetProperty("postalCode").GetProperty("pattern").GetString());
        var quantity = props.GetProperty("items").GetProperty("items").GetProperty("properties").GetProperty("quantity");
        Assert.Equal(1, quantity.GetProperty("minimum").GetInt32());
        Assert.Equal(100, quantity.GetProperty("maximum").GetInt32());
        Assert.Equal(["Standard", "Express", "Overnight"], props.GetProperty("speed").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
        var variants = props.GetProperty("payment").GetProperty("anyOf").EnumerateArray()
            .Select(v => v.GetProperty("properties").GetProperty("kind").GetProperty("const").GetString());
        Assert.Equal(["card", "invoice"], variants);
        Assert.Equal("date-time", props.GetProperty("shipDate").GetProperty("format").GetString());
    }

    [Fact]
    public async Task HandAuthoredSchema_AdvertisesDefsRefAndOneOf()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var schema = await GetInputSchemaAsync(server.Client, "route_package", ct);

        Assert.Equal("https://json-schema.org/draft/2020-12/schema", schema.GetProperty("$schema").GetString());
        Assert.True(schema.GetProperty("$defs").TryGetProperty("pickupPoint", out _));
        Assert.Equal(
            ["#/$defs/address", "#/$defs/pickupPoint"],
            schema.GetProperty("properties").GetProperty("destination").GetProperty("oneOf").EnumerateArray().Select(r => r.GetProperty("$ref").GetString()));
    }

    [Fact]
    public async Task ValidArguments_ReturnStructuredQuote()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        var result = await server.Client.CallToolAsync("quote_shipment", ValidShipment(), cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        var quote = result.StructuredContent!.Value;
        Assert.Equal(5, quote.GetProperty("units").GetInt32());
        Assert.Equal("card", quote.GetProperty("paymentKind").GetString());
    }

    [Fact]
    public async Task ConstraintViolations_AreRejectedByExplicitServerValidation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var args = ValidShipment();
        args["destination"] = new { street = "9 Elm Ave", city = "Shelbyville", country = "usa", postalCode = "ABC" };
        args["items"] = new object[] { new { sku = "WIDGET", quantity = 500 } };
        args["payment"] = new { kind = "invoice", billingEmail = "not-an-email" };

        var result = await server.Client.CallToolAsync("quote_shipment", args, cancellationToken: ct);

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("destination.PostalCode", text);
        Assert.Contains("destination.Country", text);
        Assert.Contains("items[0].Quantity", text);
        Assert.Contains("payment.BillingEmail", text);
    }

    [Fact]
    public async Task MalformedArguments_FailArgumentBinding()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();
        var args = ValidShipment();
        args["speed"] = "Teleport";

        var result = await server.Client.CallToolAsync("quote_shipment", args, cancellationToken: ct);

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task SchemaKeywords_AreNotEnforcedBySdk()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        // Violates pattern, oneOf and additionalProperties, yet the SDK still invokes the handler.
        var result = await server.Client.CallToolAsync(
            "route_package",
            new Dictionary<string, object?> { ["destination"] = new { lockerId = "nope", extra = true }, ["unexpected"] = 1 },
            cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("Routed to parcel locker nope.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task Discriminator_MayAppearAfterOtherProperties()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await ShowcaseServer.StartAsync();

        // Copilot was observed sending the "kind" discriminator after the other payment properties.
        var args = ValidShipment();
        args["payment"] = new { billingEmail = "ap@contoso.com", kind = "invoice" };
        var result = await server.Client.CallToolAsync("quote_shipment", args, cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("invoice", result.StructuredContent!.Value.GetProperty("paymentKind").GetString());
    }
}
