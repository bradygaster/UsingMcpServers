// Loopback HTTP server for one canvas instance: serves public/ plus a small
// JSON/SSE API that later views extend. No Copilot SDK dependency, so it runs
// under plain `node --test` in CI.

import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { VIEWS, VIEW_IDS } from "./declaration.mjs";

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

const SECURITY_HEADERS = {
    "Content-Security-Policy": "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'",
    "X-Content-Type-Options": "nosniff",
    "Referrer-Policy": "no-referrer",
    "Cache-Control": "no-store",
};

export async function startShowcaseServer({ instanceId, serverUrl, serverName, view, lens, publicDir = PUBLIC_DIR }) {
    const root = resolve(publicDir) + sep;
    const state = { instanceId, serverUrl, serverName, view };
    const streams = new Set();
    let port = 0;

    const snapshot = () => ({ ...state, views: VIEWS });

    function send(res, status, body, type = "text/plain; charset=utf-8") {
        res.writeHead(status, { ...SECURITY_HEADERS, "Content-Type": type });
        res.end(body);
    }

    // Guards against DNS rebinding: only loopback host names for our own port.
    function hostAllowed(host) {
        return host === `${LOOPBACK}:${port}` || host === `localhost:${port}`;
    }

    async function handle(req, res) {
        if (!hostAllowed(req.headers.host)) return send(res, 421, "Misdirected request");
        if (req.method !== "GET" && req.method !== "HEAD") return send(res, 405, "Method not allowed");

        const { pathname } = new URL(req.url, `http://${req.headers.host}`);

        if (pathname === "/api/state") {
            return send(res, 200, JSON.stringify(snapshot()), CONTENT_TYPES[".json"]);
        }

        if (pathname === "/api/lens") {
            if (!lens) return send(res, 404, "Not found");
            return send(res, 200, JSON.stringify(lens.view()), CONTENT_TYPES[".json"]);
        }

        if (pathname === "/api/events") {
            res.writeHead(200, {
                ...SECURITY_HEADERS,
                "Content-Type": "text/event-stream; charset=utf-8",
                Connection: "keep-alive",
            });
            res.write(`event: state\ndata: ${JSON.stringify(snapshot())}\n\n`);
            if (lens) res.write(`event: lens\ndata: ${JSON.stringify(lens.view())}\n\n`);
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

    return {
        url: `http://${LOOPBACK}:${port}/`,
        address: server.address(),
        state,
        broadcast,
        publishLens,
        setView(next) {
            if (!VIEW_IDS.includes(next)) {
                throw new Error(`Unknown view '${next}'. Expected one of: ${VIEW_IDS.join(", ")}`);
            }
            state.view = next;
            broadcast("state", snapshot());
            return next;
        },
        close() {
            clearTimeout(lensTimer);
            for (const res of streams) res.end();
            streams.clear();
            return new Promise((ok) => {
                server.close(() => ok());
                server.closeAllConnections();
            });
        },
    };
}
