// Live client: a real MCP client (TypeScript SDK 2.4.0 + ext-tasks) that the
// canvas drives directly. Server-initiated requests (elicitation, sampling) wait
// in `pending` until the person at the canvas answers them; roots come from the
// roots editor. No Copilot SDK dependency, so it runs under plain `node --test`.

import { Client, StreamableHTTPClientTransport } from "@modelcontextprotocol/client";
import { createTaskSessionFromClient } from "@modelcontextprotocol/ext-tasks/client";
import { TASK_PREFERENCES, featureOf, groupTools } from "./features.mjs";

export const ERAS = ["2026-07-28", "2025-11-25"];
export const LOG_LEVELS = ["debug", "info", "notice", "warning", "error", "critical", "alert", "emergency"];
const LOG_LEVEL_META = "io.modelcontextprotocol/logLevel";
const FEED_LIMIT = 300;
const RUN_LIMIT = 50;
export const APP_MIME_TYPE = "text/html;profile=mcp-app";
const CLIENT_INFO = { name: "mcp-showcase-canvas", title: "MCP Showcase canvas (Live client)", version: "1.0.0" };
const CAPABILITIES = {
    elicitation: { form: {}, url: {} },
    sampling: {},
    roots: { listChanged: true },
    // MCP Apps (spec 2026-01-26): the Apps tab renders text/html;profile=mcp-app views.
    extensions: { "io.modelcontextprotocol/ui": { mimeTypes: [APP_MIME_TYPE] } },
};
const NOTIFICATIONS = [
    "notifications/message",
    "notifications/resources/updated",
    "notifications/resources/list_changed",
    "notifications/tools/list_changed",
    "notifications/prompts/list_changed",
];

// The C# SDK 2.4.0 returns a completed task's result without the inner
// resultType: "complete" that ext-tasks 0.2.3's default codec requires
// (docs/canvas.md, "Interop findings"), so results are taken as-is.
const LENIENT_CODEC = { parse: (value) => ({ success: true, value }) };

export class LiveClientError extends Error {
    constructor(code, message) {
        super(message);
        this.code = code;
    }
}

function errorInfo(error) {
    return { name: error?.constructor?.name ?? "Error", code: error?.code, message: error?.message ?? String(error) };
}

/** fetch-based JSON-RPC dispatch that ext-tasks uses for 2026-07-28 task requests. */
export function createRawDispatch(serverUrl, protocolVersion) {
    let nextId = 1;
    return async (request, options = {}) => {
        const id = `tasks-${nextId++}`;
        const params = request.params ?? {};
        const name = params.name ?? params.uri ?? params.taskId;
        const headers = {
            "content-type": "application/json",
            accept: "application/json, text/event-stream",
            "mcp-protocol-version": protocolVersion,
            "mcp-method": request.method,
            ...(name != null ? { "mcp-name": String(name) } : {}),
            ...options.headers,
        };
        const response = await fetch(serverUrl, {
            method: "POST",
            headers,
            body: JSON.stringify({ jsonrpc: "2.0", ...request, id }),
            signal: options.signal,
        });
        const text = await response.text();
        // Errors arrive with HTTP 400 and a JSON-RPC body, so the status isn't checked.
        if ((response.headers.get("content-type") ?? "").includes("text/event-stream")) {
            for (const frame of text.split(/\r?\n\r?\n/)) {
                const data = frame.split(/\r?\n/).filter((l) => l.startsWith("data:")).map((l) => l.slice(5).trimStart()).join("\n");
                if (!data) continue;
                const message = JSON.parse(data);
                if (message.id === id && ("result" in message || "error" in message)) return message;
            }
            throw new Error(`No response for ${request.method} in the event stream`);
        }
        return JSON.parse(text);
    };
}

