// Apps view (#98): the canvas as an MCP Apps host, per the MCP Apps spec
// 2026-01-26 (https://github.com/modelcontextprotocol/ext-apps/blob/main/specification/2026-01-26/apps.mdx).
// A view's HTML runs two frames deep: an outer proxy iframe on a separate
// loopback origin (lib/apps-sandbox.mjs, sandbox/proxy.js) and an inner srcdoc
// iframe with an opaque origin. This file is the host side of the bridge: it
// answers the view's JSON-RPC over postMessage and proxies tool calls and
// resource reads through the Live client.

import { el, fill, api } from "./client.js";

export const SPEC_VERSION = "2026-01-26";
const HOST_INFO = { name: "mcp-showcase-canvas", version: "1.0.0" };
const OUTER_SANDBOX = "allow-scripts allow-same-origin";
const MAX_HEIGHT = 800;
const TEARDOWN_WAIT_MS = 2000;
const PROXY_TIMEOUT_MS = 8000;
const LOG_LIMIT = 200;
// Spec methods this host doesn't implement, and why (docs/canvas.md, "Apps").
const UNSUPPORTED = {
    "ui/open-link": "The canvas has no API to open links in the user's browser.",
    "ui/message": "The canvas can't post messages into the Copilot conversation.",
    "ui/update-model-context": "The canvas can't add context to the agent's model.",
};

const time = (at) => new Date(at).toLocaleTimeString([], { hour12: false });
const short = (v) => {
    const s = JSON.stringify(v);
    return s == null ? "" : s.length > 160 ? s.slice(0, 157) + "…" : s;
};

function allTools(view) {
    return view?.catalog?.groups.flatMap((g) => g.tools) ?? [];
}

/** ui:// resources plus the tools that launch them (`_meta.ui.resourceUri`). */
export function listApps(view) {
    const tools = allTools(view);
    const uris = new Set((view?.catalog?.resources ?? []).filter((r) => r.uri.startsWith("ui://")).map((r) => r.uri));
    for (const t of tools) if (t._meta?.ui?.resourceUri) uris.add(t._meta.ui.resourceUri);
    return [...uris].map((uri) => {
        const resource = view.catalog.resources.find((r) => r.uri === uri);
        const launchers = tools.filter((t) => t._meta?.ui?.resourceUri === uri && (t._meta.ui.visibility ?? ["model", "app"]).includes("model"));
        const appOnly = tools.filter((t) => (t._meta?.ui?.visibility ?? ["model", "app"]).join() === "app");
        return { uri, resource, launchers, appOnly };
    });
}

function exampleArgs(tool) {
    const out = {};
    for (const [name, prop] of Object.entries(tool?.inputSchema?.properties ?? {})) {
        if (prop.default !== undefined) out[name] = prop.default;
        else if (Array.isArray(prop.examples) && prop.examples.length) out[name] = prop.examples[0];
    }
    return out;
}

