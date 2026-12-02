# Copilot × MCP behavior matrix

One row per feature issue in the [MCP feature epic (#30)](https://github.com/bradygaster/UsingMcpServers/issues/30),
one column per Copilot surface. Each cell summarizes the versioned record in
[`docs/copilot-behavior/`](copilot-behavior/); follow the **Evidence** link for the capture
(transcript, server log or screenshot) and the replay steps for every **Untested** cell.

Server baseline: MCP C# SDK `ModelContextProtocol` 2.4.0, protocol revision `2026-07-28`
(legacy `2025-11-25` covered by the test suite only).

| Surface | Version | Date | Mode |
|---|---|---|---|
| Copilot CLI | 1.0.118 | 2026-12-01 | Non-interactive `copilot -p`. Interactive CLI is **Untested** for every feature: the agent can't drive the terminal UI. |
| VS Code Copilot Chat | Not captured | — | No interactive VS Code session was available. |
| Copilot app | 1.5.0 (client `github/autopilot 1.5.0`) | 2026-12-02 | HTTP entry in `~/.copilot/mcp-config.json`. |

Statuses: **Supported**, **Partially supported**, **Not supported** or **Untested**, as defined in
the [evidence template](copilot-behavior/_template.md#status-meanings). Nothing here is reported
as supported from documentation alone. Tests use the SDK's own client and prove protocol
behavior only, never Copilot behavior.

## Matrix

| Feature | Issue | Copilot CLI 1.0.118 | VS Code Copilot Chat | Copilot app 1.5.0 | Code | Tests | Evidence and replay |
|---|---|---|---|---|---|---|---|
| Tools: annotations, structured output, content, errors | [#12](https://github.com/bradygaster/UsingMcpServers/issues/12) | **Partially supported**: uses `title`, renders text/image/embedded/structured content and both error kinds; drops `resource_link` and `audio`; annotations don't change approval | **Untested** | **Untested** (a basic `echo` call works, see note 1) | [Tools/](../src/McpShowcase.Server/Tools/) | [ToolsTests.cs](../tests/McpShowcase.Tests/ToolsTests.cs) | [tools.md](copilot-behavior/tools.md) |
| Dynamic tools and `toolsListChanged` | [#13](https://github.com/bradygaster/UsingMcpServers/issues/13) | **Supported**: re-lists and calls the new tool in the same turn | **Untested** | **Supported**: beta tools appear, are called and disappear in the same session (2026-12-02) | [DynamicTools/](../src/McpShowcase.Server/DynamicTools/) | [DynamicToolsTests.cs](../tests/McpShowcase.Tests/DynamicToolsTests.cs) | [dynamic-tools.md](copilot-behavior/dynamic-tools.md) |
| Progress and cancellation | [#14](https://github.com/bradygaster/UsingMcpServers/issues/14) | **Partially supported**: sends a `progressToken` but shows no progress; SIGINT aborts the stream (tool cancelled) without `notifications/cancelled` | **Untested** | **Untested** | [Progress/](../src/McpShowcase.Server/Progress/) | [ProgressTests.cs](../tests/McpShowcase.Tests/ProgressTests.cs) | [progress-and-cancellation.md](copilot-behavior/progress-and-cancellation.md) |
| Logging (deprecated) | [#15](https://github.com/bradygaster/UsingMcpServers/issues/15) | **Not supported**: sends no `_meta` logLevel or `logging/setLevel`, so no logs flow | **Untested** | **Untested** | [Logging/](../src/McpShowcase.Server/Logging/) | [LoggingTests.cs](../tests/McpShowcase.Tests/LoggingTests.cs) | [logging.md](copilot-behavior/logging.md) |
| Resources, templates, subscriptions | [#16](https://github.com/bradygaster/UsingMcpServers/issues/16) | **Not supported**: never lists, reads or subscribes to resources | **Untested** | **Untested** | [Resources/](../src/McpShowcase.Server/Resources/) | [ResourcesTests.cs](../tests/McpShowcase.Tests/ResourcesTests.cs) | [resources.md](copilot-behavior/resources.md) |
| Prompts (slash commands) | [#17](https://github.com/bradygaster/UsingMcpServers/issues/17) | **Not supported**: no `prompts/list` or `prompts/get` | **Untested** | **Untested** | [Prompts/](../src/McpShowcase.Server/Prompts/) | [PromptsTests.cs](../tests/McpShowcase.Tests/PromptsTests.cs) | [prompts.md](copilot-behavior/prompts.md) |
| Completions | [#18](https://github.com/bradygaster/UsingMcpServers/issues/18) | **Not supported**: no `completion/complete` | **Untested** | **Untested** | [Completions/](../src/McpShowcase.Server/Completions/) | [CompletionsTests.cs](../tests/McpShowcase.Tests/CompletionsTests.cs) | [completions.md](copilot-behavior/completions.md) |
| Elicitation (form and URL mode) | [#19](https://github.com/bradygaster/UsingMcpServers/issues/19) | **Partially supported**: declares both modes and retries, but `-p` mode answers `decline` without asking | **Untested** | **Untested** | [Elicitation/](../src/McpShowcase.Server/Elicitation/) | [ElicitationTests.cs](../tests/McpShowcase.Tests/ElicitationTests.cs) | [elicitation.md](copilot-behavior/elicitation.md) |
| Sampling (deprecated) | [#20](https://github.com/bradygaster/UsingMcpServers/issues/20) | **Supported**: answers the MRTR sampling request with its session model, without asking | **Untested** | **Untested** | [Sampling/](../src/McpShowcase.Server/Sampling/) | [SamplingTests.cs](../tests/McpShowcase.Tests/SamplingTests.cs) | [sampling.md](copilot-behavior/sampling.md) |
| Roots (deprecated) and directory parameter | [#21](https://github.com/bradygaster/UsingMcpServers/issues/21) | **Not supported** (roots not declared); the directory-parameter migration works | **Untested** | **Untested** | [Roots/](../src/McpShowcase.Server/Roots/) | [RootsTests.cs](../tests/McpShowcase.Tests/RootsTests.cs) | [roots.md](copilot-behavior/roots.md) |
| Tasks extension | [#22](https://github.com/bradygaster/UsingMcpServers/issues/22) | **Supported**: background `mcp-task` agent polls `tasks/get`, answers `input_required`, reports failures | **Untested** | **Untested** | [Tasks/](../src/McpShowcase.Server/Tasks/) | [TasksTests.cs](../tests/McpShowcase.Tests/TasksTests.cs) | [tasks.md](copilot-behavior/tasks.md) |
| MCP Apps (UI resources) | [#23](https://github.com/bradygaster/UsingMcpServers/issues/23) | **Not supported**: no UI capability; relays the text fallback | **Untested** | **Untested** | [Apps/](../src/McpShowcase.Server/Apps/) | [AppsTests.cs](../tests/McpShowcase.Tests/AppsTests.cs) | [apps.md](copilot-behavior/apps.md) |
| Skills extension | [#24](https://github.com/bradygaster/UsingMcpServers/issues/24) | **Not supported**: never sends `skills/list` | **Untested** | **Supported** (discovery): lists `mcp-showcase-tour` via `skills/list`; loading the skill **Untested** | [Skills/](../src/McpShowcase.Server/Skills/) | [SkillsTests.cs](../tests/McpShowcase.Tests/SkillsTests.cs) | [skills.md](copilot-behavior/skills.md) |
| Events extension (SEP-3415) | [#25](https://github.com/bradygaster/UsingMcpServers/issues/25) | **Untested**: research only; SDK 2.4.0 has no Events API | **Untested** | **Untested** | None (research only) | None (research only) | Findings and replay steps: [events.md](copilot-behavior/events.md) |
| Authorization (OAuth-protected HTTP) | [#26](https://github.com/bradygaster/UsingMcpServers/issues/26) | **Supported**: detects the challenge; a static bearer header works | **Untested** | **Untested** | [Authentication/](../src/McpShowcase.Server/Authentication/) | [AuthenticationTests.cs](../tests/McpShowcase.Tests/AuthenticationTests.cs) | [authorization.md](copilot-behavior/authorization.md) |
| Protocol revisions (`2026-07-28` vs `2025-11-25`) | [#27](https://github.com/bradygaster/UsingMcpServers/issues/27) | **Supported** for stateless `2026-07-28`; a `2025-11-25`-only server is **Untested** | **Untested** | **Untested** (see note 2) | [Program.cs](../src/McpShowcase.Server/Program.cs) | [ProtocolRevisionTests.cs](../tests/McpShowcase.Tests/ProtocolRevisionTests.cs) | [protocol-revisions.md](copilot-behavior/protocol-revisions.md) |
| `server/discover` and version negotiation | [#31](https://github.com/bradygaster/UsingMcpServers/issues/31) | **Supported**: `server/discover` first, then stateless calls | **Untested** | **Untested** (see note 2) | [ShowcaseServerInfo.cs](../src/McpShowcase.Server/ShowcaseServerInfo.cs) | [ProtocolNegotiationTests.cs](../tests/McpShowcase.Tests/ProtocolNegotiationTests.cs) | [server-discover.md](copilot-behavior/server-discover.md) |
| `subscriptions/listen` | [#32](https://github.com/bradygaster/UsingMcpServers/issues/32) | **Partially supported**: opens the stream; re-fetches tools on change, not prompts or resources | **Untested** | **Untested** | [Subscriptions/](../src/McpShowcase.Server/Subscriptions/) | [SubscriptionTests.cs](../tests/McpShowcase.Tests/SubscriptionTests.cs) | [subscriptions.md](copilot-behavior/subscriptions.md) |
| Multi round-trip requests (MRTR) | [#33](https://github.com/bradygaster/UsingMcpServers/issues/33) | **Partially supported**: protocol works with `requestState`; `-p` mode answers `decline` without asking | **Untested** | **Untested** | [Mrtr/](../src/McpShowcase.Server/Mrtr/) | [MrtrTests.cs](../tests/McpShowcase.Tests/MrtrTests.cs) | [mrtr.md](copilot-behavior/mrtr.md) |
| Server-minted handles | [#34](https://github.com/bradygaster/UsingMcpServers/issues/34) | **Supported**: carried the handle in 4 of 4 trials and across a server restart | **Untested** | **Untested** | [Carts/](../src/McpShowcase.Server/Carts/) | [CartTests.cs](../tests/McpShowcase.Tests/CartTests.cs) | [handles.md](copilot-behavior/handles.md) |
| Caching hints (`ttlMs`, `cacheScope`) | [#35](https://github.com/bradygaster/UsingMcpServers/issues/35) | **Not supported**: re-lists tools inside the TTL | **Untested** | **Untested** | [Caching/](../src/McpShowcase.Server/Caching/) | [CachingTests.cs](../tests/McpShowcase.Tests/CachingTests.cs) | [caching.md](copilot-behavior/caching.md) |
| Standard and `x-mcp-header` HTTP headers | [#36](https://github.com/bradygaster/UsingMcpServers/issues/36) | **Supported**: `Mcp-Method`, `Mcp-Name` and `Mcp-Param-Region` sent | **Untested** | **Untested** | [Headers/](../src/McpShowcase.Server/Headers/) | [HeadersTests.cs](../tests/McpShowcase.Tests/HeadersTests.cs) | [http-headers.md](copilot-behavior/http-headers.md) |
| OpenTelemetry `traceparent` in `_meta` | [#37](https://github.com/bradygaster/UsingMcpServers/issues/37) | **Not supported**: no `traceparent` in `_meta` or HTTP headers | **Untested** | **Untested** | [Telemetry/](../src/McpShowcase.Server/Telemetry/) | [TelemetryTests.cs](../tests/McpShowcase.Tests/TelemetryTests.cs) | [otel-tracing.md](copilot-behavior/otel-tracing.md) |
| Rich JSON Schema 2020-12 inputs | [#38](https://github.com/bradygaster/UsingMcpServers/issues/38) | **Supported**, with a discriminator-order caveat | **Untested** | **Untested** | [Schemas/](../src/McpShowcase.Server/Schemas/) | [SchemasTests.cs](../tests/McpShowcase.Tests/SchemasTests.cs) | [rich-schemas.md](copilot-behavior/rich-schemas.md) |
| Filters and per-user identity | [#39](https://github.com/bradygaster/UsingMcpServers/issues/39) | **Supported**: hidden tool absent; filter errors shown verbatim | **Untested** | **Untested** | [Filters/](../src/McpShowcase.Server/Filters/) | [FilterTests.cs](../tests/McpShowcase.Tests/FilterTests.cs) | [filters.md](copilot-behavior/filters.md) |
| Pagination | [#40](https://github.com/bradygaster/UsingMcpServers/issues/40) | **Supported** for `tools/list` cursors; resource paging not exercised | **Untested** | **Untested** | [Pagination/](../src/McpShowcase.Server/Pagination/) | [PaginationTests.cs](../tests/McpShowcase.Tests/PaginationTests.cs) | [pagination.md](copilot-behavior/pagination.md) |
| MCP Registry metadata and distribution | [#41](https://github.com/bradygaster/UsingMcpServers/issues/41) | **Untested**: `server.json` and NuGet tool package prepared and installed locally; publication and registry install are approval-gated | **Untested** | **Untested** | [.mcp/server.json](../src/McpShowcase.Server/.mcp/server.json), [registry.md](registry.md) | [RegistryTests.cs](../tests/McpShowcase.Tests/RegistryTests.cs) | [registry.md](copilot-behavior/registry.md) |

## Notes

1. The Copilot app 1.5.0 loaded `showcase-http` and returned the `echo` result on 2026-12-02
   ([connect-copilot.md](connect-copilot.md#copilot-app-supported-http),
   [getting-started.md](getting-started.md#github-copilot-app)). That proves connectivity only;
   the annotations, content types and error semantics in [tools.md](copilot-behavior/tools.md)
   weren't exercised, so the feature stays **Untested**.
2. The same app session's server log shows the client on revision `2026-07-28`, but no
   request-level capture of `server/discover` or of a `2025-11-25`-only server was recorded, so
   both rows stay **Untested** for the app.
3. **Untested** cells need an interactive session (VS Code, interactive CLI or the app). Each
   linked record has a "Replay steps" section with the exact config and prompt; record results
   with the [evidence template](copilot-behavior/_template.md) and update this matrix.
4. `tests/McpShowcase.Tests/BehaviorMatrixTests.cs` checks that every behavior record has a row,
   no cell is blank, and every local link resolves.
5. The [canvas Matrix tab](canvas.md#matrix) reads this table and the records live. Each record
   needs a `` **Protocol revisions:** `2025-11-25`, `2026-07-28` `` line (one or both revisions)
   after its title, and each cell's first bold word must be one of the four statuses;
   `.github/extensions/mcp-showcase/test/matrix.test.mjs` fails otherwise.
