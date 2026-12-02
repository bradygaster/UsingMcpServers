# MCP Registry metadata and distribution

Issue: [#41](https://github.com/bradygaster/UsingMcpServers/issues/41). Prepared 2026-12-02.

This page covers **preparation only**. Nothing has been published to the MCP Registry, NuGet or any
other host, and no namespace login has been done. Every live step below is approval-gated.

Being listed in the official registry is a separate fact from appearing in any particular Copilot
registry or in `/mcp search`. Nothing here promises either.

## What was prepared

| Item | Value |
|---|---|
| Registry metadata | [`src/McpShowcase.Server/.mcp/server.json`](../src/McpShowcase.Server/.mcp/server.json) |
| Schema | `https://static.modelcontextprotocol.io/schemas/2025-12-11/server.schema.json` (latest released schema; [changelog](https://github.com/modelcontextprotocol/registry/blob/main/docs/reference/server-json/CHANGELOG.md), registry release `v1.8.21`) |
| Server name | `io.github.bradygaster/mcp-showcase` (GitHub namespace) |
| Package type | `registryType: "nuget"`, `registryBaseUrl: "https://api.nuget.org/v3/index.json"`, `runtimeHint: "dnx"`, `transport: stdio`, package argument `--stdio` |
| Package | .NET tool `BradyGaster.McpShowcase` 0.1.0 (`PackAsTool`, `PackageType` `McpServer`, command `mcp-showcase`) |
| Ownership proof | `<!-- mcp-name: io.github.bradygaster/mcp-showcase -->` in the package README ([`src/McpShowcase.Server/README.md`](../src/McpShowcase.Server/README.md)) |

### Why NuGet

The official registry's [requirements](https://github.com/modelcontextprotocol/registry/blob/main/docs/reference/server-json/official-registry-requirements.md)
accept NuGet packages from `https://api.nuget.org/v3/index.json` only, and the
[package types guide](https://github.com/modelcontextprotocol/registry/blob/main/docs/modelcontextprotocol-io/package-types.mdx)
verifies NuGet ownership through `mcp-name:` in the package README. A .NET tool package builds with
`dotnet pack`, and installs and runs from a local feed, so the whole path can be proven without
publishing. OCI and MCPB also qualify but need a container runtime or a GitHub release asset.

No `remotes` entry is declared: there is no hosted URL for this server, and none is invented.

### Validation

- **Schema:** CI's `registry` job runs `check-jsonschema` against the `$schema` URL in `server.json`.
  The schema doesn't enumerate `registryType` or restrict base URLs, so
  [`RegistryTests`](../tests/McpShowcase.Tests/RegistryTests.cs) also checks the official-registry
  rules: NuGet type and base URL, `--stdio` argument, package ID and version matching the `.csproj`
  and `ShowcaseServerInfo.Version`, and the README `mcp-name` token.
- **Local install:** the same job packs the tool, installs it from a local feed, and
  `RegistryTests.InstalledTool_ServesOverStdio` connects the SDK's `StdioClientTransport` to the
  installed `mcp-showcase --stdio` from an unrelated working directory, lists tools and calls `echo`.

Run the same checks locally:

```bash
python3 -m venv /tmp/cj && /tmp/cj/bin/pip install check-jsonschema
/tmp/cj/bin/check-jsonschema \
  --schemafile https://static.modelcontextprotocol.io/schemas/2025-12-11/server.schema.json \
  src/McpShowcase.Server/.mcp/server.json

dotnet build TranslationAgent.sln -c Release
dotnet pack src/McpShowcase.Server -c Release --no-build -o /tmp/mcpnuget
dotnet tool install BradyGaster.McpShowcase --version 0.1.0 --tool-path /tmp/mcptool --add-source /tmp/mcpnuget
MCP_SHOWCASE_TOOL_COMMAND=/tmp/mcptool/mcp-showcase \
  dotnet test --project tests/McpShowcase.Tests -c Release --no-build --filter-class McpShowcase.Tests.RegistryTests

# Run it the way a registry client would (runtimeHint dnx), from the local feed:
dnx BradyGaster.McpShowcase@0.1.0 --source /tmp/mcpnuget --yes -- --stdio
```

Local MCP client config for the locally installed tool:

```json
{ "mcpServers": { "showcase-tool": { "type": "stdio", "command": "/tmp/mcptool/mcp-showcase", "args": ["--stdio"], "tools": ["*"] } } }
```

### Limitations found

- When launched as a tool, the working directory is the caller's, not the package's. The stdio host
  now uses `AppContext.BaseDirectory` as its content root so `appsettings.json` still loads; without
  that, feature defaults apply and the large catalog (off in `appsettings.json`) turns on.
- On macOS, the first uncached `dnx` run prints `Skipping NuGet package signature verification.` to
  **stdout** before the server starts (observed with .NET SDK 10.0.301 from a local, unsigned feed). A
  strict stdio client could reject that line. Later cached runs are clean. This is .NET SDK behavior,
  not server output.
- The repository has no license file, so the package declares no license. Choose one before publishing.

## Approval-gated follow-up (Untested)

Each step needs separate authorization. None has been run.

1. **Publish the NuGet package** (needs a nuget.org account and API key for the `BradyGaster` prefix):

   ```bash
   dotnet pack src/McpShowcase.Server -c Release -o artifacts
   dotnet nuget push artifacts/BradyGaster.McpShowcase.0.1.0.nupkg \
     --source https://api.nuget.org/v3/index.json --api-key <NUGET_API_KEY>
   ```

   Wait for nuget.org to finish validation and indexing before the next step.
2. **Install the publisher CLI** (from [registry releases](https://github.com/modelcontextprotocol/registry/releases)),
   for example on macOS arm64:

   ```bash
   curl -L "https://github.com/modelcontextprotocol/registry/releases/latest/download/mcp-publisher_darwin_arm64.tar.gz" | tar xz mcp-publisher
   ```
3. **Pre-check against the live registry** (sends `server.json` to the registry's `/validate`
   endpoint; also checks that the NuGet package exists and carries the `mcp-name` token):

   ```bash
   ./mcp-publisher validate src/McpShowcase.Server/.mcp/server.json
   ```
4. **Namespace login** (interactive GitHub device flow for `io.github.bradygaster/*`):

   ```bash
   ./mcp-publisher login github
   ```
5. **Publish:**

   ```bash
   ./mcp-publisher publish src/McpShowcase.Server/.mcp/server.json
   ```
6. **Verify the listing:**

   ```bash
   curl "https://registry.modelcontextprotocol.io/v0.1/servers?search=io.github.bradygaster/mcp-showcase"
   ```
7. **Live install from the registry:** add the server from each Copilot surface's registry or MCP
   browser and record the result in [copilot-behavior/registry.md](copilot-behavior/registry.md).

For a later release, bump `<Version>` in the `.csproj`, both `version` fields in `server.json` and
`ShowcaseServerInfo.Version` together; `RegistryTests` fails if they drift.
