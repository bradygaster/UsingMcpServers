// Loopback HTTP server for one canvas instance: serves public/ plus a small
// JSON/SSE API that later views extend. No Copilot SDK dependency, so it runs
// under plain `node --test` in CI.

import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { VIEWS, VIEW_IDS } from "./declaration.mjs";
import { startAppsSandbox, validateCsp } from "./apps-sandbox.mjs";
import { resolveStep } from "./tour.mjs";

const PUBLIC_DIR = fileURLToPath(new URL("../public/", import.meta.url));
const LOOPBACK = "127.0.0.1";

const CONTENT_TYPES = {
    ".html": "text/html; charset=utf-8",
    ".css": "text/css; charset=utf-8",
    ".js": "text/javascript; charset=utf-8",
    ".mjs": "text/javascript; charset=utf-8",
    ".json": "application/json; charset=utf-8",
    ".svg": "image/svg+xml",
    ".png": "image/png",
};

const BASE_CSP = "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'";
const SECURITY_HEADERS = {
    "Content-Security-Policy": BASE_CSP,
    "X-Content-Type-Options": "nosniff",
    "Referrer-Policy": "no-referrer",
    "Cache-Control": "no-store",
};

const MAX_BODY = 64 * 1024;
const STATUS_FOR = { invalid_input: 400, not_available: 501, parse_error: 500, forbidden: 403, not_connected: 409, connect_failed: 502, not_found: 404, timeout: 504, tool_failed: 502, cancelled: 409 };

// POST /api/client/<op> handlers. Each takes the parsed JSON body.
const CLIENT_OPS = {
    connect: (c, b) => c.connect(b.era),
    disconnect: (c) => c.disconnect(),
    refresh: (c) => c.refreshCatalog(),
    run: (c, b) => c.run(b.kind ?? "tool", b.name, b.args ?? {}),
    cancel: (c, b) => c.cancel(b.runId),
    answer: (c, b) => c.answer(b.pendingId, b.response),
    roots: (c, b) => c.setRoots(b.roots),
    loglevel: (c, b) => c.setLogLevel(b.level ?? null),
    subscribe: (c, b) => c.subscribe(b.uri),
    unsubscribe: (c, b) => c.unsubscribe(b.uri),
    complete: (c, b) => c.complete(b.ref, b.argument, b.context),
    clear: (c) => c.clearFeed(),
    // Apps tab (#98): the host reads the view and runs its tool; the rendered
    // view's own requests come through app-call/app-resource.
    "app-read": async (c, b) => {
        const app = await c.readApp(b.uri);
        try {
            return { ...app, csp: validateCsp(app.ui.csp) };
        } catch (error) {
            throw Object.assign(error, { code: "invalid_input", message: `${b.uri}: ${error.message}` });
        }
    },
    "app-launch": (c, b) => c.callForApp(b.name, b.args ?? {}, { from: "host" }),
    "app-call": (c, b) => c.callForApp(b.name, b.args ?? {}, { from: "view" }),
    "app-resource": (c, b) => c.readForApp(b.uri),
};

async function readJson(req) {
    let size = 0;
    const chunks = [];
    for await (const chunk of req) {
        size += chunk.length;
        if (size > MAX_BODY) throw Object.assign(new Error("Body too large"), { status: 413 });
        chunks.push(chunk);
    }
    if (size === 0) return {};
    try {
        const value = JSON.parse(Buffer.concat(chunks).toString("utf8"));
        if (value && typeof value === "object" && !Array.isArray(value)) return value;
    } catch {}
    throw Object.assign(new Error("Body must be a JSON object"), { status: 400 });
}

