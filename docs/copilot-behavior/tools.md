# Tools: annotations, structured output, content types and errors

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #12. Demo code is in `src/McpShowcase.Server/Tools/`, and tests are in `tests/McpShowcase.Tests/ToolsTests.cs`.

## What the server exposes (MCP C# SDK 2.4.0)

| Tool | Demonstrates | SDK API |
|---|---|---|
| `list_notes`, `save_note`, `delete_all_notes`, `roll_dice` | `title`, `readOnlyHint`, `destructiveHint`, `idempotentHint` and `openWorldHint` in varied combinations | `[McpServerTool(Title, ReadOnly, Destructive, Idempotent, OpenWorld)]` |
| `get_weather` | `outputSchema` plus `structuredContent` (with a serialized text block for older clients) | `UseStructuredContent = true` on a method returning a record |
| `get_image` | `image` content | `ImageContentBlock.FromBytes` |
| `get_audio` | `audio` content | `AudioContentBlock.FromBytes` |
| `get_resource_link` | `resource_link` to `showcase://about` | `ResourceLinkBlock` |
| `get_embedded_resource` | `resource` content (text and blob) | `EmbeddedResourceBlock` with `TextResourceContents` and `BlobResourceContents` |
| `divide` (b = 0) | Tool execution error: result with `isError: true` that the model can read | throw `McpException` |
| `fail_with_protocol_error` | JSON-RPC protocol error `-32602` (no result) | throw `McpProtocolException(..., McpErrorCode.InvalidParams)` |

Per the spec, `destructiveHint` is meaningful only when `readOnlyHint` is false. Annotations are hints and must not be trusted for security decisions.

## Copilot surface behavior

| Surface | Version | Status | Summary |
|---|---|---|---|
| Copilot CLI | 1.0.118 | **Partially supported** | Uses `title`. Renders text, image, embedded text/blob and structured content. Surfaces both error kinds. Drops `resource_link` and `audio`. Annotations do not change approval. |
| VS Code Copilot Chat | Not captured | **Untested** | Needs an interactive VS Code session. |
| Copilot app | 1.5.0 (CLI 1.0.115-7) | **Untested** | Partial capture only (canvas tour step 1, 2026-12-02): structured content, image and an `isError` result reach the agent. `resource_link`, `audio`, annotations and JSON-RPC errors weren't exercised. |

### Copilot CLI 1.0.118 findings (2026-12-01)

| Question | Observation |
|---|---|
| Does confirmation differ for destructive versus read-only tools? | **No difference was observed.** In non-interactive mode without `--allow-all-tools`, `list_notes` (read-only) and `delete_all_notes` (destructive) were both denied with "Permission denied because no interactive user response was available". Read-only tools are not auto-approved. |
| Is `title` used? | **Yes.** The tool timeline shows "Get image", "Get weather (synthetic)" and "Fail with protocol error". |
| Image content | **Rendered.** The output shows `[Image: [image/png] 8x8]`, and the model described a red square. |
| Embedded resources | **Rendered.** The text resource was shown inline, and the PNG blob was shown as an image. |
| Structured output | **Shown.** `{"city":"Seattle","temperatureC":35,"conditions":"rain"}` |
| `resource_link` | **Not exposed.** The call succeeded but showed no content, and the model could not see the URI. |
| Audio | **Not exposed.** The call succeeded but showed no content. |
| `isError: true` | Shown as a failed call (✗) with the message. The model read "Cannot divide by zero…". |
| Protocol error | Shown as a failed call (✗): `McpError: MCP error -32602: …`. The CLI does not visibly distinguish this from `isError` beyond the error prefix. |

Transcript excerpt:

```text
 ● Get image (MCP: showcase) An 8x8 red square:
   [Image: [image/png] 8x8]
 ● Get resource link (MCP: showcase)
 ● Get embedded resource (MCP: showcase) # Embedded
   [Image: [image/png] 8x8]
 ● Get weather (synthetic) (MCP: showcase)… {"city":"Seattle","temperatureC":35,"conditions":"rain"}
 ✗ Divide  MCP server 'showcase': An error occurred invoking 'divide': Cannot divide by zero. Choose a non-zero divisor.
 ● Get audio (MCP: showcase)
 ✗ Fail with protocol error  MCP server 'showcase': McpError: MCP error -32602: This tool always rejects its request at the protocol level.
```

Interactive confirmation prompts (approve once, approve for session) were not captured; doing so requires a person at the terminal.

### Copilot app 1.5.0 partial capture (2026-12-02)

From step 1 of the canvas tour (see [canvas.md](../canvas.md#guided-tour)), run by the agent in the
Copilot app against `showcase-http`:

| Call | What reached the agent |
|---|---|
| `get_weather` (Seattle) | The structured result as JSON text: `{"city":"Seattle","temperatureC":35,"conditions":"rain"}` |
| `get_image` | The text block and the 8x8 PNG as an image |
| `divide` 1 by 0 | A failed call: `MCP server 'showcase-http': An error occurred invoking 'divide': Cannot divide by zero. Choose a non-zero divisor.` The canvas lens recorded it as `tool.execution_complete` "call failed" |

### Replay steps

1. Start the server: `Logging__LogLevel__ModelContextProtocol=Trace dotnet run --project src/McpShowcase.Server`
2. Run the CLI:
   `copilot -p "Call get_image, get_resource_link, get_embedded_resource, get_audio, get_weather (Seattle) and divide (1, 0) on the showcase server and describe each result." --additional-mcp-config '{"mcpServers":{"showcase":{"type":"http","url":"http://127.0.0.1:5200/","tools":["*"]}}}' --allow-all-tools`
3. Omit `--allow-all-tools` (or run interactively) to see the approval behavior for `list_notes` versus `delete_all_notes`.
4. For VS Code or the Copilot app, add `http://localhost:5200/` as an HTTP MCP server, run the same prompts, and record the version, approval UI and rendering for each content type.
