# Using MCP servers with C# and .NET

Two samples built on the [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk)
(`ModelContextProtocol` 2.4.0) and .NET 10:

- **MCP showcase** (`src/McpShowcase.Server`): one server that implements every MCP feature the
  SDK supports, protocol revision `2026-07-28`, plus records of what Copilot actually does with
  each one. Start here.
- **Translation sample** (`TranslationAgent` + `TranslationTools`): a small "hello MCP" pair. A
  console chat agent on Azure OpenAI calls three text tools over Streamable HTTP.

Results: the [Copilot × MCP behavior matrix](docs/behavior-matrix.md).

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (`global.json` pins `10.0.100` and rolls forward)
- For the showcase with Aspire: the [Aspire CLI](https://aspire.dev) 17 and Node.js 20+
- For the translation sample: an Azure OpenAI deployment you can reach with `DefaultAzureCredential`

Build and test everything:

```bash
dotnet build TranslationAgent.sln
dotnet test --solution TranslationAgent.sln
```

## Repository layout

```
src/McpShowcase.Server/          MCP showcase server: one folder per feature (Tools/, Tasks/, Apps/, ...)
src/McpShowcase.AppHost/         Aspire AppHost: server + MCP Inspector + dashboard
src/McpShowcase.ServiceDefaults/ OpenTelemetry, health checks, service discovery
tests/McpShowcase.Tests/         Feature tests against an in-memory server, plus translation tool tests
tests/McpShowcase.AppHost.Tests/ Starts the AppHost and calls server/discover
tests/TranslationAgent.Tests/    Translation agent tests
TranslationTools/                Translation MCP server (Streamable HTTP, http://localhost:5106/)
TranslationAgent/                Console chat agent that calls TranslationTools
.github/extensions/mcp-showcase/ Copilot app canvas for exploring the showcase (Node)
docs/                            Getting started, Copilot setup, behavior records and matrix
```

Conventions for adding a feature are in [docs/showcase-layout.md](docs/showcase-layout.md).

## Try the MCP showcase in 10 minutes

You need the .NET 10 SDK, the [Aspire CLI](https://aspire.dev) 17 and Node.js 20+.

```bash
git clone https://github.com/bradygaster/UsingMcpServers.git
cd UsingMcpServers
aspire start
```

1. Open the dashboard URL that `aspire start` prints.
2. On the `inspector` row, open the **Client** URL.
3. Select **Connect**, then **Tools** → **List Tools**, pick `echo`, enter a message and select
   **Run Tool**.
4. When you're done, run `aspire stop`.

Next, connect Copilot, Claude or ChatGPT and try a prompt per feature:
[docs/getting-started.md](docs/getting-started.md).

## Connect Copilot to the MCP showcase server

`src/McpShowcase.Server` ships with ready-made client configs: [`.mcp.json`](.mcp.json) and
[`.vscode/mcp.json`](.vscode/mcp.json). Each has an HTTP entry and a stdio entry. See
[docs/connect-copilot.md](docs/connect-copilot.md) for setup steps.

| Client | Version verified | Status |
|---|---|---|
| Copilot CLI | 1.0.118 (2026-12-01) | Verified: HTTP, stdio, and workspace `.mcp.json` in a trusted folder |
| VS Code Copilot Chat | n/a | Untested (replay steps in the doc) |
| Copilot app | 1.5.0 (2026-12-02) | Verified: HTTP entry in `~/.copilot/mcp-config.json`, `echo` called |

How each Copilot surface handles each MCP feature, with versions, dates, code, tests and
evidence: [docs/behavior-matrix.md](docs/behavior-matrix.md).

In the Copilot app, the MCP Showcase canvas puts the matrix, Copilot's own MCP events, the server's
wire trace, a live MCP client, MCP Apps and a guided tour in one side panel:
[docs/canvas.md](docs/canvas.md).

The server also packs as a .NET tool with MCP Registry metadata (`server.json`). It isn't published
yet; local install steps and the approval-gated publish commands are in
[docs/registry.md](docs/registry.md).

## Run the translation sample

`TranslationTools` registers its tools with `WithToolsFromAssembly()` and serves them with
`WithHttpTransport()` / `MapMcp()`. `TranslationAgent` connects with `HttpClientTransport` in
Streamable HTTP mode and lets the model call the tools through `Microsoft.Extensions.AI`
function invocation.

```mermaid
graph LR
    U[User] --> A[TranslationAgent console]
    A --> O[Azure OpenAI]
    A -- Streamable HTTP --> T[TranslationTools]
    T --> L[LeetSpeakTool]
    T --> C[CodeSpeakTool]
    T --> R[ReverseTool]
```

1. Provision Azure OpenAI with a model deployment. The
   [`provision-openai` prompt](.github/prompts/provision-openai.prompt.md) asks Copilot to do it
   with managed identity and no keys.
2. Set the agent's user secrets:
   ```bash
   dotnet user-secrets --project TranslationAgent set AZURE_OPENAI_ENDPOINT https://<resource>.openai.azure.com/
   dotnet user-secrets --project TranslationAgent set MODEL_NAME <deployment-name>
   ```
3. Start the tools: `dotnet run --project TranslationTools`.
4. In another terminal, start the agent: `dotnet run --project TranslationAgent`, then ask it to
   translate some text.

The agent reads the server URL from `McpServer:Endpoint` in `TranslationAgent/appsettings.json`.
