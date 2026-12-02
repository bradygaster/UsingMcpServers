# Multi round-trip requests (MRTR)

**Protocol revisions:** `2026-07-28`

Covers issue #33. In `2026-07-28` (SEP-2322), a server that needs input from the user mid-request
doesn't send a nested `elicitation/create` request. It returns an `InputRequiredResult`
(`resultType: "input_required"`) carrying `inputRequests` and an opaque `requestState`. The client
fulfills the requests and retries the original request with a new JSON-RPC id, echoing
`requestState` and adding `inputResponses`. The `Mrtr` feature (`Features:Mrtr`,
`src/McpShowcase.Server/Mrtr/`) owns these demos. Rich form fields and URL-mode elicitation are in
[elicitation.md](elicitation.md) (#19).

## Server behavior (MCP C# SDK 2.4.0)

Both tools use the stateless pattern: throw `InputRequiredException(inputRequests, requestState)`
and read `request.Params.InputResponses` and `request.Params.RequestState` on the retry. Nothing is
kept in server memory between rounds, so any instance can serve any round.

- **`book_table`** asks for two inputs in one round: a seating choice (single-select enum) and a
  boolean confirmation. If a retry answers only some of them, the answered ones go into
  `requestState` and the tool asks again for the rest, instead of failing.
- **`create_workspace`** needs two sequential rounds, because the confirmation quotes the name
  chosen in the first round. The name is carried to round 3 only inside `requestState`.

The spec says `requestState` is attacker-controlled. `RequestStateProtector` signs it with
HMAC-SHA256 and binds it to:

- the authenticated principal (`sub`, or `anonymous`)
- the operation (`tools/call:<tool>`) and a SHA-256 digest of the call's arguments
- an expiry (`Mrtr:StateLifetimeSeconds`, default 300)

State that fails any check is rejected with JSON-RPC `-32602` (InvalidParams). The payload is signed,
not encrypted, so don't put secrets in it. The key is random per process unless `Mrtr:StateKey`
(base64, 32+ bytes) is set; set it on every instance when load-balancing. These checks bound replay
but don't make state single-use; a tool that must redeem something at most once needs a server-side
record.

Servers must not send input requests the client can't handle. If the client didn't negotiate
`2026-07-28` (`McpServer.IsMrtrSupported`) or didn't declare `elicitation`, the tools return an
`isError` result explaining why, rather than an `InputRequiredResult`. A declined or cancelled
elicitation ends the call with a final "Nothing was done" result.

The audit filter (#39) records `input_required` rounds as `outcome=input_required`, not as failures.
Each round also logs `MRTR <tool>: requestState=<bool> inputResponses=[key=action, ...]`.

| Behavior | Test |
|---|---|
| Two inputs requested in one round, then a `complete` result | `MrtrTests.BookTable_AsksForTwoInputsInOneRound_ThenCompletes` |
| A partial answer gets a new `InputRequiredResult` for only what's missing | `BookTable_PartialAnswers_AsksAgainOnlyForWhatIsMissing` |
| Two sequential rounds, retried automatically by the SDK client's elicitation handler | `CreateWorkspace_TakesTwoSequentialRounds_WithTheSdkClientRetryingAutomatically` |
| `requestState` round-trips across rounds | `RequestState_RoundTripsAcrossRounds` |
| Tampered state is rejected | `TamperedRequestState_IsRejectedAsInvalidParams` |
| State replayed on a different request is rejected | `RequestState_FromADifferentRequest_IsRejected` |
| Expired state is rejected | `ExpiredRequestState_IsRejected` |
| No input requests for a client without elicitation | `ClientWithoutElicitation_GetsAToolErrorInsteadOfInputRequests` |
| A declined input completes without acting | `DeclinedInput_CompletesWithoutDoingAnything` |
| Every final result carries `resultType: "complete"` on the wire | `OrdinaryToolResults_AreMarkedComplete` plus the `complete` assertions above |
| Audit records `input_required`, not `failed` | `AuditLog_RecordsInputRequiredRoundsAsInputRequired_NotFailed` |

The wire-level tests post raw JSON-RPC so they can control `requestState`, `inputResponses` and the
JSON-RPC id. The SDK 2.4.0 server writes `"resultType": "complete"` on final results itself.

## Copilot surface behavior

| Surface | Version | Declares elicitation | Retries automatically | Multiple input requests | Status | Evidence |
|---|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | Yes | Yes, with a new request, echoing `requestState` | Answers every request in one retry. In `-p` mode every input is answered `decline`, without prompting | **Supported** (protocol), **Partial** (no user is asked in `-p` mode) | Server logs below, captured 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | Unknown | Unknown: whether both forms are shown together or one at a time | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

The server ran with default settings, and Copilot was asked to call `book_table` and then
`create_workspace`:

```
MCP request tools/call book_table
MRTR book_table: requestState=False inputResponses=[]
audit user=anonymous tool=book_table outcome=input_required
MCP request tools/call book_table
MRTR book_table: requestState=True inputResponses=[confirm=decline, seating=decline]
audit user=anonymous tool=book_table outcome=ok
MCP request tools/call create_workspace
MRTR create_workspace: requestState=False inputResponses=[]
audit user=anonymous tool=create_workspace outcome=input_required
MCP request tools/call create_workspace
MRTR create_workspace: requestState=True inputResponses=[name=decline]
audit user=anonymous tool=create_workspace outcome=ok
```

The CLI showed one tool call per tool, not one per round. The model saw only the final result
("The user chose 'decline' for 'seating'. Nothing was done.") and never the `InputRequiredResult`.
Because the first round was declined, the second round of `create_workspace` wasn't reached.

### Replay steps for untested surfaces

1. Start the server (`Features:Mrtr` is on by default). For remote clients, expose it with a Dev
   Tunnel.
2. Ask the client to call `book_table` (any restaurant, party of 4). Note whether it shows the
   seating and confirmation forms together or one after the other.
3. Ask it to call `create_workspace` and accept the name form. Check that a second form quoting the
   chosen name appears.
4. In the server log, the `MRTR` lines show whether each retry echoed `requestState` and what was
   answered. A second `tools/call` without `requestState=True` means the client doesn't support MRTR.
