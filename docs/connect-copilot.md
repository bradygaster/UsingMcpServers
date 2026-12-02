# Connecting Copilot to the showcase server

Covers issue #10. The repository ships two ready-made client configurations, and
`tests/McpShowcase.Tests/ClientConfigTests.cs` checks both against the real server.

| File | Format | Read by |
|---|---|---|
| [`.mcp.json`](../.mcp.json) | Portable `mcpServers` format | Copilot CLI (trusted folder). VS Code's docs say its Copilot harness reads this file too. |
| [`.vscode/mcp.json`](../.vscode/mcp.json) | VS Code `servers` format | VS Code. Its [MCP configuration reference](https://code.visualstudio.com/docs/agents/reference/mcp-configuration) calls this the older, local-harness format. |

Each file defines two servers:

| Name | Transport | What you need |
|---|---|---|
| `showcase-http` | Streamable HTTP at `http://localhost:5200/` | Start the server first: `dotnet run --project src/McpShowcase.Server`. |
| `showcase-stdio` | stdio | Nothing. The client starts `dotnet run --project src/McpShowcase.Server --no-launch-profile -v q -- --stdio`. |

The stdio server writes only JSON-RPC to stdout, but a plain `dotnet run` also prints
"Using launch settings from ..." and "Building..." to stdout, which corrupts the stream.
`--no-launch-profile -v q` suppresses both. Run stdio clients from the repository root: the
`.mcp.json` path is relative.

## Copilot CLI

Verified with Copilot CLI 1.0.118, .NET SDK 11.0.100 and MCP C# SDK 2.4.0 on 2026-12-01.

**Workspace config.** In a trusted folder, the CLI loads `.mcp.json` from the repository root. To
trust the folder for one prompt-mode run only:

```bash
dotnet run --project src/McpShowcase.Server &   # only for showcase-http
copilot --trust-folder -p "Call the showcase-http echo tool with message 'auto-load'." \
  --allow-tool showcase-http --deny-tool shell
```

The tool timeline shows `echo (MCP: showcase-http) · message: "auto-load"`. Without
`--trust-folder` (and without saved trust), the CLI did not load the file and reported no
`showcase` servers.

**One-off config.** Pass a snippet directly, for example the stdio entry:

```bash
copilot -p "Call the showcase-stdio echo tool with message 'hello-stdio'." \
  --additional-mcp-config '{"mcpServers":{"showcase-stdio":{"type":"stdio","command":"dotnet","args":["run","--project","src/McpShowcase.Server","--no-launch-profile","-v","q","--","--stdio"],"tools":["*"]}}}' \
  --allow-tool showcase-stdio --deny-tool shell
```

Observed: `echo (MCP: showcase-stdio) · message: "hello-stdio"` returned `hello-stdio`. The
same command with the `showcase-http` entry returned `hello-http`.

**Permanent config.** Copy either entry from `.mcp.json` into the `mcpServers` object in
`~/.copilot/mcp-config.json`, using an absolute `--project` path for stdio, or add it
interactively with `/mcp add`. This path was not separately captured.

In prompt mode (`-p`), MCP tools need `--allow-tool <server>`. Otherwise the call is denied
because nobody can approve it.

## VS Code Copilot Chat: Untested

No interactive VS Code session was available. To replay:

1. Open the repository folder in VS Code with Copilot Chat enabled.
2. For `showcase-http`, run `dotnet run --project src/McpShowcase.Server` first.
3. Start the server from the MCP view, or from the CodeLens in `.vscode/mcp.json` (or
   `.mcp.json`).
4. In Agent mode, ask: "Call the showcase echo tool with message 'vscode'".
5. Record the result with the [evidence template](copilot-behavior/_template.md).

## Copilot app: Supported (HTTP)

Verified with the Copilot app 1.5.0 on 2026-12-02: adding the `showcase-http` entry to
`~/.copilot/mcp-config.json` loaded the server into an open chat without a restart, and `echo`
returned its message. Steps and log details: [getting-started.md](getting-started.md#github-copilot-app).
The `showcase-stdio` entry is **Untested** in the app.

Once it's connected, open the MCP Showcase canvas from a session in this repository to watch what
Copilot and the server do for each feature, or take its guided tour: [canvas.md](canvas.md).

## Automated smoke checks

These need no cloud credentials and no Copilot client:

```bash
dotnet test --project tests/McpShowcase.Tests --filter-class "McpShowcase.Tests.ClientConfigTests"
```

They check that both files declare the expected servers, that the HTTP URL matches the server's
launch profile and endpoint path, and that the stdio server answers `tools/list` and `echo` over a
clean stdout. The stdio test runs the already-built server DLL rather than `dotnet run`, so it
doesn't rebuild during tests. These SDK-client checks prove protocol behavior only, not how
any Copilot surface behaves.
