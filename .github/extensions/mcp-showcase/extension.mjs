// MCP Showcase canvas: a Copilot app panel that demonstrates how the C#
// showcase server's MCP features behave in Copilot. See docs/canvas.md.

import { joinSession, createCanvas, CanvasError } from "@microsoft/copilot-sdk/extension";
import { CANVAS, parseOpenInput } from "./lib/declaration.mjs";
import { startShowcaseServer } from "./lib/server.mjs";
import { COPILOT_EVENT_TYPES, createLens } from "./lib/lens.mjs";
import { followTrace } from "./lib/trace-client.mjs";

const instances = new Map();
let session;

// Snapshot of the session's MCP servers. The extension activates when the
// canvas opens, so it has already missed session.mcp_servers_loaded.
async function refreshServers(entry) {
    try {
        const { servers } = await session.rpc.mcp.list();
        entry.lens.servers = servers.map(({ name, status, source, url }) => ({ name, status, source, url }));
    } catch (error) {
        entry.lens.servers = { error: error.message };
    }
    entry.publishLens();
}

async function openInstance(instanceId, input) {
    const lens = createLens({ serverName: input.serverName });
    const entry = await startShowcaseServer({ instanceId, ...input, lens });
    entry.lens = lens;
    entry.trace = followTrace({
        serverUrl: input.serverUrl,
        onEvent: (event) => lens.addWireEvent(event) && entry.publishLens(),
        onStatus: (status) => {
            lens.trace = status;
            entry.publishLens();
        },
    });
    void refreshServers(entry);
    return entry;
}

function requireInstance(instanceId) {
    const entry = instances.get(instanceId);
    if (!entry) throw new CanvasError("not_open", `No open MCP Showcase canvas with instanceId '${instanceId}'.`);
    return entry;
}

function asInvalidInput(fn) {
    try {
        return fn();
    } catch (error) {
        throw new CanvasError("invalid_input", error.message);
    }
}

session = await joinSession({
    canvases: {
        definitions: [
            createCanvas({
                ...CANVAS,
                actions: [
                    {
                        ...CANVAS.actions.find((a) => a.name === "show_view"),
                        handler: async (ctx) => {
                            const entry = requireInstance(ctx.instanceId);
                            const view = asInvalidInput(() => entry.setView(ctx.input?.view));
                            return { instanceId: ctx.instanceId, view };
                        },
                    },
                ],
                open: async (ctx) => {
                    const input = asInvalidInput(() => parseOpenInput(ctx.input));
                    let entry = instances.get(ctx.instanceId);
                    if (!entry) {
                        entry = await openInstance(ctx.instanceId, input);
                        instances.set(ctx.instanceId, entry);
                    } else if (ctx.input?.view) {
                        entry.setView(input.view);
                    }
                    return { title: CANVAS.displayName, url: entry.url, status: entry.state.serverUrl };
                },
                onClose: async (ctx) => {
                    const entry = instances.get(ctx.instanceId);
                    if (entry) {
                        instances.delete(ctx.instanceId);
                        await entry.trace.stop();
                        await entry.close();
                    }
                },
            }),
        ],
    },
});

session.on((event) => {
    if (!COPILOT_EVENT_TYPES.includes(event.type)) return;
    for (const entry of instances.values()) {
        if (entry.lens.addCopilotEvent(event)) entry.publishLens();
        if (event.type.startsWith("session.mcp_")) void refreshServers(entry);
    }
});
