# Prompts and prompt arguments

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #17. Demo code is in `src/McpShowcase.Server/Prompts/` and `src/McpShowcase.Server/Resources/`; tests are in `tests/McpShowcase.Tests/PromptsTests.cs`.

## What the server exposes (MCP C# SDK 2.4.0)

| Prompt | Demonstrates | SDK API |
|---|---|---|
| `greeting` | A simple prompt with a required `name` argument | `[McpServerPrompt(Name, Title)]` |
| `code_review` | One required argument (`code`), optional arguments (`language`, `focus`) and a default value for `focus` | `[McpServerPrompt]`, parameter descriptions and C# optional parameters |
| `explain_server` | An optional `audience` argument and a user/assistant/user message sequence whose first message embeds `showcase://about` | `IEnumerable<PromptMessage>`, `Role`, `EmbeddedResourceBlock` |

`PromptsTests` checks prompt discovery and argument requiredness, rendering with supplied/default arguments, rejection of a missing required argument, message ordering and the embedded resource URI.

## Copilot surface behavior

| Surface | Version | Status | Summary |
|---|---|---|---|
| Copilot CLI (`-p` mode) | 1.0.118 | **Not supported** | The CLI did not request `prompts/list` or `prompts/get` in either probe, including when asked to list prompts and when given `/showcase.greeting Ada`. |
| Interactive Copilot CLI | Not captured | **Untested** | Interactive prompt discovery and slash-command exposure were not tested. |
| VS Code Copilot Chat | Not captured | **Untested** | Needs an interactive VS Code session. |
| Copilot app | Not captured | **Untested** | Needs an interactive app session. |

### Copilot CLI 1.0.118 evidence (2026-12-01)

Two `-p` runs were tested: one asked the client to list the server's MCP prompts; the other invoked `/showcase.greeting Ada`. Across the runs, the server logged four `server/discover` requests and six `tools/list` requests, but no `prompts/list` or `prompts/get` request. The server advertises the prompts capability, so this observation is about the CLI's `-p` behavior, not server registration.

The interactive CLI, VS Code and Copilot app remain untested; do not infer their prompt behavior from these non-interactive runs.

### Replay steps

1. Start the server: `Logging__LogLevel__ModelContextProtocol=Trace dotnet run --project src/McpShowcase.Server`
2. Run each probe with the CLI connected to the server:

   ```sh
   copilot -p "List the MCP prompts exposed by showcase." --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5200/","tools":["*"]}}}'
   copilot -p "/showcase.greeting Ada" --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5200/","tools":["*"]}}}'
   ```

   Check the trace for `prompts/list` and `prompts/get`.
3. Repeat in an interactive CLI session and record whether prompts appear as slash commands and whether selecting one sends `prompts/get`.
4. For VS Code or the Copilot app, add `http://localhost:5200/` as an HTTP MCP server, inspect prompt discovery and invocation, and record the client version and observed messages.
