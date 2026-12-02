// MCP Showcase canvas: a Copilot app panel that demonstrates how the C#
// showcase server's MCP features behave in Copilot. See docs/canvas.md.

import { joinSession, createCanvas, CanvasError } from "@microsoft/copilot-sdk/extension";
import { CANVAS, parseOpenInput } from "./lib/declaration.mjs";
import { startShowcaseServer } from "./lib/server.mjs";

const instances = new Map();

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

await joinSession({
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
                        entry = await startShowcaseServer({ instanceId: ctx.instanceId, ...input });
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
                        await entry.close();
                    }
                },
            }),
        ],
    },
});
