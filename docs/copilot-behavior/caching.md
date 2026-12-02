# Caching hints

**Protocol revisions:** `2026-07-28`

Covers issue #35. In the `2026-07-28` revision (SEP-2549), `server/discover`, `tools/list`,
`prompts/list`, `resources/list`, `resources/templates/list` and `resources/read` results carry:

- `ttlMs`: how long the result stays fresh. `0` means immediately stale.
- `cacheScope`: `public` (any cache, including a shared gateway, may reuse it for any user) or
  `private` (only the requesting user's client may cache it).

## Server behavior (MCP C# SDK 2.4.0)

The SDK always sends both fields to `2026-07-28` clients. When a handler leaves them unset, it fills
in `ttlMs: 0` and `cacheScope: private`, which means "don't cache". `server/discover` is hardcoded
to the same values. The SDK leaves both fields off results for `2025-11-25` clients, which may
reject them as unknown keys.

`Features:Caching` (on by default) replaces those defaults:

| Result | `ttlMs` | `cacheScope` | How |
|---|---|---|---|
| `server/discover` | 600000 (10 min) | `public` | Outgoing message filter. The SDK gives no hook for discover, so the filter rewrites the response on the way out (it's the only result with `supportedVersions`) |
| `prompts/list`, `resources/list`, `resources/templates/list` | 300000 (5 min) | `public` | List filters (`AddList*Filter`) |
| `tools/list` | 300000 (5 min) | `private` | The Filters feature marks it `private`, because which tools a caller sees depends on who they are. The Caching filter only fills in fields that are still unset |
| `resources/read` `showcase://guide`, `showcase://logo.png`, `showcase://about` | 3600000 (1 h) | `public` | `AddReadResourceFilter`, keyed by URI (`CachingFeature.HintsFor`) |
| `resources/read` `showcase://notes/{id}` | 30000 (30 s) | `public` | Notes change through `update_note`, so the TTL is short |
| `resources/read` `showcase://me` | 60000 (1 min) | `private` | Per-user: the text names the caller |

Every filter checks the request's protocol version first, so `2025-11-25` clients still get no
hints. Writing this feature showed that the Filters feature was sending `cacheScope` to
`2025-11-25` clients on `tools/list`. That was bug #81, fixed here with the same check.

`tools/list` order is stable: the SDK keeps primitives in insertion order, and the features
register them in the same order on every start.

### Tests

`tests/McpShowcase.Tests/CachingTests.cs`:

| Test | What it proves |
|---|---|
| `ServerDiscover_CarriesPublicTenMinuteHints` | Raw `server/discover` has `ttlMs: 600000` and `cacheScope: "public"` |
| `SharedLists_ArePublicWithListTtl` | Raw `prompts/list`, `resources/list` and `resources/templates/list` have `ttlMs: 300000` and `public` |
| `ToolsList_KeepsListTtlButStaysPrivate_BecauseVisibilityDependsOnTheCaller` | Raw `tools/list` has `ttlMs: 300000` and `private` |
| `ResourcesRead_CarriesPerResourceHints` | Every resource's `resources/read` has the TTL and scope in the table above, with `showcase://me` `private` |
| `PerUserResource_NamesTheCaller` | `showcase://me` returns the caller's identity and `CacheScope.Private` through the SDK client |
| `ToolsList_ReturnsTheSameOrderEveryTime` | Six `tools/list` calls return identical name sequences |
| `LegacyClients_GetNoCacheHints` | A `2025-11-25` client gets no `ttlMs` or `cacheScope` on `tools/list`, `resources/list` or `resources/read` (the regression test for #81) |

## Copilot surface behavior

| Surface | Version | Re-fetch behavior | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | Each run starts fresh: one `server/discover` and at least one `tools/list`, even when the previous run's results were still inside their TTL. In one short run it called `tools/list` 3 times despite `ttlMs: 300000`. It never called `resources/list` or `resources/read` (see [resources.md](resources.md)) | **Hints not honored** | Capture below, 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

Two `copilot -p` runs, against one server with `Features:Caching` on. The first asked for two
`echo` calls and a read of `showcase://guide`. Copilot answered that the guide "was not accessible".
The second run, started right after, asked for one `echo` call. These are the `request handler
called` lines from the server log, in order:

```
   1 method 'server/discover'
   1 method 'subscriptions/listen'
   1 method 'tools/list'
   2 method 'tools/call'
   1 method 'server/discover'
   1 method 'subscriptions/listen'
   3 method 'tools/list'
   1 method 'tools/call'
```

The CLI has no cache that outlives a run, and within a run it doesn't hold `tools/list` for its
`ttlMs`. Its listen stream asks for `toolsListChanged`, which is how it learns about tool changes.

### Replay steps for untested surfaces

1. Start the server with debug MCP logging:
   `Logging__LogLevel__ModelContextProtocol=Debug dotnet run --project src/McpShowcase.Server`.
2. Connect the client and use a tool a few times over several minutes, across at least one
   client restart.
3. Count the `server/discover` and `tools/list` `request handler called` lines. Record whether
   re-fetches happen inside the 10-minute and 5-minute TTLs, and whether a restart re-fetches.
4. If the client can attach resources, read `showcase://guide` twice within an hour, and
   `showcase://me` twice more than a minute apart. Record whether the second guide read reaches the
   server.

## Limitations

- The discover rewrite works on the JSON response, because the SDK registers `server/discover`
  itself and exposes no handler or filter for it. It's matched by the `supportedVersions` key.
- The TTLs are fixed demo values. A real server would pick them from how often each list or
  resource changes, and should send a list-changed or `resources/updated` notification when data
  changes before its TTL runs out.
- Nothing here checks how a shared gateway treats `public` against `private`. Only client
  behavior was observed.
