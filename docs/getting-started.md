# Getting started: clone, run, connect

Covers issue #44. It takes you from a fresh clone to a tool call in a browser MCP client, then
connects real AI clients. Each client section records what was observed, with the client version
and date, or **Untested** with replay steps. Per-feature results are in the
[Copilot behavior records](copilot-behavior/) (the combined matrix is pending #28).

## 1. Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (`dotnet --version` should print `10.x` or later)
- [Aspire CLI](https://aspire.dev) 17 (`aspire --version`)
- Node.js 20+ (the browser client, MCP Inspector, runs through `npx`)
- Optional, for hosted clients: the [devtunnel CLI](public-tunnel.md#prerequisites)

## 2. Clone and run

```bash
git clone https://github.com/bradygaster/UsingMcpServers.git
cd UsingMcpServers
aspire start
```

`aspire start` builds the solution and starts `mcp-server` (the showcase server on
`http://localhost:5200/`) and `inspector` (MCP Inspector). It prints the dashboard URL, which
includes a login token. In a fresh-clone run on 2026-12-01 with packages already in the NuGet
cache, clone to a successful Inspector `echo` (step 3) took about a minute; a cold cache adds the
package restore. Without Aspire, `dotnet run --project src/McpShowcase.Server` starts just
the server.

## 3. Call a tool from the browser client

1. Open the dashboard URL. On the `inspector` row, open the **Client** URL (it carries a proxy
   token; treat it like a password).
2. Select **Connect**, then **Tools** → **List Tools**.
3. Pick `echo`, enter a message and select **Run Tool**. The result echoes your message, and a
   `tools/call echo` span shows up under the dashboard's **Traces**.

Stop everything with `aspire stop`.

## 4. Optional: make the server reachable from hosted clients

Hosted clients (Claude, ChatGPT) can't reach `localhost`. See [public-tunnel.md](public-tunnel.md):

```bash
PublicTunnel__Enabled=true PublicTunnel__AllowAnonymous=true aspire start
```

The tunnel URL is on the `public-mcp-mcp-server-http` resource (`aspire describe`). Anonymous
tunnels are public while they run; stop them when you're done.

## 5. Connect a client

| Client | URL to use | Version and date | Status |
|---|---|---|---|
| Copilot CLI | `http://localhost:5200/`, stdio, or the tunnel URL | 1.0.118, 2026-12-01/02 | **Supported**: HTTP, stdio, workspace `.mcp.json` (trusted folder) and the tunnel URL all called `echo` |
| VS Code Copilot Chat | `.vscode/mcp.json` or `.mcp.json` | Not captured | **Untested** |
| Copilot app | `http://localhost:5200/` | 1.5.0, 2026-12-02 | **Supported**: HTTP entry in `~/.copilot/mcp-config.json` loaded into a running chat; `echo` returned its message |
| Claude (custom connector) | Tunnel URL | Not captured | **Untested** |
| ChatGPT (connectors, developer mode) | Tunnel URL | Not captured | **Untested** |

### GitHub Copilot CLI

Observed with Copilot CLI 1.0.118 on 2026-12-01 (local) and 2026-12-02 (tunnel). Steps and
transcripts are in [connect-copilot.md](connect-copilot.md#copilot-cli) and
[public-tunnel.md](public-tunnel.md#captured-transcript-2026-12-02). Feature-by-feature results:
[behavior records](copilot-behavior/) (matrix pending #28).

### VS Code Copilot Chat

**Untested:** no interactive VS Code session was available to the agent. Replay steps:
[connect-copilot.md](connect-copilot.md#vs-code-copilot-chat-untested). Feature results:
[behavior records](copilot-behavior/) (matrix pending #28).

### GitHub Copilot app

Observed with the Copilot app 1.5.0 on 2026-12-02 (macOS), against the fresh-clone server from
steps 2–3:

1. Add the HTTP entry to `~/.copilot/mcp-config.json` (the app's user MCP config) under
   `mcpServers`:
   ```json
   "showcase-http": { "type": "http", "url": "http://localhost:5200/", "tools": ["*"] }
   ```
2. The app picked up the change in an already-open chat without a restart: the showcase tools
   appeared as `showcase-http-*`.
3. Asking it to call `echo` with `copilot-app` returned `copilot-app`.

The server log identified the client as `github/autopilot 1.5.0` on revision `2026-07-28`. The app
also called `skills/list` and offered the server's `mcp-showcase-tour` skill (see
[skills.md](copilot-behavior/skills.md)). Remove the entry when you're done; it applies to every app
session. Feature results: [behavior records](copilot-behavior/) (matrix pending #28).

### Claude

**Untested:** a custom connector needs a Claude account and its consent flow, which weren't
authorized for this work. To replay:

1. Start the server with an anonymous tunnel (step 4) and copy the tunnel URL.
2. In Claude, add a custom (remote MCP) connector and enter the tunnel URL as its server URL. The
   menu path wasn't verified here; follow Claude's current connector documentation.
3. In a chat with the connector enabled, ask: "Call the echo tool with message 'claude'".
4. Record the result with the [evidence template](copilot-behavior/_template.md).

Feature results: [behavior records](copilot-behavior/) (matrix pending #28).

### ChatGPT

**Untested:** MCP connectors need a ChatGPT account with developer mode, which wasn't authorized
for this work. To replay:

1. Start the server with an anonymous tunnel (step 4) and copy the tunnel URL.
2. In ChatGPT, turn on developer mode and create a connector with the tunnel URL as the MCP server
   URL and no authentication. The menu path wasn't verified here; follow ChatGPT's current
   developer-mode documentation.
3. In a chat with the connector enabled, ask: "Call the echo tool with message 'chatgpt'".
4. Record the result with the [evidence template](copilot-behavior/_template.md).

Feature results: [behavior records](copilot-behavior/) (matrix pending #28).

## 6. Try these prompts

Each exercises one feature. The linked record says what Copilot did.

| Feature | Prompt | Record |
|---|---|---|
| Tools | "Use the showcase `roll_dice` tool to roll 3 dice." | [tools.md](copilot-behavior/tools.md) |
| Prompts | Run the `greeting` or `code_review` prompt from your client's prompt picker (in Copilot, a `/` command). | [prompts.md](copilot-behavior/prompts.md) |
| Resources | "Save a showcase note named 'todo', then read it back as a resource." | [resources.md](copilot-behavior/resources.md) |
| Elicitation | "Register me for the showcase event with `register_attendee`." The server asks for details with a form. | [elicitation.md](copilot-behavior/elicitation.md) |
| Tasks | "Run `generate_report` as a task and tell me when it finishes." | [tasks.md](copilot-behavior/tasks.md) |
| Progress | "Run `long_running_task` and report its progress." | [progress-and-cancellation.md](copilot-behavior/progress-and-cancellation.md) |
