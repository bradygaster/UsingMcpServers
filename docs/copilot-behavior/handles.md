# Server-minted handles for cross-call state

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #34. The `2026-07-28` revision removes `Mcp-Session-Id` (see the
[changelog](https://modelcontextprotocol.io/specification/2026-07-28/changelog)). A server that needs
state across calls mints an explicit handle and returns it in an ordinary tool result. The client,
which in practice means the model, sends the handle back as an ordinary argument on later calls.
Because the state lives in the server's store rather than in a transport session, it doesn't depend
on which HTTP connection carries the request, and it can survive a server restart.

## Server behavior (MCP C# SDK 2.4.0)

The `Carts` feature (`Features:Carts`, `src/McpShowcase.Server/Carts/`) adds three tools:

| Tool | Arguments | Returns |
|---|---|---|
| `cart_create` | none | `{ cartId, expiresAt, items: [] }` |
| `cart_add_item` | `cartId`, `sku`, `quantity` (1–99, default 1) | The updated cart |
| `cart_view` (read-only) | `cartId` | The cart |

`CartStore` keeps carts in SQLite through `Microsoft.Data.Sqlite`:

- **Handles** are `cart_` plus 128 random bits in base64url, so they can't be guessed.
- **Expiry**: each cart expires a fixed `Carts:LifetimeMinutes` (default 30) after it's created. The
  store reads the clock from the DI `TimeProvider`, so tests can control time.
- **Ownership**: each cart is bound to the `sub` claim of the caller that created it. The store reads
  it from `RequestContext.User`, which the SDK fills in from ASP.NET Core authentication. Without
  the protected profile (see [authorization.md](authorization.md)), every caller is `anonymous`. A
  handle owned by someone else gets the same "not found" error as an unknown handle, so handles
  can't be probed.
- **Storage**: `Carts:ConnectionString` defaults to `carts.db` in the system temp directory.

Failures are tool errors (`isError: true`), and the error text tells the model to call
`cart_create` again.

| Behavior | Test |
|---|---|
| The handle carries state across calls, and repeated adds accumulate | `CartTests.Handle_CarriesStateAcrossCalls` |
| A malformed or unknown handle is a tool error | `InvalidHandle_IsToolError` (2 cases) |
| An invalid quantity is a tool error | `InvalidQuantity_IsToolError` |
| A handle works until its lifetime ends, then reports "has expired" | `ExpiredHandle_IsRejected` |
| Another authenticated user can't view or modify the cart | `Handle_IsIsolatedToTheUserWhoCreatedIt` |
| The cart survives a server restart on the same database | `Handle_SurvivesServerRestart` |

`SqliteTestDatabase` (tests) gives other features a reusable throwaway database when their state
needs to outlive a server instance.

## Copilot surface behavior

| Surface | Version | Negotiated revision | Carries the handle | Status | Evidence |
|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | `2026-07-28` | Yes. Carried it in 4 of 4 single-prompt trials, and after a server restart in a resumed session | **Supported** | Server log below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

```bash
ASPNETCORE_URLS=http://127.0.0.1:5400 Carts__ConnectionString="Data Source=/tmp/cartprobe.db" \
  dotnet run --project src/McpShowcase.Server -c Release --no-launch-profile
copilot -p "Using the showcase MCP server: create a shopping cart, add 2 of SKU MUG-001, then add 1 of SKU TEE-042, then view the cart and print its raw contents." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5400/","tools":["*"]}}}' \
  --allow-all-tools
```

Server log for trial 1. Every later call used the exact handle that `cart_create` returned:

```
cart_create cartId=cart_eTxfRa60y-sLd8whtqiapQ owner=anonymous
cart_add_item cartId=cart_eTxfRa60y-sLd8whtqiapQ sku=MUG-001 quantity=2
cart_add_item cartId=cart_eTxfRa60y-sLd8whtqiapQ sku=TEE-042 quantity=1
cart_view cartId=cart_eTxfRa60y-sLd8whtqiapQ
```

Trials 2–4 used a shorter prompt: "make a new cart, put 3 units of SKU BOOK-7 in it, and tell me
what's in the cart". Each made exactly three calls with a consistent handle, and the server logged
no "not found", "expired" or "not a cart handle" errors.

**Restart and resume:** the server was stopped and started again on the same database file. Then
`copilot --resume=<trial 1 session> -p "Add 1 more MUG-001 to that same cart and show me the cart again."`
recalled the handle from the conversation history:

```
cart_add_item cartId=cart_eTxfRa60y-sLd8whtqiapQ sku=MUG-001 quantity=1
cart_view cartId=cart_eTxfRa60y-sLd8whtqiapQ
→ {"items":[{"sku":"MUG-001","quantity":3},{"sku":"TEE-042","quantity":1}], …}
```

The handle lives only in the model's context, so a brand-new conversation can't recover it.

### Replay steps for untested surfaces

1. Start the server as above. For remote clients, expose it with a Dev Tunnel.
2. Add the server to VS Code (`.vscode/mcp.json`, `"type": "http"`) or to the Copilot app.
3. Ask for a multi-step cart task, then compare the `cartId` in each `cart_*` log line. Every call
   after `cart_create` should use the same handle, and the log should have no "not found" errors.
