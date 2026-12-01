# Showcase layout and conventions

`src/McpShowcase.Server` is the MCP showcase server. The original translation demo
(`TranslationAgent` + `TranslationTools`) stays in the repo as the "hello MCP" sample.

## Running

| Mode | Command |
|---|---|
| Streamable HTTP | `dotnet run --project src/McpShowcase.Server` (listens on `http://localhost:5200/`) |
| stdio | `dotnet run --project src/McpShowcase.Server -- --stdio` (protocol on stdout, logs on stderr) |

HTTP uses `HttpServerSessionMode.StatefulForInitializeClients`: `2026-07-28` clients are served
statelessly, while older `initialize`-era clients still get a session.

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
