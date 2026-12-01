using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Schemas;

/// <summary>
/// A tool with a hand-authored JSON Schema 2020-12 <c>inputSchema</c> using <c>$defs</c>, <c>$ref</c> and
/// <c>oneOf</c>, which the SDK's type-based generator does not emit. The handler deliberately performs no
/// validation, showing that the SDK advertises the schema but does not enforce it.
/// </summary>
public static class RoutePackageTool
{
    public const string InputSchemaJson = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "$defs": {
            "address": {
              "type": "object",
              "properties": {
                "street": { "type": "string", "minLength": 1 },
                "postalCode": { "type": "string", "pattern": "^\\d{5}$" }
              },
              "required": ["street", "postalCode"],
              "additionalProperties": false
            },
            "pickupPoint": {
              "type": "object",
              "properties": {
                "lockerId": { "type": "string", "pattern": "^LK-[0-9]{4}$" }
              },
              "required": ["lockerId"],
              "additionalProperties": false
            }
          },
          "properties": {
            "destination": {
              "description": "Either a street address or a parcel locker.",
              "oneOf": [ { "$ref": "#/$defs/address" }, { "$ref": "#/$defs/pickupPoint" } ]
            },
            "returnAddress": { "$ref": "#/$defs/address" }
          },
          "required": ["destination"],
          "additionalProperties": false
        }
        """;

    public static McpServerTool Create()
    {
        var tool = McpServerTool.Create(
            [Description("Routes a synthetic package and echoes the destination it received.")]
            (JsonElement destination, McpServer server) =>
            {
                var logger = server.Services!.GetRequiredService<ILogger<RoutePackageToolLog>>();
                logger.LogInformation("route_package destination: {Destination}", destination.GetRawText());
                return destination.TryGetProperty("lockerId", out var locker)
                    ? $"Routed to parcel locker {locker}."
                    : $"Routed to street address: {destination.GetRawText()}";
            },
            new McpServerToolCreateOptions
            {
                Name = "route_package",
                Title = "Route package",
                ReadOnly = true,
                Idempotent = true,
                OpenWorld = false,
            });

        tool.ProtocolTool.InputSchema = JsonDocument.Parse(InputSchemaJson).RootElement.Clone();
        return tool;
    }
}

/// <summary>Logger category for <see cref="RoutePackageTool"/>.</summary>
public sealed class RoutePackageToolLog;
