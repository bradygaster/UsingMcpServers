# Showcase layout and conventions

`src/McpShowcase.Server` is the MCP showcase server. The original translation demo
(`TranslationAgent` + `TranslationTools`) stays in the repo as the "hello MCP" sample.

## Running

| Mode | Command |
|---|---|
| Streamable HTTP | `dotnet run --project src/McpShowcase.Server` (listens on `http://localhost:5200/`) |
| stdio | `dotnet run --project src/McpShowcase.Server --no-launch-profile -v q -- --stdio` (protocol on stdout, logs on stderr; the flags keep `dotnet run`'s own messages off stdout) |

To connect Copilot, see [connect-copilot.md](connect-copilot.md).

HTTP uses `HttpServerSessionMode.StatefulForInitializeClients`: `2026-07-28` clients are served
statelessly, while older `initialize`-era clients still get a session.

### With Aspire (dashboard and a browser MCP client)

`src/McpShowcase.AppHost` runs the server alongside the
[MCP Inspector](https://github.com/modelcontextprotocol/inspector), with telemetry in the Aspire
dashboard. Prerequisites: the .NET 10 SDK, the [Aspire CLI](https://aspire.dev) 17, and Node.js
(the Inspector is started with `npx`).

```bash
aspire run    # from the repo root; aspire.config.json points at the AppHost
```

| Resource | What it is |
|---|---|
| `mcp-server` | `McpShowcase.Server` over Streamable HTTP. Its `/health` check gates the Inspector. |
| `inspector` | MCP Inspector, preconfigured with the server's URL (`http://localhost:5200/`). |

Open the `inspector` resource's **Client** URL from the dashboard. It carries a proxy auth
token Aspire generates; treat it like a password. Select **Connect**, then **Tools** →
**List Tools**, pick a tool and **Run Tool**:

![MCP Inspector connected to McpShowcase.Server through Aspire](copilot-behavior/images/aspire-inspector.png)

Each call shows up in the dashboard's **Traces** as a `tools/call <tool>` span under
`mcp-server`.

Notes:

- The Inspector comes from the Community Toolkit integration documented on aspire.dev
  (`CommunityToolkit.Aspire.Hosting.McpInspector`). The AppHost pins Inspector `1.0.6`: the
  integration's default (`0.17.2`) crashes its proxy when a stream ends ("Controller is already
  closed").
- The default `https` launch profile serves the dashboard over HTTPS (needs the .NET dev
  certificate). The `http` profile sets `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true`.
- `src/McpShowcase.ServiceDefaults` adds Aspire's OpenTelemetry, health-check
  (`/health`, `/alive`, Development only) and service-discovery defaults to the server. Running the
  server without Aspire is unchanged.
- Hosted AI clients can reach the server through an opt-in, off-by-default Dev Tunnel
  (`PublicTunnel:Enabled`). See [public-tunnel.md](public-tunnel.md) for the switch and security model.
- The `TranslationAgent` sample isn't in the AppHost; it needs Azure AI configuration.
- `.github/extensions/mcp-showcase` is a Copilot app canvas extension for exploring the showcase's
  features. It's Node, not part of the .NET solution. See [canvas.md](canvas.md).
- `tests/McpShowcase.AppHost.Tests` starts the AppHost (without the Inspector) and checks that
  `server/discover` answers.

## Feature modules (the registration seam)

Each MCP feature lives in its own folder (`Tools/`, `Resources/`, `Prompts/`, and later
`Elicitation/`, `Tasks/`, `Apps/`, ...). A folder contains one class implementing
`IShowcaseFeature`:

```csharp
public sealed class ToolsFeature : IShowcaseFeature
{
    public string Name => "Tools";
    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithTools<EchoTool>();
}
```

`AddShowcaseFeatures(configuration)` discovers every `IShowcaseFeature` in the assembly and
calls `Configure` for each enabled one. To add a feature, add a folder and a feature class;
`Program.cs` does not change.

## Feature flags

Every feature is on by default. Disable one with `Features:<Name>=false` in `appsettings.json`,
an environment variable (`Features__Prompts=false`) or a command-line argument
(`--Features:Prompts=false`). Disabled features disappear from the capabilities in the
`server/discover` result.

## Tests

`tests/McpShowcase.Tests` holds two fixtures that connect a real `McpClient`:

- `ShowcaseServer.StartAsync(settings...)` hosts `McpShowcase.Server` in memory with
  `WebApplicationFactory<Program>` over Streamable HTTP. Pass configuration overrides such as
  `("Features:Prompts", "false")`.
- `TranslationToolsServer.StartAsync()` hosts the translation tools over in-process pipes,
  using the same `WithToolsFromAssembly` registration as `TranslationTools/Program.cs`.

Put feature tests there, one file per feature (`<Feature>Tests.cs`). `FeatureFlagTests` checks
that disabled features reduce the advertised capabilities, and `TranslationToolTests` covers the
hello-MCP tools.

Run all tests with `dotnet test --solution TranslationAgent.sln`.

## Copilot behavior records

Each feature gets one record at `docs/copilot-behavior/<feature>.md` (lowercase, hyphenated,
for example `events.md`, `elicitation.md`). It describes what Copilot does with the feature,
on which surface, and when it was last checked.