// `routes` maps extra GET pathnames to async (url) => { status, body } handlers
// that answer JSON (the Matrix view's routes come from lib/matrix.mjs).
// `tour` is an async loader for the guided tour (lib/tour.mjs) and `ask` an
// async (prompt) => messageId that sends a prompt into the Copilot session; the
// panel can only ask with a tour step's prepared prompt, never arbitrary text.
export async function startShowcaseServer({ instanceId, serverUrl, serverName, view, lens, client, routes = {}, tour = null, ask = null, publicDir = PUBLIC_DIR }) {
    const root = resolve(publicDir) + sep;
    const state = { instanceId, serverUrl, serverName, view, matrixFocus: null, tour: null };
    const streams = new Set();
    let port = 0;
    let sandbox = null;
    // The Apps sandbox origin is the only thing this page may frame.
    let headers = SECURITY_HEADERS;

    const snapshot = () => ({ ...state, views: VIEWS, appsSandbox: sandbox ? { port: sandbox.port } : null });

    function send(res, status, body, type = "text/plain; charset=utf-8") {
        res.writeHead(status, { ...headers, "Content-Type": type });
        res.end(body);
    }

    // Guards against DNS rebinding: only loopback host names for our own port.
    function hostAllowed(host) {
        return host === `${LOOPBACK}:${port}` || host === `localhost:${port}`;
    }

    async function handle(req, res) {
        if (!hostAllowed(req.headers.host)) return send(res, 421, "Misdirected request");
        const { pathname } = new URL(req.url, `http://${req.headers.host}`);

        if (req.method === "POST" && pathname.startsWith("/api/client/")) {
            const op = pathname.slice(12);
            if (!client || !Object.hasOwn(CLIENT_OPS, op)) return sendJson(res, 404, { error: { code: "not_found", message: `Unknown operation '${op}'.` } });
            return handlePost(req, res, (body) => CLIENT_OPS[op](client, body));
        }
        if (req.method === "POST" && Object.hasOwn(TOUR_OPS, pathname)) {
            if (!tour) return sendJson(res, 404, { error: { code: "not_found", message: "This canvas has no tour." } });
            return handlePost(req, res, TOUR_OPS[pathname]);
        }
        if (req.method !== "GET" && req.method !== "HEAD") return send(res, 405, "Method not allowed");

        if (pathname === "/api/tour") {
            if (!tour) return send(res, 404, "Not found");
            try {
                return sendJson(res, 200, { steps: await tour(), current: state.tour, canAsk: Boolean(ask) });
            } catch (error) {
                return sendJson(res, STATUS_FOR[error.code] ?? 500, { error: { code: error.code ?? "error", message: error.message } });
            }
        }

        if (Object.hasOwn(routes, pathname)) {
            const { status, body } = await routes[pathname](new URL(req.url, `http://${req.headers.host}`));
            return send(res, status, JSON.stringify(body), CONTENT_TYPES[".json"]);
        }

        if (pathname === "/api/client") {
            if (!client) return send(res, 404, "Not found");
            return send(res, 200, JSON.stringify(client.view()), CONTENT_TYPES[".json"]);
        }

        if (pathname === "/api/state") {
            return send(res, 200, JSON.stringify(snapshot()), CONTENT_TYPES[".json"]);
        }

        if (pathname === "/api/lens") {
            if (!lens) return send(res, 404, "Not found");
            return send(res, 200, JSON.stringify(lens.view()), CONTENT_TYPES[".json"]);
        }

        if (pathname === "/api/events") {
            res.writeHead(200, {
                ...headers,
                "Content-Type": "text/event-stream; charset=utf-8",
                Connection: "keep-alive",
            });
            res.write(`event: state\ndata: ${JSON.stringify(snapshot())}\n\n`);
            if (lens) res.write(`event: lens\ndata: ${JSON.stringify(lens.view())}\n\n`);
            if (client) res.write(`event: client\ndata: ${JSON.stringify(client.view())}\n\n`);
            streams.add(res);
            req.on("close", () => streams.delete(res));
            return;
        }

        let decoded;
        try {
            decoded = decodeURIComponent(pathname === "/" ? "/index.html" : pathname);
        } catch {
            return send(res, 400, "Bad request");
        }
        const file = resolve(root, "." + decoded);
        if (!file.startsWith(root)) return send(res, 404, "Not found");
        try {
            const body = await readFile(file);
            return send(res, 200, req.method === "HEAD" ? undefined : body, CONTENT_TYPES[extname(file)] ?? "application/octet-stream");
        } catch {
            return send(res, 404, "Not found");
        }
    }

    function sendJson(res, status, body) {
        send(res, status, JSON.stringify(body), CONTENT_TYPES[".json"]);
    }

    // JSON-only POSTs: a cross-site form can't send application/json without a
    // CORS preflight, which this server never grants.
    async function handlePost(req, res, op) {
        const json = (status, body) => sendJson(res, status, body);
        if (!(req.headers["content-type"] ?? "").toLowerCase().startsWith("application/json")) {
            return json(415, { error: { code: "unsupported_media_type", message: "Content-Type must be application/json." } });
        }
        let body;
        try {
            body = await readJson(req);
        } catch (error) {
            return json(error.status ?? 400, { error: { code: "invalid_input", message: error.message } });
        }
        try {
            const result = await op(body);
            return json(200, { result: result ?? null });
        } catch (error) {
            return json(STATUS_FOR[error.code] ?? 500, { error: { code: error.code ?? "error", message: error.message } });
        }
    }

    // Moves the tour to `target` (see resolveStep) and switches to the Tour view.
    async function setTourStep(target) {
        const steps = await tour();
        const step = resolveStep(steps, target, state.tour?.step ?? null);
        state.view = "tour";
        state.tour = { step, seq: (state.tour?.seq ?? 0) + 1, asked: state.tour?.step === step ? state.tour.asked : null };
        broadcast("state", snapshot());
        return { ...steps[step - 1], total: steps.length };
    }

    // Sends the step's prepared prompt into the Copilot session.
    async function askTour(target) {
        if (!ask) throw Object.assign(new Error("Asking Copilot isn't available outside the Copilot app."), { code: "not_available" });
        const steps = await tour();
        const step = resolveStep(steps, target ?? state.tour?.step ?? 1, state.tour?.step ?? null);
        const messageId = await ask(steps[step - 1].prompt);
        state.view = "tour";
        state.tour = { step, seq: (state.tour?.seq ?? 0) + 1, asked: { step, messageId: messageId ?? null, at: new Date().toISOString() } };
        broadcast("state", snapshot());
        return { step, id: steps[step - 1].id, prompt: steps[step - 1].prompt, messageId: messageId ?? null };
    }

    const TOUR_OPS = {
        "/api/tour/step": (b) => setTourStep(b.step),
        "/api/tour/ask": (b) => askTour(b.step),
    };

    const server = createServer((req, res) => {
        handle(req, res).catch(() => {
            if (!res.headersSent) send(res, 500, "Internal error");
            else res.end();
        });
    });

    await new Promise((ok, fail) => {
        server.once("error", fail);
        server.listen(0, LOOPBACK, () => {
            server.off("error", fail);
            ok();
        });
    });
    port = server.address().port;
    try {
        sandbox = await startAppsSandbox({ hostPort: port });
    } catch (error) {
        server.close();
        throw error;
    }
    const sandboxOrigins = [`http://${LOOPBACK}:${sandbox.port}`, `http://localhost:${sandbox.port}`];
    headers = { ...SECURITY_HEADERS, "Content-Security-Policy": `${BASE_CSP}; frame-src ${sandboxOrigins.join(" ")}` };

    /** Sends a server-sent event to every open panel of this instance. */
    function broadcast(event, data) {
        const frame = `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`;
        for (const res of streams) res.write(frame);
    }

    // Coalesces bursts (a progress run emits many events) into one frame.
    let lensTimer = null;
    function publishLens() {
        if (!lens || lensTimer) return;
        lensTimer = setTimeout(() => {
            lensTimer = null;
            broadcast("lens", lens.view());
        }, 100);
    }

    let clientTimer = null;
    function publishClient() {
        if (!client || clientTimer) return;
        clientTimer = setTimeout(() => {
            clientTimer = null;
            broadcast("client", client.view());
        }, 50);
    }

    return {
        url: `http://${LOOPBACK}:${port}/`,
        address: server.address(),
        sandboxUrl: sandbox.url,
        state,
        broadcast,
        publishLens,
        publishClient,
        setView(next) {
            if (!VIEW_IDS.includes(next)) {
                throw new Error(`Unknown view '${next}'. Expected one of: ${VIEW_IDS.join(", ")}`);
            }
            state.view = next;
            broadcast("state", snapshot());
            return next;
        },
        /** Switches to the Matrix view and asks open panels to select `feature` (a row id). */
        focusFeature(feature) {
            state.view = "matrix";
            state.matrixFocus = { feature, seq: (state.matrixFocus?.seq ?? 0) + 1 };
            broadcast("state", snapshot());
            return feature;
        },
        setTourStep,
        askTour,
        close() {
            clearTimeout(lensTimer);
            clearTimeout(clientTimer);
            for (const res of streams) res.end();
            streams.clear();
            const closing = new Promise((ok) => {
                server.close(() => ok());
                server.closeAllConnections();
            });
            return Promise.all([closing, sandbox.close()]).then(() => {});
        },
    };
}
