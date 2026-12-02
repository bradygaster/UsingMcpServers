# Public ingress with Dev Tunnels

Covers issue #43. Hosted clients such as ChatGPT, Claude and remote Copilot surfaces can't reach
`localhost`. The AppHost can expose the server through a [Dev Tunnel](https://aspire.dev) using
`Aspire.Hosting.DevTunnels`. **The tunnel is off by default. Without the switch, nothing is
exposed publicly.**

## Prerequisites

- The [devtunnel CLI](https://learn.microsoft.com/azure/developer/dev-tunnels/get-started#install),
  for example `brew install --cask devtunnel` on macOS.
- A one-time login: `devtunnel user login -g` (GitHub) or `devtunnel user login` (Microsoft account).
- Everything in [showcase-layout.md](showcase-layout.md#with-aspire-dashboard-and-a-browser-mcp-client).

## The switch

| Setting | Default | Effect |
|---|---|---|
| `PublicTunnel:Enabled` | `false` | Adds the `public-mcp` tunnel resource, forwarding `mcp-server`. |
| `PublicTunnel:AllowAnonymous` | `false` | Lets callers without a tunnel login connect. Only has an effect when the tunnel is enabled. |

Set them as environment variables or AppHost arguments:

```bash
# Owner-only tunnel: only your devtunnel login can connect
PublicTunnel__Enabled=true aspire start

# Public tunnel for hosted AI clients (explicit opt-in)
PublicTunnel__Enabled=true PublicTunnel__AllowAnonymous=true aspire start
# or: aspire start -- --PublicTunnel:Enabled=true --PublicTunnel:AllowAnonymous=true
```

The public URL appears on the `public-mcp-mcp-server-http` resource in the dashboard and in
`aspire describe`. Use it as the MCP endpoint; the server maps MCP at `/`.

## Security model

- **Off by default.** `tests/McpShowcase.AppHost.Tests/PublicTunnelTests.cs` checks that the
  default model declares no tunnel, and that anonymous access is set only when requested.
- **Owner-only unless you opt in.** Without `AllowAnonymous`, the Dev Tunnels relay rejects
  callers that aren't logged in as the tunnel owner. Hosted AI clients can't log in, so they need
  anonymous access.
- **Anonymous means anyone with the URL.** The default showcase tools touch only synthetic,
  in-memory or local SQLite data. They have no destructive side effects on real systems. Still,
  treat the URL as public while the tunnel runs.
- **For anything beyond quick experiments**, enable the server's OAuth path
  ([authorization.md](copilot-behavior/authorization.md)). Then the MCP endpoint itself demands a
  token even when the tunnel is anonymous.
- **No tunnel IDs or tokens are committed.** Aspire creates the tunnel at run time under your
  login. Tunnels expire after 30 days unhosted. To delete one sooner, run `devtunnel list`, then
  `devtunnel delete <id> -f`.

## Captured transcript (2026-12-02)

devtunnel CLI 1.0.2115, Aspire 17.0.0, with `PublicTunnel__Enabled=true PublicTunnel__AllowAnonymous=true`:

```
$ aspire wait public-mcp
✅ Resource 'public-mcp' is healthy. (5.6s)

$ aspire describe
public-mcp-mcp-server-http  Running  https://<tunnel-id>-5200.usw2.devtunnels.ms

$ curl -X POST https://<tunnel-id>-5200.usw2.devtunnels.ms/ \
    -H 'content-type: application/json' -H 'accept: application/json, text/event-stream' \
    -H 'MCP-Protocol-Version: 2026-07-28' -H 'Mcp-Method: server/discover' \
    -d '{"jsonrpc":"2.0","id":1,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}'
HTTP/2 200
data: {"result":{"supportedVersions":["2026-07-28"],...,"_meta":{"io.modelcontextprotocol/serverInfo":{"name":"McpShowcase.Server","title":"MCP C# SDK showcase","version":"0.1.0"}}},...}
```

The request had no credentials and went through the public Dev Tunnels relay. Copilot CLI 1.0.118
also called `echo` through the same URL:

```
$ copilot -p "Call the showcase-tunnel echo tool with message 'via-tunnel'..." \
    --additional-mcp-config '{"mcpServers":{"showcase-tunnel":{"type":"http","url":"https://<tunnel-id>-5200.usw2.devtunnels.ms/","tools":["*"]}}}' \
    --allow-tool showcase-tunnel
● echo (MCP: showcase-tunnel) · message: "via-tunnel" via-tunnel
```

With only `PublicTunnel__Enabled=true` (owner-only), the same anonymous `curl` returned **401**.

Hosted ChatGPT and Claude connectors were not exercised here: **Untested**. Issue #44 covers them.
