# Roots (deprecated) and the directory-parameter migration

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #21. Roots let a client tell a server which directories it is working in. The
`2026-07-28` specification deprecates roots (SEP-2577) and removes
`notifications/roots/list_changed`. It recommends passing directories through tool parameters,
resource URIs or server configuration instead. MCP C# SDK 2.4.0 marks the roots APIs `[Obsolete]`
with diagnostic `MCP9005`.

## Server behavior (MCP C# SDK 2.4.0)

`Features:Roots` (on by default) registers two read-only tools. Both report only how many files and
folders sit at the top level of a directory, never their names.

| Tool | Where the directory comes from |
|---|---|
| `count_files_in_roots` | The client's roots (deprecated) |
| `count_files_in_directory` | A `directory` tool parameter the model fills in (the recommended migration) |

### `count_files_in_roots`

- If the client didn't declare the `roots` capability, the tool returns `isError: true` and
  suggests `count_files_in_directory`.
- On `2026-07-28`, it throws `InputRequiredException` with `InputRequest.ForRootsList(...)` under
  key `roots`. The client retries with a `ListRootsResult` in `inputResponses`.
- On `2025-11-25`, it calls `McpServer.RequestRootsAsync`, which sends a nested `roots/list`.
- `file://` roots are counted on the server's disk; other schemes are listed and skipped.

### `count_files_in_directory`

Takes an absolute `directory`. Relative paths return `isError: true`. Missing or unreadable
directories are reported in the result.

### Tests

`tests/McpShowcase.Tests/RootsTests.cs` uses a synthetic temporary directory:

| Test | What it proves |
|---|---|
| `Roots_AsksForRootsList` | The MRTR request is `roots/list` |
| `Roots_Retry_CountsEntriesInEachFileRoot` | `file://` roots are counted; other schemes are skipped |
| `Roots_WithoutRootsCapability_ReturnsToolError` | No request is sent to a client without `roots` |
| `Roots_LegacyClient_UsesRootsList` | A `2025-11-25` SDK client's `RootsHandler` is called |
| `Directory_CountsEntriesWithoutAskingTheClient` | The migration tool needs no client capability |
| `Directory_ReportsBadInput` | Relative and missing paths are explained |

## Copilot surface behavior

| Surface | Version | Roots reported | `directory` parameter | Status | Evidence |
|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | None: the CLI doesn't declare `roots`, so `count_files_in_roots` returned its error | Filled in correctly with the working directory (`/private/tmp/ums3`) | Roots: **Not supported**. Directory parameter: **Supported** | Server log below, captured 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown: VS Code may report its workspace folders | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

Servers that need the user's project folder should take it as a tool parameter. With the CLI, roots
give the server nothing.

### Copilot CLI capture

The server ran with default settings. Copilot ran from `/tmp/ums3` and was asked to call both tools,
using the current project folder for the second:

```
MCP request tools/call count_files_in_roots
Server (McpShowcase.Server 0.1.0), Client (copilot-cli 1.0.118) method 'tools/call' request handler called.
audit user=anonymous tool=count_files_in_roots outcome=error
MCP request tools/call count_files_in_directory
audit user=anonymous tool=count_files_in_directory outcome=ok
```

The tools returned:

```
This client doesn't support roots. Try count_files_in_directory with an explicit directory.
/private/tmp/ums3: 7 file(s), 8 folder(s)
```

The counts match `ls -A` in that folder.

### Replay steps for untested surfaces

1. Start the server (`Features:Roots` is on by default). Roots only make sense when the client and
   server share a disk, so run both on the same machine.
2. Open a project folder in the client and ask it to call `count_files_in_roots`. Record whether
   it asks for input, which roots it reports, and whether it shows anything to the user.
3. Ask it to call `count_files_in_directory` for the current project. Record the `directory`
   argument it passes.
