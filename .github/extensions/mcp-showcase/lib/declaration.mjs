// Canvas metadata shared by extension.mjs and mirrored in extension.json
// (test/declaration.test.mjs keeps the two in sync).

export const DEFAULT_SERVER_URL = "http://localhost:5200/";
export const DEFAULT_SERVER_NAME = "showcase-http";

export const VIEWS = [
    { id: "matrix", label: "Matrix", issue: 95, summary: "Every MCP feature, the C# SDK API that implements it, and what each Copilot surface does with it." },
    { id: "lens", label: "Copilot lens", issue: 96, summary: "The Copilot session's own MCP events beside the server's wire trace." },
    { id: "wire", label: "Wire trace", issue: 94, summary: "Live JSON-RPC traffic between clients and the showcase server." },
    { id: "client", label: "Live client", issue: 97, summary: "Drive the server directly and answer elicitation, sampling, roots and task requests yourself." },
    { id: "apps", label: "Apps", issue: 98, summary: "Render the server's MCP Apps ui:// resources." },
    { id: "tour", label: "Tour", issue: 99, summary: "A guided walk through every feature, with agent actions." },
];

export const VIEW_IDS = VIEWS.map((v) => v.id);

export const CANVAS = {
    id: "mcp-showcase",
    displayName: "MCP Showcase",
    description: "Explore every MCP feature the C# showcase server implements and how Copilot handles each one.",
    inputSchema: {
        type: "object",
        properties: {
            serverUrl: {
                type: "string",
                description: "Showcase MCP server endpoint.",
                default: DEFAULT_SERVER_URL,
            },
            serverName: {
                type: "string",
                description: "Name of the showcase server in Copilot's MCP config; the Copilot lens filters to it.",
                default: DEFAULT_SERVER_NAME,
            },
            view: {
                type: "string",
                description: "View to show first.",
                enum: VIEW_IDS,
            },
        },
        additionalProperties: false,
    },
    actions: [
        {
            name: "select_view",
            description: "Switch an open MCP Showcase canvas to one of its views.",
            inputSchema: {
                type: "object",
                properties: { view: { type: "string", enum: VIEW_IDS } },
                required: ["view"],
                additionalProperties: false,
            },
        },
        {
            name: "show_feature",
            description: "Switch an open MCP Showcase canvas to the Matrix view and select one feature's row, opening its behavior record. Returns that row's support status per Copilot surface.",
            inputSchema: {
                type: "object",
                properties: {
                    feature: { type: "string", description: "Behavior record id (for example 'tools' or 'mrtr'), issue number ('#33'), or a unique part of the feature name." },
                },
                required: ["feature"],
                additionalProperties: false,
            },
        },
        {
            name: "list_demos",
            description: "List every demo the Live client can run, grouped by MCP feature. Connects the Live client (2026-07-28 by default) if it isn't connected.",
            inputSchema: { type: "object", properties: {}, additionalProperties: false },
        },
        {
            name: "run_demo",
            description: "Run a demo in the Live client and switch the canvas to it. Server requests (elicitation, sampling) wait for the person at the canvas, so the result can be status 'awaiting_input'.",
            inputSchema: {
                type: "object",
                properties: {
                    name: { type: "string", description: "Tool or prompt name, or resource URI for kind 'resource'." },
                    kind: { type: "string", enum: ["tool", "prompt", "resource"], default: "tool" },
                    args: { type: "object", description: "Tool or prompt arguments.", default: {} },
                    era: { type: "string", enum: ["2026-07-28", "2025-11-25"], description: "Protocol revision; reconnects if it differs from the current one." },
                },
                required: ["name"],
                additionalProperties: false,
            },
        },
        {
            name: "get_state",
            description: "Read what an open MCP Showcase canvas shows: the current view, selected feature and tour step, the Copilot lens's trace status, findings and most recent lane events (Copilot and wire), and the Live client's status, pending requests and last run. Use it to narrate what happened.",
            inputSchema: {
                type: "object",
                properties: {
                    limit: { type: "integer", minimum: 0, maximum: 100, default: 20, description: "How many of the most recent lens events to return." },
                },
                additionalProperties: false,
            },
        },
        {
            name: "start_tour",
            description: "Start or move the guided tour: switches the canvas to the Tour view and shows one step per matrix feature. Returns the step's explanation, matrix row and a prepared prompt; to run the step, do what the prompt asks against the showcase server, then call get_state to see what the lens captured. Call again with 'next' until the last step.",
            inputSchema: {
                type: "object",
                properties: {
                    step: {
                        type: "string",
                        description: "1-based step number ('3'), 'next', 'previous', a behavior record id (for example 'mrtr') or an issue number ('#33'). Defaults to the first step.",
                    },
                },
                additionalProperties: false,
            },
        },
    ],
};

/** Validates canvas open input; returns normalized { serverUrl, serverName, view }. */
export function parseOpenInput(input) {
    const value = input && typeof input === "object" && !Array.isArray(input) ? input : {};
    const serverUrl = value.serverUrl ?? DEFAULT_SERVER_URL;
    let parsed;
    try {
        parsed = new URL(serverUrl);
    } catch {
        throw new Error(`serverUrl is not a valid URL: ${serverUrl}`);
    }
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
        throw new Error(`serverUrl must use http or https: ${serverUrl}`);
    }
    const serverName = value.serverName ?? DEFAULT_SERVER_NAME;
    if (typeof serverName !== "string" || !serverName.trim()) {
        throw new Error("serverName must be a non-empty string");
    }
    const view = value.view ?? VIEW_IDS[0];
    if (!VIEW_IDS.includes(view)) {
        throw new Error(`Unknown view '${view}'. Expected one of: ${VIEW_IDS.join(", ")}`);
    }
    return { serverUrl: parsed.href, serverName: serverName.trim(), view };
}
