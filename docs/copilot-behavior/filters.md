# Filters, per-user identity and tool visibility

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #39. The MCP C# SDK has a request-filter pipeline (`WithRequestFilters`) that wraps
each MCP method the way ASP.NET Core middleware wraps an HTTP request. The `Filters` feature
(`Features:Filters`, `src/McpShowcase.Server/Filters/`) uses it for three cross-cutting concerns,
and uses ASP.NET Core `[Authorize]` through `AddAuthorizationFilters()` for per-user tool visibility.

## Server behavior (MCP C# SDK 2.4.0)

| Concern | How it's built | Result the client sees |
|---|---|---|
| Audit logging | `AddCallToolFilter`, registered first so it's outermost. Records user (`sub` claim, or `anonymous`), tool, outcome and duration to `AuditLog` and the log (`audit user=… tool=… outcome=…`) | Nothing; it's server-side only |
| Rate limiting | `AddCallToolFilter` with a `PartitionedRateLimiter` partitioned by user (`Filters:RateLimit:PermitsPerMinute`, default 30, fixed one-minute window) | A tool error (`isError: true`): `Rate limit exceeded for '<tool>'. Retry after N seconds.` |
| Per-user tool visibility | `[Authorize(Roles = "admin")]` on `admin_report`, enforced by `AddAuthorizationFilters()` | `tools/list` omits the tool for users without the role. Calling it anyway is a JSON-RPC error: `Access forbidden: This tool requires authorization.` |
| Cache hint | `AddListToolsFilter` sets `cacheScope: "private"` (SEP-2549) on `tools/list` | Shared caches and gateways must not serve one user's tool list to another |

`whoami` returns the identity the server derived from the bearer token (`user`, `isAuthenticated`,
`roles`). Identity always comes from `RequestContext.User`, which ASP.NET Core authentication
fills in. The catalog isn't keyed by connection or session, because `2026-07-28` clients are served
statelessly: the SDK evaluates `[Authorize]` on every `tools/list` and `tools/call` against the
current request's user (`AuthorizationFilterSetup.FilterAuthorizedItemsAsync`), so identity-scoped
catalog filtering is built in.

Roles come from the `role` claim. Mint local tokens with:

```bash
dotnet run --project src/McpShowcase.Server -- --mint-dev-token --subject alice --role admin
dotnet run --project src/McpShowcase.Server -- --mint-dev-token --subject bob
```

Without the protected profile (see [authorization.md](authorization.md)), every caller is
`anonymous`, shares one rate-limit partition, and can't see `admin_report`.

Two SDK details shape the filter code:

- A tool's `McpException` propagates through call-tool filters and is converted to an `isError`
  result afterwards, so the audit filter records it as `error` and rethrows.
- The authorization check runs in the SDK's alternate-result pipeline, before these call-tool
  filters. A denied call therefore never reaches the audit or rate-limit filters.

| Behavior | Test |
|---|---|
| Every call is audited with user and outcome, including tool errors | `FilterTests.AuditFilter_RecordsEveryToolCallWithUserAndOutcome` |
| The rate limit is per user and returns a tool error | `RateLimitFilter_ReturnsToolErrorPerUser` |
| Two users see different `tools/list` results, marked `cacheScope: private` | `ToolVisibility_IsFilteredPerUserAndMarkedPrivate` |
| A user without the role is denied even when calling the tool by name | `UnauthorizedCall_IsDeniedEvenWhenToolNameIsKnown` |
| Identity and roles come from the authenticated token | `Identity_ComesFromTheAuthenticatedToken` |

## Copilot surface behavior

| Surface | Version | Negotiated revision | Per-user visibility | Rate-limit error | Status | Evidence |
|---|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | `2026-07-28` | Yes. `bob` saw 21 tools without `admin_report`, and Copilot reported it as unavailable | Shown verbatim as a failed tool call; the model reported it and didn't retry | **Supported** | Transcript below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

The server ran with the protected profile and `--Filters:RateLimit:PermitsPerMinute=3`. Each
prompt passed one user's token as a static `Authorization` header in `--additional-mcp-config`.

As `bob` (no roles), asked to list tools, call `whoami`, then call `admin_report`:

```
● Search tools admin_report · pattern: "admin_repo… No tools found matching pattern 'admin_report'.
● whoami (MCP: showcase) {"user":"bob","isAuthenticated":true,"roles":[]}
```

Copilot listed 21 showcase tools, none of them `admin_report`, and said the server didn't offer it.
Because the tool wasn't in its catalog, Copilot never sent the call.

As `alice` (`admin`), asked to call `whoami` five times without retrying:

```
● whoami (MCP: showcase) {"user":"alice","isAuthenticated":true,"roles":["admin"]}   ×3
✗ whoami (MCP: sh… MCP server 'showcase': Rate limit exceeded for 'whoami'. Retry after 60 seconds.   ×2
```

Server audit log for the whole capture:

```
audit user=bob tool=whoami outcome=ok
audit user=alice tool=whoami outcome=ok      ×3
audit user=alice tool=whoami outcome=error   ×2
```

`bob`'s call didn't use up `alice`'s quota, which shows the limiter is partitioned per user.

### Replay steps for untested surfaces

1. Start the server with the protected profile (see [authorization.md](authorization.md)) and a low
   `Filters:RateLimit:PermitsPerMinute`. For remote clients, expose it with a Dev Tunnel.
2. Mint a token for each user with `--mint-dev-token --subject <name> [--role admin]`, and add the
   server to the client with a static `Authorization: Bearer <token>` header.
3. Compare the tool lists for the two users, then call `whoami` repeatedly and note how the client
   shows the rate-limit error and whether it retries.
