# Skills extension

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #24. The Skills extension ([SEP-2640](https://github.com/modelcontextprotocol/ext-skills),
extension id `io.modelcontextprotocol/skills`, spec status Beta) lets a server publish
[Agent Skills](https://agentskills.io/). Each skill file is an ordinary resource. The extension adds
`skills/list` and `skills/get`, which return each skill's frontmatter and a manifest of its files
with SHA-256 digests and sizes, so a host can verify what it loads.

## Server behavior (MCP C# SDK 2.4.0)

The feature lives in `src/McpShowcase.Server/Skills/` and uses the experimental
`ModelContextProtocol.Extensions.Skills` package (diagnostic `MCPEXP005` is suppressed).

```csharp
mcp.WithSkillsFromSubdirectories(Path.Combine(AppContext.BaseDirectory, "Skills", "content"));
```

`Skills/content/mcp-showcase-tour/` is copied to the build output and contains:

| File | Resource URI |
|---|---|
| `SKILL.md` (frontmatter `name: mcp-showcase-tour`) | `skill://mcp-showcase-tour/SKILL.md` |
| `references/feature-map.md` (one demo tool per feature, with arguments) | `skill://mcp-showcase-tour/references/feature-map.md` |

The SDK reads the frontmatter, computes digests from the bytes it serves, registers both files as
resources, and advertises `capabilities.extensions["io.modelcontextprotocol/skills"]`. Add
another skill by adding another subdirectory with a `SKILL.md`. Turn the feature off with
`Features__Skills=false`.

`SkillsTests` uses the SDK's client extensions:

- `ServerCapabilities.SupportsSkills()` is true, and false when the feature is off.
- `ListSkillsAsync()` returns one skill with its name, description and a two-file manifest.
- `GetSkillAsync(uri)` returns the same entry. An unknown URI is rejected.
- `ReadSkillResourceAsync(skill, uri)` reads both files and verifies them against the manifest.
  An entry with a wrong digest throws `InvalidDataException`.
- Both files are listed by `resources/list`.

## Copilot surface behavior

| Surface | Version | Behavior | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | The CLI's MCP client never sends `skills/list`, `skills/get` or `resources/read` for skill files. The server's skill doesn't appear among the agent's skills | **Not supported** | Captures below, 2026-12-01 |
| Copilot CLI (interactive) | Not captured | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | 1.5.0 (client `github/autopilot 1.5.0`), `2026-07-28` | Sends `skills/list` and lists the server's `mcp-showcase-tour` skill among the agent's available skills (as `mcp:showcase-http:mcp-showcase-tour`). Re-sent `skills/list` many times (41 requests during the capture). Loading the skill wasn't exercised | **Supported** (discovery); loading **Untested** | Server log, 2026-12-02 ([getting-started.md](../getting-started.md#github-copilot-app)) |

### Copilot CLI captures

**Neutral run.** Started in an empty directory, with shell and write tools denied, asking
"What agent skills are available to you right now? List each by name and source." Copilot
listed its locally installed user and plugin skills. `mcp-showcase-tour` wasn't among them.
Server log for the run:

```
   1 method 'server/discover'
   1 method 'subscriptions/listen'
   2 method 'tools/list'
```

**Prompted run.** Started in a directory that contained this repo, with all tools allowed,
telling Copilot the server may provide skills and asking it to follow a tour skill. The CLI's MCP
connection again made no skills calls. The model searched the CLI docs and the web, read
`SkillsFeature.cs` and the tests, and then sent `server/discover`, `skills/list` and two
`resources/read` requests by hand with `curl`. It checked each file's SHA-256 digest against the
manifest in a Python one-liner, then called `get_weather` as the feature map says. Answer:

```
**Skill:** `mcp-showcase-tour` — demonstrates Showcase MCP features.

**Tools demo:** Called `get_weather` with `{"city":"Seattle"}`. ...
```

That second run shows a capable agent can work around the gap, but the skill reached it through
shell commands, not through the MCP client. Don't count it as support.

### Replay steps for untested surfaces

1. Start the server with `Logging__LogLevel__ModelContextProtocol=Debug`.
2. Connect the client and ask "What agent skills are available to you right now?"
3. Look for `skills/list` or `skills/get` in the `request handler called` log lines, and for
   `mcp-showcase-tour` in the client's answer or skills UI.
4. If the skill appears, ask the client to follow it for the Tools feature. It should read
   `skill://mcp-showcase-tour/references/feature-map.md` and call `get_weather`.

## Limitations

- `ModelContextProtocol.Extensions.Skills` is experimental, and the extension spec is Beta.
- The skill is file-authored and static. The SDK also supports request-time skills through
  `McpServerSkill.GetAsync` or list/get handlers, which this demo doesn't use.
- Skill files are ordinary resources, so they show up in `resources/list` next to the server's
  other resources.
