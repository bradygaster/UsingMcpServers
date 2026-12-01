using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace McpShowcase.Server.Schemas;

[JsonConverter(typeof(JsonStringEnumConverter<ShippingSpeed>))]
public enum ShippingSpeed { Standard, Express, Overnight }

public sealed record Address(
    [property: Required, StringLength(100, MinimumLength = 1), Description("Street line.")] string Street,
    [property: Required, Description("City name.")] string City,
    [property: Required, RegularExpression("^[A-Z]{2}$"), Description("ISO 3166-1 alpha-2 country code, for example 'US'.")] string Country,
    [property: Required, RegularExpression(@"^\d{5}$"), Description("Five-digit postal code.")] string PostalCode);

public sealed record LineItem(
    [property: Required, Description("Stock keeping unit.")] string Sku,
    [property: Range(1, 100), Description("Quantity between 1 and 100.")] int Quantity);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(CardPayment), "card")]
[JsonDerivedType(typeof(InvoicePayment), "invoice")]
public abstract record Payment;

public sealed record CardPayment(
    [property: Required, RegularExpression(@"^\d{4}$"), Description("Last four digits of a synthetic card.")] string Last4) : Payment;

public sealed record InvoicePayment(
    [property: Required, EmailAddress, Description("Billing email address.")] string BillingEmail) : Payment;

public sealed record ShipmentQuote(
    [property: Description("Total units across all line items.")] int Units,
    [property: Description("Selected shipping speed.")] ShippingSpeed Speed,
    [property: Description("Synthetic price in US dollars.")] decimal PriceUsd,
    [property: Description("Payment method kind.")] string PaymentKind);
