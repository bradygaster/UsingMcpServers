# MCP C# SDK showcase server

A sample MCP server built on the MCP C# SDK (`ModelContextProtocol` 2.4.0). It implements one
sample per MCP feature for protocol revision `2026-07-28`: tools, resources, prompts, tasks,
elicitation, sampling, roots, MCP Apps, skills and more. All data is synthetic.

Source, docs and Copilot behavior records: https://github.com/bradygaster/UsingMcpServers

## Run over stdio

With the .NET 10 SDK:

```bash
dnx BradyGaster.McpShowcase --yes -- --stdio
```

Or install it as a tool and run `mcp-showcase --stdio`.

<!-- mcp-name: io.github.bradygaster/mcp-showcase -->