export function createLiveClient({ serverUrl, onChange = () => {} }) {
    const state = {
        era: null,
        status: "disconnected",
        error: null,
        server: null,
        catalog: null,
        pending: [],
        roots: [{ uri: "file:///tmp", name: "tmp" }],
        logLevel: null,
        subscriptions: [],
        listening: null,
        feed: [],
        runs: [],
    };
    let client = null;
    let tasks = null;
    let listen = null;
    let nextRun = 1;
    let nextPending = 1;
    let nextFeed = 1;
    const controllers = new Map();
    const resolvers = new Map();
    const waiters = new Set();

    function changed() {
        for (const w of waiters) w();
        onChange();
    }

    function feed(kind, method, detail) {
        state.feed.push({ id: nextFeed++, at: Date.now(), kind, method, detail });
        if (state.feed.length > FEED_LIMIT) state.feed.splice(0, state.feed.length - FEED_LIMIT);
        changed();
    }

    function runningRunId() {
        const running = state.runs.filter((r) => r.status === "running" || r.status === "awaiting_input");
        return running.length === 1 ? running[0].id : null;
    }

    function setRunStatus(runId, status) {
        const run = state.runs.find((r) => r.id === runId);
        if (run && (run.status === "running" || run.status === "awaiting_input")) run.status = status;
    }

    // MRTR announces each input round on the run's own progress token just
    // before the round's input requests arrive, which identifies the run when
    // several are in flight. A round can carry several requests, so the claim
    // stays open until all of them are answered.
    function claimExpectingRun() {
        const candidates = state.runs.filter((r) => r.expectingInput && (r.status === "running" || r.status === "awaiting_input"));
        return candidates.length === 1 ? candidates[0].id : null;
    }

    // Parks a server request until answer() resolves it (or its run ends).
    function ask(kind, params, signal) {
        const id = nextPending++;
        const runId = runningRunId() ?? claimExpectingRun();
        const entry = { id, kind, runId, at: Date.now(), params };
        state.pending.push(entry);
        if (runId) setRunStatus(runId, "awaiting_input");
        feed("request", kind === "sampling" ? "sampling/createMessage" : "elicitation/create", { pendingId: id, runId, params });
        return new Promise((resolve, reject) => {
            const done = () => {
                state.pending = state.pending.filter((p) => p.id !== id);
                resolvers.delete(id);
                if (entry.runId && !state.pending.some((p) => p.runId === entry.runId)) {
                    const run = state.runs.find((r) => r.id === entry.runId);
                    if (run) run.expectingInput = false;
                    setRunStatus(entry.runId, "running");
                }
                changed();
            };
            resolvers.set(id, {
                get runId() {
                    return entry.runId;
                },
                resolve: (value) => (done(), resolve(value)),
                reject: (error) => (done(), reject(error)),
            });
            signal?.addEventListener("abort", () => resolvers.get(id)?.reject(new Error("The server cancelled the request.")), { once: true });
        });
    }

    function rootsResult() {
        feed("request", "roots/list", { roots: state.roots, answered: "automatically from the roots editor" });
        return { roots: state.roots.map(({ uri, name }) => (name ? { uri, name } : { uri })) };
    }

    function samplingResult(answer) {
        if (answer.action !== "accept") throw Object.assign(new Error("The user declined the sampling request."), { code: -1 });
        return {
            model: answer.model || "canvas-user",
            role: "assistant",
            content: { type: "text", text: String(answer.text ?? "") },
            stopReason: "endTurn",
        };
    }

    function elicitationResult(answer) {
        const action = ["accept", "decline", "cancel"].includes(answer.action) ? answer.action : "cancel";
        return action === "accept" && answer.content ? { action, content: answer.content } : { action };
    }

    async function onInputRequest(request) {
        if (request.kind === "roots") return rootsResult();
        const answer = await ask(request.kind, request.params);
        return request.kind === "sampling" ? samplingResult(answer) : elicitationResult(answer);
    }

    async function refreshCatalog() {
        if (!client) return;
        const pages = { tools: 0, prompts: 0, resources: 0, templates: 0 };
        async function all(method, key, pageKey) {
            const items = [];
            let cursor;
            do {
                const page = await client[method](cursor ? { cursor } : undefined);
                pages[pageKey]++;
                items.push(...page[key]);
                cursor = page.nextCursor;
            } while (cursor && pages[pageKey] < 50);
            return items;
        }
        const caps = client.getServerCapabilities() ?? {};
        const tools = caps.tools ? await all("listTools", "tools", "tools") : [];
        const prompts = caps.prompts ? await all("listPrompts", "prompts", "prompts") : [];
        const resources = caps.resources ? await all("listResources", "resources", "resources") : [];
        const templates = caps.resources ? await all("listResourceTemplates", "resourceTemplates", "templates") : [];
        state.catalog = { groups: groupTools(tools), prompts, resources, templates, pages };
        changed();
    }

    async function openListen() {
        if (state.era !== "2026-07-28" || !client) return;
        const previous = listen;
        listen = null;
        await previous?.close().catch(() => {});
        try {
            listen = await client.listen({
                toolsListChanged: true,
                promptsListChanged: true,
                resourcesListChanged: true,
                ...(state.subscriptions.length ? { resourceSubscriptions: [...state.subscriptions] } : {}),
            });
            state.listening = listen.honoredFilter ?? true;
            feed("info", "subscriptions/listen", { honoredFilter: listen.honoredFilter });
        } catch (error) {
            state.listening = { error: error.message };
            feed("error", "subscriptions/listen", errorInfo(error));
        }
    }

    async function disconnect() {
        for (const [, controller] of controllers) controller.abort("disconnect");
        for (const [, r] of resolvers) r.reject(new Error("Disconnected."));
        const closing = [listen?.close(), tasks?.close(), client?.close()];
        listen = tasks = client = null;
        await Promise.allSettled(closing);
        state.status = "disconnected";
        state.listening = null;
        changed();
    }

    async function connect(era = ERAS[0]) {
        if (!ERAS.includes(era)) throw new LiveClientError("invalid_input", `era must be one of: ${ERAS.join(", ")}`);
        await disconnect();
        state.era = era;
        state.status = "connecting";
        state.error = null;
        state.catalog = null;
        state.server = null;
        state.listening = null;
        changed();
        const modern = era === "2026-07-28";
        const c = new Client(CLIENT_INFO, {
            capabilities: CAPABILITIES,
            versionNegotiation: { mode: modern ? { pin: era } : "legacy" },
        });
        c.setRequestHandler("roots/list", async () => rootsResult());
        c.setRequestHandler("elicitation/create", async (request, ctx) =>
            elicitationResult(await ask("elicitation", request.params, ctx?.signal ?? ctx?.mcpReq?.signal)));
        c.setRequestHandler("sampling/createMessage", async (request, ctx) =>
            samplingResult(await ask("sampling", request.params, ctx?.signal ?? ctx?.mcpReq?.signal)));
        for (const method of NOTIFICATIONS) {
            c.setNotificationHandler(method, async (n) => {
                feed("notification", n.method, n.params ?? {});
                if (n.method.endsWith("/list_changed")) await refreshCatalog().catch((e) => feed("error", "catalog", errorInfo(e)));
            });
        }
        c.fallbackNotificationHandler = async (n) => feed("notification", n.method, n.params ?? {});
        try {
            await c.connect(new StreamableHTTPClientTransport(new URL(serverUrl)));
            client = c;
            if (modern) {
                tasks = createTaskSessionFromClient(c, {
                    endpointId: serverUrl,
                    rawDispatch: createRawDispatch(serverUrl, era),
                    v2RequestFraming: { protocolVersion: era, clientInfo: CLIENT_INFO, clientCapabilities: CAPABILITIES },
                    onInputRequest,
                });
            }
            state.server = {
                protocolVersion: c.getNegotiatedProtocolVersion(),
                era: c.getProtocolEra?.(),
                info: c.getServerVersion(),
                instructions: c.getInstructions(),
                capabilities: c.getServerCapabilities(),
                tasks: tasks ? tasks.capabilities : "not available on 2025-11-25 in this client",
            };
            state.status = "connected";
            feed("info", "initialize", { protocolVersion: state.server.protocolVersion, server: state.server.info });
            await refreshCatalog();
            if (state.logLevel && !modern) await setLogLevel(state.logLevel);
            if (modern) await openListen();
            else for (const uri of state.subscriptions) await c.subscribeResource({ uri }).catch((e) => feed("error", "resources/subscribe", errorInfo(e)));
        } catch (error) {
            state.status = "error";
            state.error = error.message;
            client = tasks = null;
            await c.close().catch(() => {});
            changed();
            throw new LiveClientError("connect_failed", `Couldn't connect to ${serverUrl}: ${error.message}`);
        }
        changed();
        return view();
    }

    function requireClient() {
        if (!client) throw new LiveClientError("not_connected", "The Live client isn't connected. Connect first.");
        return client;
    }

    function finish(run, status, fields) {
        Object.assign(run, { status, endedAt: Date.now() }, fields);
        controllers.delete(run.id);
        for (const [, r] of resolvers) if (r.runId === run.id) r.reject(new Error("The run ended."));
        changed();
    }

    async function callToolWithTask(run, controller) {
        const preference = TASK_PREFERENCES[run.name];
        const execution = await tasks.callTool(run.name, run.args, {
            task: { preference },
            resultCodec: LENIENT_CODEC,
            signal: controller.signal,
            ...(run.meta ? { metadata: run.meta } : {}),
        });
        if (execution.kind === "task") {
            run.task = { taskId: execution.handle.taskId, status: "working", preference };
            controller.signal.addEventListener("abort", () => void execution.cancel().catch(() => {}), { once: true });
            changed();
        }
        const { outcome } = await execution.settle({
            onEvent: (event) => {
                if (event.type !== "task") return;
                const t = event.task;
                run.task = { ...run.task, taskId: t.taskId, status: t.status, statusMessage: t.statusMessage, pollInterval: t.pollInterval };
                // With several runs in flight, ask() can't tell whose request it is; a task
                // reporting input_required claims the one unattributed request.
                const orphans = state.pending.filter((p) => p.runId == null);
                if (t.status === "input_required" && orphans.length === 1) {
                    orphans[0].runId = run.id;
                    setRunStatus(run.id, "awaiting_input");
                }
                feed("task", "tasks/get", { runId: run.id, taskId: t.taskId, status: t.status, statusMessage: t.statusMessage });
            },
        });
        if (outcome.status === "completed") return outcome.result;
        if (outcome.status === "cancelled") throw Object.assign(new Error("The task was cancelled."), { cancelled: true });
        throw outcome.error;
    }

    async function execute(run, controller) {
        const c = requireClient();
        const options = {
            signal: controller.signal,
            timeout: 120_000,
            resetTimeoutOnProgress: true,
            onprogress: (p) => {
                run.progress.push({ at: Date.now(), progress: p.progress, total: p.total, message: p.message });
                if (typeof p.message === "string" && p.message.startsWith("Fulfilling input required")) run.expectingInput = true;
                feed("progress", "notifications/progress", { runId: run.id, ...p });
            },
        };
        switch (run.kind) {
            case "tool":
                if (tasks && TASK_PREFERENCES[run.name]) return callToolWithTask(run, controller);
                return c.callTool({ name: run.name, arguments: run.args, ...(run.meta ? { _meta: run.meta } : {}) }, options);
            case "prompt":
                return c.getPrompt({ name: run.name, arguments: run.args }, options);
            case "resource":
                return c.readResource({ uri: run.name }, options);
            case "ping":
                return c.ping(options);
            default:
                throw new LiveClientError("invalid_input", `Unknown run kind '${run.kind}'.`);
        }
    }

    /** Starts a run and returns it immediately; `waitFor` resolves when it ends or needs input. */
    function run(kind, name, args = {}) {
        requireClient();
        if (typeof name !== "string" || (!name && kind !== "ping")) throw new LiveClientError("invalid_input", "name is required.");
        if (args === null || typeof args !== "object" || Array.isArray(args)) throw new LiveClientError("invalid_input", "args must be an object.");
        const modernLogLevel = state.era === "2026-07-28" && state.logLevel && kind === "tool";
        const entry = {
            id: nextRun++,
            kind,
            name,
            args,
            feature: kind === "tool" ? featureOf(name)?.id ?? "other" : kind,
            meta: modernLogLevel ? { [LOG_LEVEL_META]: state.logLevel } : undefined,
            status: "running",
            startedAt: Date.now(),
            progress: [],
            task: null,
            result: null,
            error: null,
        };
        state.runs.push(entry);
        if (state.runs.length > RUN_LIMIT) state.runs.splice(0, state.runs.length - RUN_LIMIT);
        const controller = new AbortController();
        controllers.set(entry.id, controller);
        changed();
        execute(entry, controller).then(
            (result) => finish(entry, result?.isError ? "error" : "done", { result }),
            (error) => {
                const cancelled = controller.signal.aborted || error?.cancelled;
                finish(entry, cancelled ? "cancelled" : "error", { error: errorInfo(error) });
                if (cancelled) feed("cancel", "notifications/cancelled", { runId: entry.id, reason: String(controller.signal.reason ?? "cancelled") });
            },
        );
        return entry;
    }

    function waitFor(runId, timeoutMs = 15_000) {
        return new Promise((resolve) => {
            const check = () => {
                const r = state.runs.find((x) => x.id === runId);
                if (!r || (r.status !== "running")) return finish(), resolve(r ?? null);
            };
            const timer = setTimeout(() => (finish(), resolve(state.runs.find((x) => x.id === runId) ?? null)), timeoutMs);
            const finish = () => (clearTimeout(timer), waiters.delete(check));
            waiters.add(check);
            check();
        });
    }

    function cancel(runId) {
        const controller = controllers.get(Number(runId));
        if (!controller) throw new LiveClientError("not_found", `No running run ${runId}.`);
        controller.abort("Cancelled from the canvas");
        return { runId: Number(runId), cancelled: true };
    }

    function answer(pendingId, response) {
        const r = resolvers.get(Number(pendingId));
        if (!r) throw new LiveClientError("not_found", `No pending request ${pendingId}.`);
        if (!response || typeof response !== "object") throw new LiveClientError("invalid_input", "response must be an object.");
        feed("response", "answer", { pendingId: Number(pendingId), action: response.action });
        r.resolve(response);
        return { pendingId: Number(pendingId), answered: true };
    }

    async function setRoots(roots) {
        if (!Array.isArray(roots) || roots.some((r) => !r || typeof r.uri !== "string" || !r.uri.startsWith("file://"))) {
            throw new LiveClientError("invalid_input", "roots must be an array of { uri: 'file://…', name? }.");
        }
        state.roots = roots.map(({ uri, name }) => ({ uri, ...(name ? { name: String(name) } : {}) }));
        changed();
        if (client && state.era !== "2025-11-25") {
            // 2026-07-28 is stateless: there is no roots/list_changed; the server asks roots/list when it needs them.
            feed("info", "notifications/roots/list_changed", { sent: false, reason: `Not part of protocol ${state.era}; the server requests roots/list on demand.` });
        } else if (client) {
            try {
                await client.sendRootsListChanged();
                feed("notification", "notifications/roots/list_changed", { sent: true, roots: state.roots.length });
            } catch (error) {
                feed("error", "notifications/roots/list_changed", errorInfo(error));
            }
        }
        return state.roots;
    }

    async function setLogLevel(level) {
        if (level !== null && !LOG_LEVELS.includes(level)) throw new LiveClientError("invalid_input", `level must be one of: ${LOG_LEVELS.join(", ")}`);
        state.logLevel = level;
        changed();
        if (level && client && state.era === "2025-11-25") {
            await client.setLoggingLevel(level);
            feed("info", "logging/setLevel", { level });
        } else if (level) {
            feed("info", "logLevel", { level, note: `Sent as _meta "${LOG_LEVEL_META}" on each tools/call` });
        }
        return level;
    }

    async function subscribe(uri) {
        if (typeof uri !== "string" || !uri) throw new LiveClientError("invalid_input", "uri is required.");
        if (!state.subscriptions.includes(uri)) state.subscriptions.push(uri);
        changed();
        if (state.era === "2025-11-25") {
            await requireClient().subscribeResource({ uri });
            feed("info", "resources/subscribe", { uri });
        } else await openListen();
        return state.subscriptions;
    }

    async function unsubscribe(uri) {
        state.subscriptions = state.subscriptions.filter((u) => u !== uri);
        changed();
        if (state.era === "2025-11-25") {
            await requireClient().unsubscribeResource({ uri });
            feed("info", "resources/unsubscribe", { uri });
        } else await openListen();
        return state.subscriptions;
    }

    async function complete(ref, argument, context) {
        const result = await requireClient().complete({ ref, argument, ...(context ? { context } : {}) });
        return result.completion;
    }

    function catalogTool(name) {
        return state.catalog?.groups.flatMap((g) => g.tools).find((t) => t.name === name) ?? null;
    }

    /** Reads a ui:// resource for the Apps tab and checks it's an MCP App view. */
    async function readApp(uri) {
        const c = requireClient();
        if (typeof uri !== "string" || !uri.startsWith("ui://")) throw new LiveClientError("invalid_input", "uri must be a ui:// resource.");
        const result = await c.readResource({ uri });
        const content = result.contents?.find((x) => x.uri === uri) ?? result.contents?.[0];
        if (!content || content.mimeType !== APP_MIME_TYPE) {
            throw new LiveClientError("invalid_input", `${uri} isn't an MCP App view (mimeType ${JSON.stringify(content?.mimeType ?? null)}, expected ${APP_MIME_TYPE}).`);
        }
        const html = typeof content.text === "string" ? content.text : Buffer.from(content.blob ?? "", "base64").toString("utf8");
        const listed = state.catalog?.resources.find((r) => r.uri === uri);
        // Content-level _meta.ui wins over the listing's, per the spec.
        const ui = { ...(listed?._meta?.ui ?? {}), ...(content._meta?.ui ?? {}) };
        feed("app", "resources/read", { uri, mimeType: content.mimeType, bytes: html.length, ui });
        return { uri, mimeType: content.mimeType, html, ui };
    }

    /**
     * Calls a tool on behalf of the Apps tab and waits for its result. `from`
     * is "host" when the person picks the tool (as an agent would), or "view"
     * when the rendered app asks; a view may only call tools whose
     * _meta.ui.visibility includes "app" (default ["model", "app"]).
     */
    async function callForApp(name, args = {}, { from = "view", timeoutMs = 60_000 } = {}) {
        requireClient();
        const tool = catalogTool(name);
        if (!tool) throw new LiveClientError("not_found", `The server doesn't list a tool named '${name}'.`);
        const visibility = tool._meta?.ui?.visibility ?? ["model", "app"];
        if (from === "view" && !visibility.includes("app")) {
            feed("error", "tools/call", { from, name, rejected: `visibility ${JSON.stringify(visibility)} excludes "app"` });
            throw new LiveClientError("forbidden", `The view can't call '${name}': its visibility is ${JSON.stringify(visibility)}.`);
        }
        if (from === "host" && !visibility.includes("model")) {
            throw new LiveClientError("forbidden", `'${name}' is app-only (visibility ${JSON.stringify(visibility)}); only its view can call it.`);
        }
        const entry = run("tool", name, args);
        entry.from = from === "view" ? "app" : "host";
        const done = await waitFor(entry.id, timeoutMs);
        if (done.status === "done" || (done.status === "error" && done.result)) return done.result;
        if (done.status === "running" || done.status === "awaiting_input") {
            throw new LiveClientError("timeout", `'${name}' is still ${done.status} after ${timeoutMs} ms; see run ${done.id} in the Client tab.`);
        }
        throw new LiveClientError(done.status === "cancelled" ? "cancelled" : "tool_failed", done.error?.message ?? `'${name}' ${done.status}.`);
    }

    /** resources/read on behalf of a rendered view, tracked as a run like its tool calls. */
    async function readForApp(uri, { timeoutMs = 30_000 } = {}) {
        requireClient();
        if (typeof uri !== "string" || !uri) throw new LiveClientError("invalid_input", "uri is required.");
        const entry = run("resource", uri);
        entry.from = "app";
        const done = await waitFor(entry.id, timeoutMs);
        if (done.status === "done") return done.result;
        throw new LiveClientError("tool_failed", done.error?.message ?? `resources/read ${uri} ${done.status}.`);
    }

    function clearFeed() {
        state.feed = [];
        state.runs = state.runs.filter((r) => r.status === "running" || r.status === "awaiting_input");
        changed();
    }

    function view() {
        return {
            ...state,
            pending: state.pending.map(({ id, kind, runId, at, params }) => ({ id, kind, runId, at, params })),
            eras: ERAS,
            logLevels: LOG_LEVELS,
            serverUrl,
        };
    }

    return { connect, disconnect, refreshCatalog, run, waitFor, cancel, answer, setRoots, setLogLevel, subscribe, unsubscribe, complete, readApp, callForApp, readForApp, clearFeed, view };
}

