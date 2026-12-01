using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Schemas;

/// <summary>
/// A tool whose input schema the SDK generates from .NET types: nested objects, arrays of objects,
/// a string enum, a discriminated union and DataAnnotations constraints.
/// </summary>
[McpServerToolType]
public sealed class ShipmentTools
{
    [McpServerTool(Name = "quote_shipment", Title = "Quote shipment", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Quotes a synthetic shipment. Arguments are validated against their schema constraints on the server.")]
    public static ShipmentQuote QuoteShipment(
        [Description("Where the shipment starts.")] Address origin,
        [Description("Where the shipment goes.")] Address destination,
        [Description("One or more line items."), MinLength(1)] LineItem[] items,
        [Description("Shipping speed.")] ShippingSpeed speed,
        [Description("Payment method: a card or an invoice, selected by 'kind'.")] Payment payment,
        [Description("Requested ship date (RFC 3339).")] DateTimeOffset shipDate,
        ILogger<ShipmentTools> logger)
    {
        // The SDK binds arguments by type but does not enforce JSON Schema keywords such as pattern,
        // minimum or format; validate them explicitly and report failures as tool errors.
        var errors = new List<string>();
        Validate("origin", origin, errors);
        Validate("destination", destination, errors);
        if (items is null || items.Length == 0)
        {
            errors.Add("items: at least one line item is required.");
        }
        else
        {
            for (var i = 0; i < items.Length; i++)
            {
                Validate($"items[{i}]", items[i], errors);
            }
        }

        Validate("payment", payment, errors);
        logger.LogInformation("quote_shipment validation: {Outcome} {Errors}", errors.Count == 0 ? "valid" : "invalid", string.Join(" ", errors));
        if (errors.Count > 0)
        {
            throw new McpException("Invalid arguments: " + string.Join(" ", errors));
        }

        var units = items!.Sum(i => i.Quantity);
        var multiplier = speed switch { ShippingSpeed.Express => 2m, ShippingSpeed.Overnight => 4m, _ => 1m };
        var kind = payment is CardPayment ? "card" : "invoice";
        return new ShipmentQuote(units, speed, 5m + units * 1.5m * multiplier, kind);
    }

    private static void Validate(string path, object? value, List<string> errors)
    {
        if (value is null)
        {
            errors.Add($"{path}: required.");
            return;
        }

        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(value, new ValidationContext(value), results, validateAllProperties: true))
        {
            errors.AddRange(results.Select(r => $"{path}.{string.Join(",", r.MemberNames)}: {r.ErrorMessage}"));
        }
    }
}
