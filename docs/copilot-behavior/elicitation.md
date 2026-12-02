# Elicitation: form mode and URL mode

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #19. Elicitation lets a tool ask the user for structured input, or send them to a web
page, instead of returning a list of options for the model to guess from. The `Elicitation` feature
(`Features:Elicitation`, `src/McpShowcase.Server/Elicitation/`) owns these demos. How MRTR rounds
work in general is covered in [mrtr.md](mrtr.md).

## Server behavior (MCP C# SDK 2.4.0)

On `2026-07-28`, elicitation travels through MRTR: the tool throws
`InputRequiredException` with an `InputRequest.ForElicitation(...)`, and the client retries the
`tools/call` with `inputResponses` and the echoed `requestState`. `notifications/elicitation/complete`
and `elicitationId` no longer exist, so the retry is the only completion signal. On `2025-11-25`
(`McpServer.IsMrtrSupported` is false), the form tool calls `McpServer.ElicitAsync`, which sends a
nested `elicitation/create` and waits for the answer.

### `register_attendee` (form mode)

One form covers every field type the SDK models in `ElicitRequestParams`:

| Field | Schema type | Constraints and default |
|---|---|---|
| `name` | `StringSchema` | required, 2-60 characters |
| `email` | `StringSchema` with `format: "email"` | required |
| `guests` | `NumberSchema` with `type: "integer"` | 0-4, default 0 |
| `ticket` | `TitledSingleSelectEnumSchema` (`oneOf` with titles) | required, default `general` |
| `shirt` | `UntitledSingleSelectEnumSchema` (`enum`) | optional |
| `sessions` | `TitledMultiSelectEnumSchema` (`items.anyOf`) | required, 1-3 items, default `[keynote]` |
| `dietary` | `UntitledMultiSelectEnumSchema` (`items.enum`) | optional |
| `newsletter` | `BooleanSchema` | default false |

The server fills schema defaults for omitted optional fields, then validates the answers itself,
because it can't rely on the client having done so. If anything is wrong it asks again with the
same form and a message listing what to fix. Decline and cancel end the call with a normal (not
`isError`) result saying nothing was registered.

SDK note: `ElicitResult.WithDefaults` is in the 2.4.0 XML docs but isn't public, so the tool reads
each property's `default` from the serialized schema.

### `connect_account` (URL mode)

The tool sends a `mode: "url"` input request whose `url` points at a synthetic page on this
server (`/elicitation/connect/{id}`). The page stands in for a sign-in or payment flow, so nothing
sensitive passes through the MCP client. The URL appears only in the `url` field, never in
`message`, as the spec requires. The page is outside MCP authentication on purpose, because the
user opens it in a browser. Behind a Dev Tunnel or proxy, set `Elicitation:PublicBaseUrl` to the
address the user's browser can reach.

Accepting a URL elicitation only means the user agreed to open the page. On each retry the server
checks whether the page was completed (the connection id is carried in the signed
`requestState`). If not, it asks again, up to three attempts, then gives up with a normal result.

URL mode is offered only to MRTR clients that declared `elicitation.url`. Other clients get an
`isError` result. A `2025-11-25` URL flow would need `elicitationId` and
`notifications/elicitation/complete`, which this demo doesn't implement.

| Behavior | Test (`ElicitationTests`) |
|---|---|
| One form carries every field type, with titles, constraints and defaults | `RegisterAttendee_AsksWithOneFormCoveringEveryFieldType` |
| Accept reads every field type | `RegisterAttendee_Accept_ReadsEveryFieldType` |
| Defaults fill omitted optional fields | `RegisterAttendee_Accept_FillsDefaultsForOmittedOptionalFields` |
| Decline and cancel register nothing | `RegisterAttendee_DeclineOrCancel_RegistersNothing` |
| Invalid answers are asked for again, with reasons | `RegisterAttendee_InvalidAnswers_AreAskedForAgainWithReasons` |
| A `2025-11-25` client gets a nested `elicitation/create` | `RegisterAttendee_LegacyClient_UsesElicitationCreate` |
| URL mode: completion detected by retry plus `requestState`, with no notification | `ConnectAccount_SendsAUrlRequest_AndDetectsCompletionOnRetry` |
| URL mode gives up after three unfinished attempts | `ConnectAccount_GivesUpAfterMaxAttempts` |
| URL mode decline and cancel connect nothing | `ConnectAccount_DeclineOrCancel_ConnectsNothing` |
| No URL request for a client without `elicitation.url` | `ConnectAccount_ClientWithoutUrlMode_GetsAToolError` |

## Copilot surface behavior

| Surface | Version | Form mode | URL mode | Status | Evidence |
|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | Declared; retried once with `decline`, no form shown | Declared (`elicitation.url`); retried once with `decline`, no page opened | **Partially supported**: the protocol works, but non-interactive mode never asks the user | Server log below, captured 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown: how each field type renders | Unknown: whether it asks before opening the URL | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

Autopilot and no active turn: in `-p` mode, which runs without a user, every elicitation was
answered `decline`, as expected. Because the `2026-07-28` path only asks for input inside a
`tools/call` result, there is always an active turn. Server-initiated elicitation outside a turn
(the `2025-11-25` standalone stream) wasn't exercised.

### Copilot CLI capture

The server ran with default settings, and Copilot was asked to call each tool:

```
MCP request tools/call register_attendee
audit user=anonymous tool=register_attendee outcome=input_required
MCP request tools/call register_attendee
audit user=anonymous tool=register_attendee outcome=ok
MCP request tools/call connect_account
audit user=anonymous tool=connect_account outcome=input_required
MCP request tools/call connect_account
audit user=anonymous tool=connect_account outcome=ok
```

The model reported "The user chose 'decline'. Nothing was registered for MCP Dev Days." and "The
user chose 'decline'. Contoso Calendar was not connected." `connect_account` returned an
`InputRequiredResult` rather than an error, which shows the CLI declared `elicitation.url`.

### Replay steps for untested surfaces

1. Start the server (`Features:Elicitation` is on by default). For remote clients, expose it with a
   Dev Tunnel and set `Elicitation:PublicBaseUrl` to the tunnel address.
2. Ask the client to call `register_attendee` for any event. Record how each field in the table
   above renders: text box, number input, checkbox, dropdown, multi-select, titles and defaults.
   Submit an out-of-range guest count to see how the re-ask message is shown.
3. Decline once and cancel once, and note whether the client distinguishes them.
4. Ask it to call `connect_account`. Note whether it asks for consent before opening the page, and
   what happens if you continue before pressing **Connect** on the page.
