# Completions

**Protocol revisions:** `2025-11-25`, `2026-07-28`

Covers issue #18. `completion/complete` lets a client ask the server for suggested values while
the user fills in a prompt argument or a resource-template variable. The server advertises the
`completions` capability, and each response has up to 100 `values`, plus an optional `total`
and `hasMore`.

## Server behavior (MCP C# SDK 2.4.0)

`Features:Completions` (on by default) registers one handler with `WithCompleteHandler`. The SDK
advertises `completions` automatically when a handler is registered. The handler matches
suggestions by prefix, ignoring case:

| Reference | Argument | Suggestions |
|---|---|---|
| Prompt `code_review` | `language` | `c`, `cpp`, `csharp`, `fsharp`, `go`, `java`, `javascript`, `kotlin`, `python`, `ruby`, `rust`, `swift`, `typescript` |
| Prompt `code_review` | `focus` | `correctness`, `performance`, `readability`, `security`, `testing` |
| Template `showcase://notes/{id}` | `id` | The current note IDs from `NoteStore` (`todo`, `welcome`) |
| Anything else | | No values |

`CompletionsFeature.Filter` caps the list at 100 values and sets `total` and `hasMore` when there
are more.

The SDK can also complete arguments without a handler: put
`System.ComponentModel.DataAnnotations.AllowedValuesAttribute` on a `string` parameter of a prompt
or resource template. A handler's values come first, then any matching `AllowedValues`. This server
uses the handler so that the note IDs come from live data.

### Tests

`tests/McpShowcase.Tests/CompletionsTests.cs`:

| Test | What it proves |
|---|---|
| `Server_AdvertisesCompletions` | The `completions` capability is advertised |
| `PromptArgument_IsFilteredByPrefix` | `c` gives `c`, `cpp`, `csharp`; `TYPE` gives `typescript`; an empty value gives every focus; `cobol` gives nothing |
| `ResourceTemplateVariable_CompletesNoteIds` | The notes template completes `id` from the store, filtered by prefix |
| `UnknownReference_ReturnsNoValues` | A prompt with no completions returns an empty list |
| `Filter_CapsAt100Values_AndReportsMore` | 150 matches return 100 values, `total` 150 and `hasMore` true |

## Copilot surface behavior

| Surface | Version | Offers autocomplete for prompt arguments | Status | Evidence |
|---|---|---|---|---|
| Copilot CLI (`-p`) | 1.0.118, `2026-07-28` | No. It sent no `prompts/list` and no `completion/complete`, and the model had no way to request completions | **Not supported** | Capture below, 2026-12-01. See also [prompts.md](prompts.md): the CLI doesn't use MCP prompts in `-p` mode |
| Copilot CLI (interactive) | Not captured | Unknown | **Untested** | The agent can't drive the interactive terminal UI. |
| VS Code Copilot Chat | Not captured | Unknown | **Untested** | No interactive VS Code session was available to the agent. |
| Copilot app | Not captured | Unknown | **Untested** | There is no way to point the app at a local server non-interactively. |

### Copilot CLI capture

Copilot was asked which prompts it could see from the server, and whether it could get
autocomplete suggestions for `code_review`'s `language` argument starting with `c`. It answered
that it saw only tools, and that it "can't send completion/complete to any server." The server log
had only these methods:

```
   2 method 'server/discover'
   2 method 'subscriptions/listen'
   2 method 'tools/list'
```

Completions are a UI feature: a client calls them while a person types an argument value. A
non-interactive run can't show them, so the interactive surfaces matter most here.

### Replay steps for untested surfaces

1. Start the server (`Features:Prompts`, `Features:Resources` and `Features:Completions` are on).
2. Start the `code_review` prompt, for example as a slash command or from a prompt picker, and type
   `c` into `language`. Record whether suggestions appear and whether they match
   `c`, `cpp`, `csharp`.
3. If the client lets you attach a resource from a template, pick `showcase://notes/{id}` and type
   `w` for `id`. Record whether `welcome` is suggested.

## Limitations

- The handler doesn't use `context.arguments` (values already entered for other arguments), so a
  suggestion doesn't depend on them.