const SUMMARY_TEXT_LIMIT = 2000;

/** A compact, agent-friendly view of a run (no base64 payloads). */
export function summarizeRun(run, pending = []) {
    if (!run) return null;
    const content = (run.result?.content ?? run.result?.messages?.map((m) => m.content) ?? run.result?.contents ?? []).map((c) =>
        c.type === "text" || typeof c.text === "string"
            ? { type: c.type ?? "text", text: String(c.text).slice(0, SUMMARY_TEXT_LIMIT) }
            : { type: c.type ?? "resource", mimeType: c.mimeType, uri: c.uri ?? c.resource?.uri },
    );
    return {
        runId: run.id,
        kind: run.kind,
        name: run.name,
        feature: run.feature,
        status: run.status,
        isError: run.result?.isError ?? undefined,
        content,
        structuredContent: run.result?.structuredContent,
        task: run.task ?? undefined,
        progress: run.progress.length ? run.progress.at(-1) : undefined,
        error: run.error ?? undefined,
        awaitingInput: pending.filter((p) => p.runId === run.id).map((p) => ({ pendingId: p.id, kind: p.kind, message: p.params?.message })),
    };
}

async function ensureConnected(lc, era) {
    const v = lc.view();
    if (v.status !== "connected" || (era && v.era !== era)) await lc.connect(era ?? v.era ?? ERAS[0]);
}