export function mountApps(panel) {
    let view = null;
    let sandboxPort = null;
    let selected = null;
    let session = null;
    // Sessions whose frame still exists, including one that's being torn down.
    const live = new Set();
    let ignored = 0;
    const log = [];

    const status = el("p", { class: "muted", role: "status" });
    const list = el("ul", { class: "lc-list apps-list" });
    const detail = el("div", { class: "apps-detail" });
    const stage = el("div", { class: "apps-stage" }, el("p", { class: "muted" }, "Pick an app and run its tool to render the view here."));
    const stageBar = el("div", { class: "row apps-stage-bar" });
    const security = el("dl", { class: "apps-facts" });
    const logList = el("ol", { class: "lc-feed apps-log", "aria-live": "off" });

    fill(panel, el("div", { class: "lc apps" },
        el("div", { class: "lc-toolbar" },
            el("h2", {}, "Apps"),
            el("span", { class: "muted" }, `Host for MCP Apps views, spec ${SPEC_VERSION}`),
            el("span", { class: "spacer" }),
            status),
        el("div", { class: "lc-grid" },
            el("nav", { class: "lc-catalog", "aria-label": "MCP App views" }, el("h3", {}, "Views"), list),
            el("div", { class: "lc-main" }, detail, el("div", { class: "box" }, stageBar, stage)),
            el("div", { class: "lc-side" },
                el("details", { class: "box", open: true }, el("summary", {}, "Isolation"), security),
                el("details", { class: "box", open: true }, el("summary", {}, "Bridge messages"), logList)))));

    function addLog(dir, method, detail, kind = "") {
        log.push({ at: Date.now(), dir, method, detail, kind });
        if (log.length > LOG_LIMIT) log.splice(0, log.length - LOG_LIMIT);
        fill(logList, log.slice().reverse().map((e) =>
            el("li", { class: e.kind === "error" ? "feed-error" : null },
                el("span", { class: "muted" }, time(e.at), " "),
                el("strong", {}, e.dir === "in" ? "view → host " : e.dir === "out" ? "host → view " : "host "),
                el("code", {}, e.method), e.detail === undefined ? null : el("div", { class: "code" }, short(e.detail)))));
    }

    function sandboxOrigin() {
        return sandboxPort ? `${location.protocol}//${location.hostname}:${sandboxPort}` : null;
    }

    function renderSecurity() {
        const csp = session?.csp;
        const declared = csp && Object.keys(csp).length ? Object.entries(csp).map(([k, v]) => `${k}: ${v.join(" ")}`).join("; ") : "none declared (spec default policy)";
        fill(security,
            el("dt", {}, "Canvas origin"), el("dd", {}, el("code", {}, location.origin)),
            el("dt", {}, "Sandbox origin"), el("dd", {}, el("code", {}, sandboxOrigin() ?? "unavailable")),
            el("dt", {}, "Proxy iframe"), el("dd", {}, el("code", {}, `sandbox="${OUTER_SANDBOX}"`)),
            el("dt", {}, "View iframe"), el("dd", {}, el("code", {}, 'sandbox="allow-scripts"'), " (opaque origin)"),
            el("dt", {}, "ui.csp"), el("dd", {}, declared),
            el("dt", {}, "Permissions"), el("dd", {}, "none granted"),
            el("dt", {}, "Ignored messages"), el("dd", {}, String(ignored)));
    }

    function renderList() {
        const apps = listApps(view);
        if (view?.status !== "connected") {
            fill(list, el("li", { class: "muted" }, "Not connected."));
            return;
        }
        if (!apps.length) return fill(list, el("li", { class: "muted" }, "The server lists no ui:// views."));
        fill(list, apps.map((a) => el("li", {},
            el("button", { type: "button", class: "link", "aria-current": a.uri === selected ? "true" : null, onclick: () => select(a.uri) }, a.resource?.name ?? a.uri),
            el("div", { class: "hint" }, el("code", {}, a.uri)))));
    }

    function renderDetail() {
        if (view?.status !== "connected") {
            fill(detail, el("div", { class: "dialog" },
                el("p", {}, "The Apps tab uses the Live client to read views and call tools."),
                el("button", { type: "button", class: "primary", onclick: () => api("connect", { era: view?.eras?.[0] ?? "2026-07-28" }).catch((e) => setStatus(e.message, true)) }, "Connect")));
            return;
        }
        const app = listApps(view).find((a) => a.uri === selected);
        if (!app) return fill(detail, el("p", { class: "muted" }, "Pick a view."));
        const launcher = app.launchers[0];
        const argsBox = el("textarea", { rows: 3, id: "apps-args", "aria-describedby": "apps-args-hint", value: JSON.stringify(exampleArgs(launcher)) });
        const runs = (view.runs ?? []).filter((r) => r.kind === "tool" && app.launchers.some((t) => t.name === r.name) && r.status === "done").slice(-5).reverse();
        fill(detail, el("div", { class: "lc-detail" },
            el("h2", {}, app.resource?.title ?? app.resource?.name ?? app.uri),
            app.resource?.description ? el("p", {}, app.resource.description) : null,
            el("div", { class: "chip-row" },
                el("span", { class: "chip" }, app.resource?.mimeType ?? "mimeType unlisted"),
                app.launchers.map((t) => el("span", { class: "chip", title: "Launches this view (visible to the model)" }, `tool: ${t.name}`)),
                app.appOnly.map((t) => el("span", { class: "chip", title: 'visibility ["app"]: only the view can call it' }, `app-only: ${t.name}`))),
            launcher ? el("div", { class: "form" },
                el("div", { class: "field" },
                    el("label", { for: "apps-args" }, `${launcher.name} arguments (JSON)`),
                    argsBox,
                    el("div", { class: "hint", id: "apps-args-hint" }, launcher.description ?? "")),
                el("div", { class: "row" },
                    el("button", { type: "button", class: "primary", onclick: () => launch(app, launcher, argsBox.value) }, `Run ${launcher.name} and render`),
                    el("button", { type: "button", onclick: () => launch(app, null, null) }, "Render without a tool call"))) :
                el("div", { class: "row" }, el("button", { type: "button", class: "primary", onclick: () => launch(app, null, null) }, "Render")),
            runs.length ? el("div", {},
                el("h3", {}, "Render an earlier result"),
                el("ul", { class: "lc-list" }, runs.map((r) => el("li", {},
                    el("button", { type: "button", class: "link", onclick: () => renderRun(app, r) }, `Run ${r.id}: ${r.name} ${short(r.args)}`))))) : null));
    }

    function setStatus(text, error = false) {
        status.textContent = text;
        status.className = error ? "error" : "muted";
    }

    function select(uri) {
        selected = uri;
        renderList();
        renderDetail();
    }

    function launch(app, tool, argsText) {
        let args = {};
        if (tool) {
            try {
                args = JSON.parse(argsText || "{}");
                if (!args || typeof args !== "object" || Array.isArray(args)) throw new Error("Arguments must be a JSON object.");
            } catch (e) {
                return setStatus(e.message, true);
            }
        }
        // Spec "UI Initialization": the tool call and the view's load run in parallel.
        const result = tool ? api("app-launch", { name: tool.name, args }) : null;
        result?.catch(() => {});
        return open(app, tool, args, result);
    }

    function renderRun(app, run) {
        const tool = allTools(view).find((t) => t.name === run.name);
        return open(app, tool, run.args, Promise.resolve(run.result));
    }

    async function open(app, tool, args, result) {
        const origin = sandboxOrigin();
        if (!origin) return setStatus("The sandbox origin isn't available.", true);
        await teardown("replaced");
        setStatus(`Reading ${app.uri}…`);
        let resource;
        try {
            resource = await api("app-read", { uri: app.uri });
        } catch (e) {
            return setStatus(e.message, true);
        }
        addLog("host", "resources/read", { uri: app.uri, mimeType: resource.mimeType, bytes: resource.html.length });

        const frame = el("iframe", {
            class: "apps-frame",
            title: `${app.resource?.name ?? app.uri} (MCP App)`,
            sandbox: OUTER_SANDBOX,
            referrerpolicy: "no-referrer",
            src: `${origin}/proxy.html?csp=${encodeURIComponent(JSON.stringify(resource.csp))}`,
        });
        if (resource.ui?.prefersBorder) frame.classList.add("bordered");
        const s = {
            app, tool, args, result, frame, origin,
            csp: resource.csp,
            html: resource.html,
            initialized: false,
            ready: false,
            nextId: 1,
            waiting: new Map(),
            closed: false,
        };
        session = s;
        live.add(s);
        fill(stage, frame);
        fill(stageBar,
            el("strong", {}, app.resource?.name ?? app.uri),
            el("span", { class: "muted", id: "apps-state" }, "Loading the sandbox proxy…"),
            el("span", { class: "spacer" }),
            el("button", { type: "button", onclick: () => teardown("closed by the user") }, "Close view"));
        renderSecurity();
        setStatus("");
        s.proxyTimer = setTimeout(() => {
            if (!s.ready && session === s) setPhase(s, "The sandbox proxy didn't start.", true);
        }, PROXY_TIMEOUT_MS);
    }

    function setPhase(s, text, error = false) {
        if (session !== s) return;
        const node = stageBar.querySelector("#apps-state");
        if (node) {
            node.textContent = text;
            node.className = error ? "error" : "muted";
        }
    }

    function post(s, message) {
        s.frame.contentWindow?.postMessage(message, s.origin);
        if (message.method) addLog("out", message.method, message.params);
        else addLog("out", `response #${message.id}`, message.error ?? message.result, message.error ? "error" : "");
    }

    const respond = (s, id, result) => post(s, { jsonrpc: "2.0", id, result });
    const fail = (s, id, code, message) => post(s, { jsonrpc: "2.0", id, error: { code, message } });

    function request(s, method, params, timeoutMs) {
        const id = `host-${s.nextId++}`;
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => (s.waiting.delete(id), reject(new Error(`${method} timed out`))), timeoutMs);
            s.waiting.set(id, { resolve: (v) => (clearTimeout(timer), resolve(v)), reject: (e) => (clearTimeout(timer), reject(e)) });
            post(s, { jsonrpc: "2.0", id, method, params });
        });
    }

    function initializeResult(s) {
        const dark = matchMedia("(prefers-color-scheme: dark)").matches;
        return {
            protocolVersion: SPEC_VERSION,
            hostInfo: HOST_INFO,
            hostCapabilities: {
                serverTools: {},
                serverResources: {},
                logging: {},
                sandbox: { csp: s.csp, permissions: {} },
            },
            hostContext: {
                theme: dark ? "dark" : "light",
                displayMode: "inline",
                availableDisplayModes: ["inline"],
                containerDimensions: { width: stage.clientWidth, maxHeight: MAX_HEIGHT },
                locale: navigator.language,
                timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
                platform: "web",
                ...(s.tool ? { toolInfo: { tool: s.tool } } : {}),
            },
        };
    }

    // Spec: nothing goes to the view before ui/notifications/initialized; then
    // tool-input exactly once, then tool-result (or tool-cancelled).
    async function deliverTool(s) {
        if (!s.tool) return;
        post(s, { jsonrpc: "2.0", method: "ui/notifications/tool-input", params: { arguments: s.args } });
        setPhase(s, `Waiting for ${s.tool.name}…`);
        try {
            const result = await s.result;
            if (session !== s) return;
            post(s, { jsonrpc: "2.0", method: "ui/notifications/tool-result", params: result });
            setPhase(s, result?.isError ? `${s.tool.name} returned an error result.` : "Interactive.");
        } catch (e) {
            if (session !== s) return;
            post(s, { jsonrpc: "2.0", method: "ui/notifications/tool-cancelled", params: { reason: e.message } });
            setPhase(s, `${s.tool.name} failed: ${e.message}`, true);
        }
    }

    async function onRequest(s, msg) {
        const { id, method, params = {} } = msg;
        switch (method) {
            case "ui/initialize":
                s.appInfo = params.appInfo;
                return respond(s, id, initializeResult(s));
            case "ping":
                return respond(s, id, {});
            case "ui/request-display-mode":
                return respond(s, id, { mode: "inline" });
            case "tools/call":
                try {
                    return respond(s, id, await api("app-call", { name: params.name, args: params.arguments ?? {} }));
                } catch (e) {
                    return fail(s, id, -32000, e.message);
                }
            case "resources/read":
                try {
                    return respond(s, id, await api("app-resource", { uri: params.uri }));
                } catch (e) {
                    return fail(s, id, -32000, e.message);
                }
            default:
                return fail(s, id, -32601, UNSUPPORTED[method] ? `${method} isn't supported by this host. ${UNSUPPORTED[method]}` : `Method not found: ${method}`);
        }
    }

    function onNotification(s, msg) {
        const { method, params = {} } = msg;
        switch (method) {
            case "ui/notifications/initialized":
                if (s.initialized) return;
                s.initialized = true;
                setPhase(s, "Initialized.");
                return void deliverTool(s);
            case "ui/notifications/size-changed": {
                const h = Number(params.height);
                if (Number.isFinite(h) && h > 0) s.frame.style.height = `${Math.min(Math.ceil(h), MAX_HEIGHT)}px`;
                return;
            }
            default:
                return;
        }
    }

    window.addEventListener("message", (event) => {
        if (live.size === 0) return;
        // Only a proxy iframe we created, on the sandbox origin, may talk to the host.
        const s = [...live].find((x) => event.source === x.frame.contentWindow);
        if (!s || s.closed || event.origin !== s.origin) {
            ignored++;
            renderSecurity();
            return;
        }
        const msg = event.data;
        if (!msg || typeof msg !== "object" || msg.jsonrpc !== "2.0") return;

        if (msg.method === "ui/notifications/sandbox-proxy-ready") {
            if (s.ready) return;
            s.ready = true;
            clearTimeout(s.proxyTimer);
            addLog("in", msg.method);
            setPhase(s, "Loading the view…");
            // csp is informative here: the proxy's response header already enforces it.
            return post(s, { jsonrpc: "2.0", method: "ui/notifications/sandbox-resource-ready", params: { html: s.html, csp: s.csp } });
        }
        if (typeof msg.method === "string" && msg.method.startsWith("ui/notifications/sandbox-")) return;

        if (msg.method) {
            addLog("in", msg.method, msg.params);
            if ("id" in msg) return void onRequest(s, msg);
            return onNotification(s, msg);
        }
        if ("id" in msg && s.waiting.has(msg.id)) {
            addLog("in", `response #${msg.id}`, msg.error ?? msg.result, msg.error ? "error" : "");
            const w = s.waiting.get(msg.id);
            s.waiting.delete(msg.id);
            return msg.error ? w.reject(new Error(msg.error.message)) : w.resolve(msg.result);
        }
    });

    // Spec "Cleanup": ui/resource-teardown, wait briefly for the reply, then remove.
    async function teardown(reason) {
        const s = session;
        if (!s) return;
        session = null;
        clearTimeout(s.proxyTimer);
        if (s.initialized) {
            try {
                await request(s, "ui/resource-teardown", { reason }, TEARDOWN_WAIT_MS);
            } catch (e) {
                addLog("host", "ui/resource-teardown", e.message, "error");
            }
        }
        s.closed = true;
        live.delete(s);
        for (const [, w] of s.waiting) w.reject(new Error("Torn down"));
        s.frame.remove();
        fill(stageBar);
        fill(stage, el("p", { class: "muted" }, `View closed (${reason}).`));
        renderSecurity();
    }

    renderSecurity();
    return {
        setSandboxPort(port) {
            sandboxPort = port;
            renderSecurity();
        },
        update(next) {
            const wasConnected = view?.status === "connected";
            view = next;
            if (!selected) selected = listApps(view)[0]?.uri ?? null;
            if (wasConnected && view.status !== "connected") void teardown("Live client disconnected");
            renderList();
            // Keep the argument box's text while streamed updates arrive.
            const box = detail.querySelector("#apps-args");
            const text = box?.value;
            const focused = document.activeElement === box;
            renderDetail();
            const fresh = detail.querySelector("#apps-args");
            if (fresh && text !== undefined) fresh.value = text;
            if (fresh && focused) fresh.focus();
        },
    };
}
