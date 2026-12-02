# Pagination

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #40. `tools/list`, `prompts/list`, `resources/list` and `resources/templates/list`
take an opaque `cursor` and return `nextCursor` when more results remain. Clients must treat the
cursor as opaque and keep asking until `nextCursor` is absent.

## Server behavior (MCP C# SDK 2.4.0)

The SDK only pages what a custom `WithList*Handler` returns. Primitives registered with
`WithTools`/`WithResources` are never split up: when the request has no cursor, the SDK appends all
of them to the first page. Calls and reads for names it doesn't know fall through to
`WithCallToolHandler` / `WithReadResourceHandler`.

`Features:LargeCatalog` (off by default) uses those hooks to add a generated catalog:

| Setting | Default | Meaning |
|---|---|---|
| `LargeCatalog:Tools` | 100 | Tools named `catalog_tool_000` … `catalog_tool_099`. Each returns `"{name} called."` |
| `LargeCatalog:Resources` | 500 | Resources `showcase://catalog/000` … `showcase://catalog/499`. Each reads as `"Catalog entry {i}."` |
| `LargeCatalog:PageSize` | 50 | Generated items per page |

- Cursors are base64 of `kind:offset` (for example `dG9vbHM6NTA=` is `tools:50`). Cursors are
  stable: walking the list twice gives the same cursors and pages.
- A cursor that isn't valid base64, points past the end, or belongs to the other list (a
  `resources` cursor sent to `tools/list`) returns `-32602` Invalid params.
- With defaults, `tools/list` takes 2 pages (the first also holds the server's own tools) and
  `resources/list` takes 10.
- Each page is logged: `tools/list page cursor=(none) returned 0..50 of 100`.

Enable it with `Features__LargeCatalog=true dotnet run --project src/McpShowcase.Server`.

`PaginationTests` walks both lists page by page, checks that every generated item appears exactly
once, that cursors repeat across walks, that the SDK's convenience `ListToolsAsync()` /
`ListResourcesAsync()` follow cursors to the end, that bad cursors are rejected, and that the
catalog is absent when the flag is off.

## Copilot surface behavior

| Surface | Version | Behavior | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | Followed `nextCursor` to the last `tools/list` page, saw all 100 catalog tools, and called `catalog_tool_099` (on page 2) and `catalog_tool_007` (on page 1). It never called `resources/list` (see [resources.md](resources.md)), so resource paging is not exercised | **Follows cursors (tools)** | Capture below, 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

One `copilot -p` run with `Features__LargeCatalog=true`, asking how many `catalog_tool_` tools it
could see and to call `catalog_tool_099` and `catalog_tool_007`. Copilot answered:

```
**100 tools** (`catalog_tool_000`–`catalog_tool_099`).
- `catalog_tool_099 called.`
- `catalog_tool_007 called.`
```

Server log, `request handler called` counts and page lines:

```
   1 method 'server/discover'
   1 method 'subscriptions/listen'
   2 method 'tools/list'
   2 method 'tools/call'
tools/list page cursor=(none) returned 0..50 of 100
tools/list page cursor=dG9vbHM6NTA= returned 50..100 of 100
```

The two `tools/list` calls are one walk: the first without a cursor, the second with the cursor
from page 1. With more than 100 tools loaded, the run still completed normally.

### Replay steps for untested surfaces

1. Start the server with `Features__LargeCatalog=true Logging__LogLevel__ModelContextProtocol=Debug`.
2. Connect the client and ask how many `catalog_tool_` tools it has, then ask it to call
   `catalog_tool_099`.
3. Check the `tools/list page cursor=` lines. A second line with a cursor means the client
   followed `nextCursor`. Record any tool-count limit or warning the client shows.
4. If the client can browse or attach resources, open its resource picker and look for
   `showcase://catalog/499`, then check for `resources/list page` lines past the first.

## Limitations

- Only generated items are paged. The server's own tools and resources always land on the first
  page, because that's how the SDK merges registered primitives.
- The catalog is static. A real server whose list changes between pages would need cursors that
  stay valid across changes, or a list-changed notification so clients restart the walk.
- The catalog is off by default so it doesn't crowd normal demos and other features' tests.
