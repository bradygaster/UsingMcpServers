// Sandbox proxy origin for MCP Apps (spec 2026-01-26, "Sandbox proxy").
// A second loopback listener on its own port, so the proxy iframe never shares
// an origin with the canvas. It serves only the proxy page and its script. The
// page's CSP header comes from the resource's validated `_meta.ui.csp`, and the
// srcdoc iframe that holds the view inherits it.

import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";

const LOOPBACK = "127.0.0.1";
const PROXY_SCRIPT = fileURLToPath(new URL("../sandbox/proxy.js", import.meta.url));
const CSP_KEYS = ["connectDomains", "resourceDomains", "frameDomains", "baseUriDomains"];
const MAX_DOMAINS = 32;
// An origin, optionally with a leading "*." wildcard label. Nothing that could
// end a directive (";", ",", quotes, whitespace) or name a keyword.
const DOMAIN = /^(https?|wss?):\/\/(\*\.)?[a-z0-9-]+(\.[a-z0-9-]+)*(:\d{1,5})?$/i;

export class CspError extends Error {}

/** Validates a resource's `_meta.ui.csp`; returns a normalized copy. Throws CspError. */
export function validateCsp(csp) {
    if (csp == null) return {};
    if (typeof csp !== "object" || Array.isArray(csp)) throw new CspError("ui.csp must be an object.");
    const out = {};
    for (const [key, value] of Object.entries(csp)) {
        if (!CSP_KEYS.includes(key)) throw new CspError(`Unknown ui.csp field '${key}'.`);
        if (!Array.isArray(value) || value.length > MAX_DOMAINS) throw new CspError(`ui.csp.${key} must be an array of at most ${MAX_DOMAINS} origins.`);
        for (const domain of value) {
            if (typeof domain !== "string" || !DOMAIN.test(domain)) throw new CspError(`ui.csp.${key} has an invalid origin: ${JSON.stringify(domain)}.`);
        }
        if (value.length) out[key] = [...new Set(value.map((d) => d.toLowerCase()))];
    }
    return out;
}

/**
 * Builds the proxy page's CSP. With no declared domains this is the spec's
 * default policy; declared domains only extend the matching directives.
 */
export function buildCsp(csp, frameAncestors) {
    const c = validateCsp(csp);
    const list = (key, fallback) => (c[key]?.length ? c[key].join(" ") : fallback);
    const resources = c.resourceDomains?.length ? " " + c.resourceDomains.join(" ") : "";
    return [
        "default-src 'none'",
        `script-src 'self' 'unsafe-inline'${resources}`,
        `style-src 'self' 'unsafe-inline'${resources}`,
        `img-src 'self' data:${resources}`,
        `font-src 'self'${resources}`,
        `media-src 'self' data:${resources}`,
        `connect-src ${list("connectDomains", "'none'")}`,
        `frame-src ${list("frameDomains", "'none'")}`,
        `base-uri ${list("baseUriDomains", "'self'")}`,
        "object-src 'none'",
        "form-action 'none'",
        `frame-ancestors ${frameAncestors.join(" ")}`,
    ].join("; ");
}

function proxyPage(hostOrigins, csp) {
    const attr = (v) => JSON.stringify(v).replaceAll("&", "&amp;").replaceAll('"', "&quot;").replaceAll("<", "&lt;");
    return `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="mcp-host-origins" content="${attr(hostOrigins)}">
<meta name="mcp-csp" content="${attr(csp)}">
<title>MCP Apps sandbox</title>
<style>html,body{margin:0;padding:0;height:100%;overflow:hidden;background:transparent}iframe{display:block;border:0;width:100%;height:100%}</style>
</head>
<body>
<script src="proxy.js"></script>
</body>
</html>
`;
}

/**
 * Starts the sandbox origin. `hostPort` is the canvas server's port: only that
 * origin may frame the proxy, and the proxy only talks to that origin.
 */
export async function startAppsSandbox({ hostPort }) {
    const hostOrigins = [`http://${LOOPBACK}:${hostPort}`, `http://localhost:${hostPort}`];
    let port = 0;

    function send(res, status, body, headers = {}) {
        res.writeHead(status, {
            "Content-Type": "text/plain; charset=utf-8",
            "Content-Security-Policy": "default-src 'none'; frame-ancestors 'none'",
            "X-Content-Type-Options": "nosniff",
            "Referrer-Policy": "no-referrer",
            "Cache-Control": "no-store",
            "Cross-Origin-Resource-Policy": "same-origin",
            ...headers,
        });
        res.end(body);
    }

    async function handle(req, res) {
        const host = req.headers.host;
        if (host !== `${LOOPBACK}:${port}` && host !== `localhost:${port}`) return send(res, 421, "Misdirected request");
        if (req.method !== "GET") return send(res, 405, "Method not allowed");
        const url = new URL(req.url, `http://${host}`);

        if (url.pathname === "/proxy.js") {
            return send(res, 200, await readFile(PROXY_SCRIPT), { "Content-Type": "text/javascript; charset=utf-8" });
        }
        if (url.pathname === "/proxy.html") {
            let csp;
            try {
                csp = validateCsp(url.searchParams.has("csp") ? JSON.parse(url.searchParams.get("csp")) : null);
            } catch (error) {
                return send(res, 400, error instanceof CspError ? error.message : "csp must be JSON.");
            }
            return send(res, 200, proxyPage(hostOrigins, csp), {
                "Content-Type": "text/html; charset=utf-8",
                "Content-Security-Policy": buildCsp(csp, hostOrigins),
                "Cross-Origin-Resource-Policy": "cross-origin",
            });
        }
        return send(res, 404, "Not found");
    }

    const server = createServer((req, res) => {
        handle(req, res).catch(() => (res.headersSent ? res.end() : send(res, 500, "Internal error")));
    });
    await new Promise((ok, fail) => {
        server.once("error", fail);
        server.listen(0, LOOPBACK, () => (server.off("error", fail), ok()));
    });
    port = server.address().port;

    return {
        port,
        url: `http://${LOOPBACK}:${port}/proxy.html`,
        hostOrigins,
        close() {
            return new Promise((ok) => {
                server.close(() => ok());
                server.closeAllConnections();
            });
        },
    };
}