export async function listDemos(lc) {
    await ensureConnected(lc);
    const v = lc.view();
    return {
        era: v.era,
        features: v.catalog.groups.map((g) => ({
            feature: g.id,
            label: g.label,
            doc: g.doc ? `docs/copilot-behavior/${g.doc}` : null,
            tools: g.tools.map((t) => ({ name: t.name, description: t.description })),
        })),
        prompts: v.catalog.prompts.map((p) => ({ name: p.name, arguments: p.arguments?.map((a) => a.name) ?? [] })),
        resources: [...v.catalog.resources.map((r) => r.uri), ...v.catalog.templates.map((t) => t.uriTemplate)],
    };
}

export async function runDemo(lc, input, { waitMs = 15_000 } = {}) {
    const { name, kind = "tool", args = {}, era } = input ?? {};
    if (!["tool", "prompt", "resource"].includes(kind)) throw new LiveClientError("invalid_input", "kind must be tool, prompt or resource.");
    if (era && !ERAS.includes(era)) throw new LiveClientError("invalid_input", `era must be one of: ${ERAS.join(", ")}`);
    await ensureConnected(lc, era);
    const started = lc.run(kind, name, args);
    const run = await lc.waitFor(started.id, waitMs);
    return { era: lc.view().era, ...summarizeRun(run, lc.view().pending) };
}
