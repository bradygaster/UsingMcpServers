# MCP Registry distribution: Copilot behavior

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Issue: [#41](https://github.com/bradygaster/UsingMcpServers/issues/41). Preparation, commands and
local validation: [registry.md](../registry.md).

## Summary

| Item | Result (2026-12-02) |
|---|---|
| Registry metadata | `server.json` validated against schema `2025-12-11` (CI `registry` job) |
| Package | NuGet .NET tool `BradyGaster.McpShowcase` 0.1.0, packed and installed from a local feed |
| Local launch | Installed `mcp-showcase --stdio` and `dnx ... --source <local feed> -- --stdio` both answered `initialize` and `echo` (SDK client test and raw JSON-RPC smoke) |
| Publication | **Not done.** NuGet push, `mcp-publisher login` and `publish` are approval-gated |
| Copilot surfaces | **Untested** on all three: the server isn't in any registry yet |

The local install proves the package and its `server.json` launch arguments work with an MCP client.
It says nothing about how a Copilot surface discovers or installs registry servers.

## Copilot surface behavior

| Surface | Version | Discovers registry entry? | Installs and launches? | Status | Evidence |
|---|---|---|---|---|---|
| VS Code Copilot Chat | Not captured | Unknown | Unknown | **Untested** | Not published; no interactive VS Code session. |
| Copilot CLI | Not captured | Unknown | Unknown | **Untested** | Not published. Being in the official registry doesn't imply `/mcp search` indexing. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | Not published; no interactive session. |

### Replay steps (after publication is approved and done)

1. Complete the approval-gated steps in [registry.md](../registry.md#approval-gated-follow-up-untested)
   and confirm the listing with the `curl` query there.
2. In each surface, record the client version, then search its MCP registry or server browser for
   `io.github.bradygaster/mcp-showcase` (or "MCP C# SDK showcase").
3. Install it from the registry entry. Capture the generated config: expect `dnx` with
   `BradyGaster.McpShowcase@0.1.0` and the `--stdio` argument.
4. Ask the agent to call the `echo` tool with message `registry`. Capture the transcript and the
   negotiated protocol revision (server log on stderr).
5. Record the result with the [evidence template](_template.md) and update
   [behavior-matrix.md](../behavior-matrix.md).
