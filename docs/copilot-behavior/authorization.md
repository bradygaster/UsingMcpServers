# Authorization: OAuth-protected HTTP server

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #26. MCP's [authorization spec](https://modelcontextprotocol.io/specification/draft/basic/authorization)
makes an HTTP MCP server an OAuth 2.1 *resource server*. When a request has no valid access token,
the server answers `401` with a `WWW-Authenticate` header pointing at its Protected Resource
Metadata document ([RFC 9728](https://www.rfc-editor.org/rfc/rfc9728)). That document names the
authorization server(s) the client should sign in with. The client then discovers the
authorization server, gets a token and retries with `Authorization: Bearer <token>`.

## Server behavior (MCP C# SDK 2.4.0)

The protected profile is **opt-in**. By default the showcase server stays unauthenticated, so every
other demo works without sign-in. Setting `Authentication:Enabled=true` turns on
`src/McpShowcase.Server/Authentication/ShowcaseAuthentication.cs`, which does the following:

- **JWT bearer validation**: `AddJwtBearer` is the default authenticate scheme. It checks the issuer,
  audience, signature and lifetime against `Authentication:Issuer`, `Authentication:Audience` and
  `Authentication:SigningKey`.
- **MCP challenge**: `AddMcp(o => o.ResourceMetadata = new ProtectedResourceMetadata { ... })` is the
  default challenge scheme. The SDK's `McpAuthenticationHandler` writes the `WWW-Authenticate`
  header and serves the metadata document.
- **Endpoint protection**: `app.MapMcp().RequireAuthorization()`.

The issuer is a **local development issuer** with a symmetric signing key. You don't need a tenant,
an app registration or a running authorization server. `dotnet run -- --mint-dev-token` prints a
one-hour token signed with the configured key. Add `--subject <name>` and `--role <role>` to mint
tokens for other users (see [filters.md](filters.md)). The key is for local use only; don't use this
profile as a production pattern. For a real deployment, point `AddJwtBearer` at your identity
provider's authority and list it in `AuthorizationServers`.

| Behavior | Observed | Test |
|---|---|---|
| No token → `401` with `WWW-Authenticate: Bearer resource_metadata="…/.well-known/oauth-protected-resource/"` | The SDK inserts the well-known segment before the resource path (`/`), as RFC 9728 describes | `AuthenticationTests.UnauthenticatedRequest_Gets401WithResourceMetadataPointer` |
| Metadata names the resource, authorization server and scopes | `resource`, `authorization_servers`, `scopes_supported: ["mcp:tools"]`, `bearer_methods_supported: ["header"]` | `AdvertisedResourceMetadata_NamesIssuerResourceAndScopes` |
| A client with a valid token can list and call tools | `tools/list` includes `echo`, and `tools/call echo` succeeds | `AuthenticatedClient_CanListAndCallTools` |
| A token for the wrong audience or issuer, or signed with another key, is rejected | `401` | `TokenForAnotherAudienceIssuerOrKey_IsRejected` (3 cases) |
| The default profile stays unauthenticated | `200` without a token | `DefaultProfile_StaysUnauthenticated` |

### Running the protected profile

```bash
export Authentication__Enabled=true
export Authentication__Issuer=https://issuer.showcase.local/
export Authentication__Audience=http://127.0.0.1:5399/
export Authentication__SigningKey=local-dev-only-signing-key-0123456789ab   # 32+ bytes, local only
TOKEN=$(dotnet run --project src/McpShowcase.Server -c Release --no-launch-profile -- --mint-dev-token)
ASPNETCORE_URLS=http://127.0.0.1:5399 dotnet run --project src/McpShowcase.Server -c Release --no-launch-profile
```

`Authentication:Audience` must match the URL clients use, because it is published as the metadata
`resource`. Behind a Dev Tunnel, set it to the tunnel URL.

## Copilot surface behavior

| Surface | Version | No token | Static `Authorization` header | Status | Evidence |
|---|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118 | Server marked as needing sign-in; its tools aren't loaded | Tools load and `echo` succeeds | **Supported** (challenge detected; static bearer header works) | Transcripts below, captured 2026-12-01 |
| VS Code Copilot Chat | Not captured | Unknown | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

The CLI's interactive OAuth sign-in flow (browser redirect against a real authorization server) was
**not** exercised. The local development issuer isn't a real authorization server, so it has no
authorization or token endpoints to sign in against.

### Copilot CLI capture: no token

```bash
copilot -p "Call the showcase echo tool with message 'auth probe' and report the raw result." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5399/","tools":["*"]}}}' \
  --allow-all-tools
```

```
 ! MCP servers: 1 need sign-in (showcase), … Open /mcp for details.
The showcase echo tool was not available. Tool search returned: `Found 0 tools.`
```

The server log showed `AuthenticationScheme: McpAuth was challenged.` for each request the CLI sent,
including `server/discover`.

### Copilot CLI capture: static bearer token

```bash
copilot -p "Call the showcase echo tool with message 'auth probe' and report the raw result." \
  --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5399/","headers":{"Authorization":"Bearer '"$TOKEN"'"},"tools":["*"]}}}' \
  --allow-all-tools
```

```
 ● echo (MCP: showcase) · message: "auth probe" auth probe
```

Server log: `"echo" completed. IsError = False.` from client `copilot-cli 1.0.118`.

### Replay steps for untested surfaces

1. Start the protected profile as above. For remote clients, expose it with a Dev Tunnel and set
   `Authentication__Audience` to the tunnel URL.
2. Add the server to VS Code (`.vscode/mcp.json`, `"type": "http"`) or to the Copilot app, first
   without headers. Record how the surface reports the `401` (sign-in prompt, error or silence).
3. Add `"headers": { "Authorization": "Bearer <token>" }` and confirm that `echo` succeeds.
4. To exercise a full interactive sign-in, replace the local issuer with a real authorization
   server (for example an Entra ID or Duende test tenant) and record the redirect and consent
   experience.
