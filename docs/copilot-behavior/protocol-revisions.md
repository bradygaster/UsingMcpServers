# Protocol revisions: `2026-07-28` versus `2025-11-25`

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #27. The showcase server serves both revisions from the same endpoint:

- **`2026-07-28`** is stateless. The client calls `server/discover` (no `initialize`), every request
  carries its own `_meta` (protocol version, client info, capabilities), and there is no
  `Mcp-Session-Id` and no SSE resumability.
- **`2025-11-25`** is session-based: `initialize` and `notifications/initialized`, an
  `Mcp-Session-Id` header, and a standalone `GET` stream for server-initiated messages.

## Feature mechanisms in each revision

Every row is backed by a test in `tests/McpShowcase.Tests` (the test named in the last column).

| Feature | `2026-07-28` | `2025-11-25` | Tests |
|---|---|---|---|
| Connection setup | `server/discover`, no session | `initialize` + `Mcp-Session-Id` | `ProtocolNegotiationTests` |
| Elicitation | MRTR: `input_required` result with `inputRequests` | Server sends `elicitation/create` | `ElicitationTests.RegisterAttendee_LegacyClient_UsesElicitationCreate` |
| Sampling | MRTR `inputRequests` entry with `sampling/createMessage` | Server sends `sampling/createMessage` | `SamplingTests.ClientModel_LegacyClient_UsesSamplingCreateMessage` |
| Roots | MRTR `inputRequests` entry with `roots/list` | Server sends `roots/list` | `RootsTests.Roots_LegacyClient_UsesRootsList` |
| Resource updates | `subscriptions/listen` stream | `resources/subscribe`, then notifications on the `GET` stream | `ResourcesTests.*ThroughSubscriptionsListen` / `*ThroughResourcesSubscribe` |
| `list_changed` notifications | Opt-in per type on `subscriptions/listen`, tagged with a subscription ID | Sent on the session's `GET` stream | `SubscriptionTests`, `DynamicToolsTests.LegacyClient_*` |
| Logging | Per-request `_meta` `io.modelcontextprotocol/logLevel` (see #75) | `logging/setLevel` for the session | `LoggingTests.LegacyClient_UsesSetLevel` |
| Missing resource | `-32602` Invalid params | `-32002` Resource not found | `ResourcesTests.MissingResource_*` |
| Cache hints | `ttl` and `cacheScope` on list and read results | None | `CachingTests.LegacyClients_GetNoCacheHints` |
| Tasks | `io.modelcontextprotocol/tasks` extension | N/A: the SDK client throws "requires a newer protocol revision that supports tasks" | `TasksTests` |
| Cancellation | Aborting the request stream cancels the tool | `notifications/cancelled`, but the SDK client never sends it for streamed calls (#87) | `ProgressTests.Cancelling_StopsTheToolWithinOneSecond` |
| Broken response stream | Request is lost; the client must re-issue it | SSE resumability with `Last-Event-ID` (not exercised here) | `ProtocolRevisionTests.DroppedResponseStream_IsRecoveredByReissuingTheRequest` |

### Dropped stream on `2026-07-28`

`ProtocolRevisionTests` cuts the first `tools/call` SSE response right after its first event (a
progress notification). MCP C# SDK 2.4.0 has no resumability on `2026-07-28` and doesn't retry
on its own: `CallToolAsync` throws `McpException` ("Streamable HTTP POST response completed without
a reply to request with ID …"). Re-issuing the same call succeeds, because the stateless server
serves it from scratch. Tools that aren't idempotent need their own guard before callers retry.

## Test matrix

Run the whole suite as `2025-11-25` clients by setting `MCP_TEST_PROTOCOL_VERSION`. CI runs both:

```
dotnet test --project tests/McpShowcase.Tests
MCP_TEST_PROTOCOL_VERSION=2025-11-25 dotnet test --project tests/McpShowcase.Tests
```

`ShowcaseServer` applies the variable to every client that doesn't pin a revision itself. Tests
for a mechanism that only exists in `2026-07-28` call `ProtocolRevision.RequireModern(...)` and
are reported as skipped (N/A). Wire-level tests that send their own `MCP-Protocol-Version` header,
such as `MrtrTests`, `CachingTests` and the `Modern*`/`Legacy*` pairs, run unchanged in both legs.

Results with MCP C# SDK 2.4.0 (184 tests per leg):

| Test class | `2026-07-28` | `2025-11-25` | N/A on `2025-11-25` because |
|---|---|---|---|
| AppsTests | 14 pass | 14 pass | |
| AuthenticationTests | 7 pass | 7 pass | |
| CachingTests | 13 pass | 13 pass | |
| CartTests | 7 pass | 7 pass | |
| CompletionsTests | 8 pass | 8 pass | |
| DynamicToolsTests | 4 pass | 3 pass, 1 N/A | `subscriptions/listen` |
| ElicitationTests | 12 pass | 12 pass | |
| FeatureFlagTests | 2 pass | 2 pass | |
| FilterTests | 5 pass | 5 pass | |
| HeadersTests | 5 pass | 5 pass | |
| LoggingTests | 4 pass | 3 pass, 1 N/A | per-request `_meta` logLevel |
| MrtrTests | 11 pass | 11 pass | |
| PaginationTests | 8 pass | 8 pass | |
| ProgressTests | 2 pass | 1 pass, 1 **fail** (skipped, #87) | cancellation bug, not N/A |
| PromptsTests | 5 pass | 5 pass | |
| ProtocolNegotiationTests | 5 pass | 4 pass, 1 N/A | the unpinned-client case is pinned by the leg |
| ProtocolRevisionTests | 1 pass | 1 N/A | no stateless stream to drop |
| ResourcesTests | 9 pass | 6 pass, 3 N/A | `subscriptions/listen`; `-32602` error code |
| RootsTests | 7 pass | 7 pass | |
| SamplingTests | 7 pass | 7 pass | |
| SchemasTests | 7 pass | 7 pass | |
| SkillsTests | 9 pass | 9 pass | |
| SubscriptionTests | 9 pass | 1 pass, 8 N/A | `subscriptions/listen` |
| TasksTests | 8 pass | 2 pass, 6 N/A | tasks extension |
| TelemetryTests | 2 pass | 2 pass | |
| ToolsTests | 9 pass | 9 pass | |
| TranslationToolTests | 4 pass | 4 pass | |

On `2025-11-25`, `FilterTests` and `CachingTests.PerUserResource_NamesTheCaller` assert that
`cacheScope` is absent rather than `private`.

## Copilot behavior

| Surface | Version | Revision negotiated | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI | 1.0.118 | `2026-07-28` | **Supported** (stateless `2026-07-28`) | Capture below |
| VS Code Copilot Chat | — | — | **Untested** | |
| Copilot app | — | — | **Untested** | |

### Capture (Copilot CLI 1.0.118)

Server on `127.0.0.1:5416`, behind a logging proxy on `5417` that prints each request's method,
`MCP-Protocol-Version` and `Mcp-Method` headers:

```
copilot -p "Call the showcase echo tool with message 'revision probe' and report its exact output." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5417/","tools":["*"]}}}' \
  --allow-tool showcase --deny-tool shell
```

Proxy log:

```
POST 2026-07-28 server/discover
POST 2026-07-28 subscriptions/listen
POST 2026-07-28 tools/list
POST 2026-07-28 tools/call
```

The server handled no `initialize`. The transcript shows `showcase-echo` called with
`{"message":"revision probe"}`, the result `revision probe`, and the reply `revision probe`.

## Limitations

- This repo has no test for a `2025-11-25` client resuming a broken stream with `Last-Event-ID`.
- The Copilot capture covers one tool call. Copilot's behavior against a server that only speaks
  `2025-11-25` wasn't tested.
