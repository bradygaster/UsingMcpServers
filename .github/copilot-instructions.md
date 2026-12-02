# Copilot instructions

This repo has two .NET 10 samples on the MCP C# SDK (`ModelContextProtocol` 2.4.0, central
versions in `Directory.Packages.props`):

- `src/McpShowcase.Server`: the MCP showcase, protocol revision `2026-07-28`. Primary focus.
- `TranslationAgent` + `TranslationTools`: the small "hello MCP" sample.

## Layout and registration

- One folder per MCP feature in `src/McpShowcase.Server` (`Tools/`, `Tasks/`, `Apps/`, ...), each
  with one `IShowcaseFeature` class. `AddShowcaseFeatures` discovers them; don't edit
  `Program.cs` to add a feature. Details: [docs/showcase-layout.md](../docs/showcase-layout.md).
- Feature flags: `Features:<Name>=false` disables a feature.
- `src/McpShowcase.AppHost` (Aspire) runs the server with the MCP Inspector.
- `.github/extensions/mcp-showcase` is a Copilot app canvas extension (Node, not in the solution).
  See [docs/canvas.md](../docs/canvas.md).

## Build and test

```bash
dotnet build TranslationAgent.sln -c Release
dotnet test --solution TranslationAgent.sln -c Release --no-build
node --test .github/extensions/mcp-showcase/test/*.test.mjs
```

- Feature tests go in `tests/McpShowcase.Tests/<Feature>Tests.cs` and use
  `ShowcaseServer.StartAsync()` (in-memory server) with a real `McpClient`, or `RawToolCall` for
  raw JSON-RPC.
- Tests prove protocol behavior only. They never prove what Copilot does.

## Sources of truth

- MCP spec: the official versioned specification (`2026-07-28`, legacy `2025-11-25`).
- SDK: the pinned `ModelContextProtocol` 2.4.0 APIs. A missing SDK or client capability is a
  documented limitation; don't hand-roll the protocol or invent an API.
- Copilot behavior: one record per feature in `docs/copilot-behavior/<feature>.md`, written from
  [`_template.md`](../docs/copilot-behavior/_template.md), with client version and date or
  **Untested** with replay steps. Summarize records in
  [docs/behavior-matrix.md](../docs/behavior-matrix.md); `BehaviorMatrixTests` requires a row per
  record.

## Shared files

Coordinate changes to `Program.cs`, `TranslationAgent.sln`, `Directory.Packages.props`,
`Directory.Build.props` and the AppHost rather than editing them in parallel with other work.

## Node tooling

Before any local `npm`/`npx` command, run
`npm config set registry "https://packagefeedproxy.microsoft.io/npm/"` and check
`npm config get registry`. This is for local development only; never add it to GitHub Actions.

## Boundaries

Use synthetic data and never commit secrets. Don't publish packages or registry entries, push,
open PRs, spend provider credits or provision Azure resources without separate user
authorization.
