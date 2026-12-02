# Rich JSON Schema 2020-12 tool inputs

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #38. MCP tool `inputSchema` is JSON Schema, and the `2026-07-28` revision defaults to
draft 2020-12. A schema only advertises the contract: the client's model reads it to build
arguments, but nothing in the protocol makes the server or the client enforce it. This feature
shows what the MCP C# SDK generates on its own, what you have to hand-author, and what happens when
a model sends arguments that don't match.

## Server behavior (MCP C# SDK 2.4.0)

The `Schemas` feature (`Features:Schemas`) adds two tools:

- **`quote_shipment`** (`src/McpShowcase.Server/Schemas/ShipmentTools.cs`): its schema is
  generated from C# types in `ShipmentModels.cs`. Those types use nested records (`Address`,
  `LineItem[]`), a string enum (`ShippingSpeed`), a polymorphic `Payment` with a `kind`
  discriminator (`CardPayment`, `InvoicePayment`), and DataAnnotations. The tool returns
  structured content. It validates the annotations explicitly with `Validator.TryValidateObject`
  and returns a tool error that lists each failing member path.
- **`route_package`** (`src/McpShowcase.Server/Schemas/RoutePackageTool.cs`): its schema is
  hand-authored and assigned to `tool.ProtocolTool.InputSchema`, because
  `McpServerToolCreateOptions` has no input-schema option. It uses `$schema`, `$defs`, `$ref`,
  `oneOf`, `pattern` and `additionalProperties: false`. The handler validates nothing, so it shows
  that the schema isn't enforced.

Both tools log the arguments they receive at `Information`, so live trials can be scored from the
server log.

### What the generator emits and what it doesn't

| Schema construct | Generated from C# types? | Notes |
|---|---|---|
| Nested objects, arrays of objects | Yes | Inlined at each use. Repeated types such as `Address` are inlined again, not shared. |
| `$defs` / `$ref` | No | Hand-author them (`route_package`). |
| String `enum` | Yes | From a `JsonStringEnumConverter` enum. |
| Polymorphism | Partly | Emitted as `anyOf` with a `const` discriminator per variant. `oneOf` needs a hand-authored schema. |
| `minLength`, `maxLength`, `pattern`, `minimum`, `maximum`, `minItems` | Yes | From `StringLength`, `RegularExpression`, `Range` and `MinLength`. |
| `format: email`, `format: date-time` | Yes | From `EmailAddress` and `DateTimeOffset`. |
| `additionalProperties: false` | No | Hand-author it. |

### Enforcement

| Behavior | Result | Test |
|---|---|---|
| Generated keywords are advertised | `tools/list` contains the keywords above | `SchemasTests.GeneratedSchema_AdvertisesNestedEnumUnionAndConstraintKeywords` |
| Hand-authored schema is advertised verbatim | `$defs`, `$ref` and `oneOf` present | `HandAuthoredSchema_AdvertisesDefsRefAndOneOf` |
| Valid `quote_shipment` call | Structured quote | `ValidArguments_ReturnStructuredQuote` |
| DataAnnotations violated | `isError: true`, one message per member path (`destination.PostalCode`, `items[0].Quantity`, …). The SDK doesn't check these, the tool does. | `ConstraintViolations_AreRejectedByExplicitServerValidation` |
| Enum value outside the schema (`"Teleport"`) | `isError: true`, from argument binding | `MalformedArguments_FailArgumentBinding` |
| Arguments violating `pattern`, `oneOf` and `additionalProperties` | Handler runs anyway | `SchemaKeywords_AreNotEnforcedBySdk` |
| `kind` discriminator after other properties | Accepted | `Discriminator_MayAppearAfterOtherProperties` |

### Discriminator order

By default System.Text.Json requires a polymorphic discriminator to be the **first** property. The
schema can't express that ordering, and Copilot doesn't preserve it: in trial 6 below, the CLI sent
`payment` with `kind` after the other properties, and binding failed with `NotSupportedException`.
The feature registers `ShipmentTools` with
`new JsonSerializerOptions(McpJsonUtilities.DefaultOptions) { AllowOutOfOrderMetadataProperties = true }`
to accept any order. Do the same for any polymorphic tool parameter.

## Copilot surface behavior

| Surface | Version | Status | Evidence |
|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | **Supported**, with the discriminator caveat above | Trials below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI trials

Six trials, one prompt each, run before the discriminator fix was added. These are single
observations, not rates.

| # | Tool | Prompt summary | Arguments received | Schema-conformant on first call? |
|---|---|---|---|---|
| 1 | `route_package` | Locker LK-1234 | `{"lockerId":"LK-1234"}` | Yes |
| 2 | `route_package` | 1 Main St, 98052 | `{"street":"1 Main St","postalCode":"98052"}` | Yes |
| 3 | `route_package` | "locker 77" | `{"lockerId":"LK-0077"}`, normalized to the pattern | Yes |
| 4 | `quote_shipment` | Fully specified, card | Validation passed | Yes |
| 5 | `quote_shipment` | Fully specified, invoice | Validation passed | Yes |
| 6 | `quote_shipment` | Underspecified ("5 boxes to Canada, invoice") | First call failed binding (discriminator not first); the CLI retried and validation passed | No, recovered on retry |

```bash
ASPNETCORE_URLS=http://127.0.0.1:5395 dotnet run --project src/McpShowcase.Server -c Release --no-launch-profile
copilot -p "Use the showcase route_package tool to route a package to locker 77." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5395/","tools":["*"]}}}' \
  --allow-all-tools
grep -E "route_package destination|quote_shipment validation|threw" server.log
```

### Observation recipe for more trials

To estimate conformance rates on any surface, run 10 attempts per tool with varied prompts:
fully specified, underspecified, and wrong formats such as "locker 77" or a 4-digit postal code.
For each attempt, record whether the first call was conformant, whether the server returned an
error, and whether the client retried. Report only counts you actually ran.
