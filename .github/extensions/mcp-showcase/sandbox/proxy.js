// MCP Apps sandbox proxy (spec 2026-01-26). Runs on the sandbox origin, never
// the canvas origin. It tells the host it's ready, loads the view's HTML into
// an inner srcdoc iframe on the host's "sandbox-resource-ready", and relays
// JSON-RPC both ways except the reserved ui/notifications/sandbox-* messages.
// The CSP is this page's response header, which the srcdoc iframe inherits, so
// it's fixed when the host loads the proxy URL; a csp field in the message
// can't loosen it.
(() => {
    "use strict";
    if (window.parent === window) return;

    const meta = (name) => JSON.parse(document.querySelector(`meta[name="${name}"]`).content);
    const HOST_ORIGINS = meta("mcp-host-origins");
    const RESERVED = "ui/notifications/sandbox-";
    // The view gets an opaque origin: scripts only, no same-origin, forms,
    // popups, modals or top navigation.
    const INNER_SANDBOX = "allow-scripts";

    let hostOrigin = null;
    let inner = null;

    const isMessage = (d) => d !== null && typeof d === "object" && !Array.isArray(d) && d.jsonrpc === "2.0";
    const reserved = (d) => typeof d.method === "string" && d.method.startsWith(RESERVED);

    function load(params) {
        if (inner || typeof params?.html !== "string") return;
        inner = document.createElement("iframe");
        inner.setAttribute("sandbox", INNER_SANDBOX);
        inner.setAttribute("title", "MCP App view");
        inner.setAttribute("referrerpolicy", "no-referrer");
        inner.srcdoc = params.html;
        document.body.append(inner);
    }

    window.addEventListener("message", (event) => {
        const data = event.data;
        if (!isMessage(data)) return;

        if (event.source === window.parent && HOST_ORIGINS.includes(event.origin)) {
            if (hostOrigin === null) {
                if (data.method !== `${RESERVED}resource-ready`) return;
                hostOrigin = event.origin;
                load(data.params);
                return;
            }
            if (event.origin !== hostOrigin || reserved(data)) return;
            inner?.contentWindow?.postMessage(data, "*");
            return;
        }

        if (inner && event.source === inner.contentWindow && hostOrigin) {
            if (reserved(data)) return;
            window.parent.postMessage(data, hostOrigin);
        }
    });

    // targetOrigin filters delivery, so only the real canvas origin receives this.
    // Where the browser exposes the parent origin, skip the ones that can't match.
    const parentOrigin = location.ancestorOrigins?.[0];
    const targets = HOST_ORIGINS.includes(parentOrigin) ? [parentOrigin] : HOST_ORIGINS;
    for (const origin of targets) {
        window.parent.postMessage({ jsonrpc: "2.0", method: `${RESERVED}proxy-ready`, params: {} }, origin);
    }
})();
