// MCP Showcase canvas: a Copilot app panel that demonstrates how the C#
// showcase server's MCP features behave in Copilot. See docs/canvas.md.

import { joinSession, createCanvas, CanvasError } from "@microsoft/copilot-sdk/extension";
import { CANVAS, parseOpenInput } from "./lib/declaration.mjs";
import { startShowcaseServer } from "./lib/server.mjs";
import { COPILOT_EVENT_TYPES, createLens } from "./lib/lens.mjs";
import { followTrace } from "./lib/trace-client.mjs";
import { createLiveClient, listDemos, runDemo } from "./lib/live-client.mjs";
import { findFeature, loadMatrix, matrixRoutes } from "./lib/matrix.mjs";
import { loadTour } from "./lib/tour.mjs";
import { describeState, parseLimit } from "./lib/agent-state.mjs";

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
    let entry;
    const client = createLiveClient({ serverUrl: input.serverUrl, onChange: () => entry?.publishClient() });
    entry = await startShowcaseServer({
        instanceId,
        ...input,
        lens,
        client,
        routes: matrixRoutes(),
        tour: () => loadTour(),
        // "Ask Copilot to try this": queues the step's prepared prompt as a user message.
        ask: (prompt) => session.send({ prompt }),
    });
    entry.lens = lens;
    entry.client = client;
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

// Live client errors carry codes (not_connected, connect_failed, ...) that
// become CanvasError codes for the agent.
async function asCanvasError(fn) {
    try {
        return await fn();
    } catch (error) {
        throw new CanvasError(error.code ?? "failed", error.message);
    }
}

function asInvalidInput(fn) {
    try {
        return fn();
    } catch (error) {
        throw new CanvasError("invalid_input", error.message);
    }
}

// Action handlers by name; the declarations (and their order) come from CANVAS
// so the registration always matches extension.json.
const HANDLERS = {
    select_view: async (ctx) => {
        const entry = requireInstance(ctx.instanceId);
        const view = asInvalidInput(() => entry.setView(ctx.input?.view));
        return { instanceId: ctx.instanceId, view };
    },
    show_feature: async (ctx) => {
        const entry = requireInstance(ctx.instanceId);
        return asCanvasError(async () => {
            const row = findFeature(await loadMatrix(), ctx.input?.feature);
            entry.focusFeature(row.id);
            return {
                instanceId: ctx.instanceId,
                feature: row.id,
                label: row.feature,
                issue: row.issue,
                revisions: row.revisions,
                support: row.support.map(({ surface, version, date, status, text }) => ({ surface, version, date, status, summary: text })),
                record: row.record?.path ?? null,
            };
        });
    },
    get_state: async (ctx) => {
        const entry = requireInstance(ctx.instanceId);
        const limit = asInvalidInput(() => parseLimit(ctx.input?.limit));
        const tour = entry.state.tour ? await loadTour().catch(() => null) : null;
        return describeState({ state: entry.state, lensView: entry.lens.view(), clientView: entry.client.view(), tour, limit });
    },
    start_tour: async (ctx) => {
        const entry = requireInstance(ctx.instanceId);
        return asCanvasError(async () => ({ instanceId: ctx.instanceId, ...(await entry.setTourStep(ctx.input?.step)) }));
    },
    list_demos: async (ctx) => {
        const entry = requireInstance(ctx.instanceId);
        return asCanvasError(() => listDemos(entry.client));
    },
    run_demo: async (ctx) => {
        const entry = requireInstance(ctx.instanceId);
        entry.setView("client");
        return asCanvasError(() => runDemo(entry.client, ctx.input));
    },
};

session = await joinSession({
    canvases: {
        definitions: [
            createCanvas({
                ...CANVAS,
                actions: CANVAS.actions.map((a) => ({ ...a, handler: HANDLERS[a.name] })),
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
                        await entry.client.disconnect();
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
