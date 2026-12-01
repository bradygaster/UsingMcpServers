---
name: mcp-showcase-tour
description: Walk a user through the MCP Showcase server's features by calling one representative tool per feature and explaining what the client did.
---

# MCP Showcase tour

Use this skill when the user asks what the MCP Showcase server can do, or wants to see a
specific MCP feature in action.

1. Read `references/feature-map.md` (in this skill) to find the tool that demonstrates the
   feature the user asked about.
2. Call that tool with the example arguments from the map.
3. Tell the user which MCP feature they just saw and what the client had to do to support it,
   for example answer an elicitation, approve a sampling request or follow a list cursor.
4. If the call fails because the client doesn't support the feature, say so plainly. That is a
   valid result, not an error to work around.

Don't call tools marked destructive (such as `delete_all_notes`) unless the user asks for that
tool by name.
