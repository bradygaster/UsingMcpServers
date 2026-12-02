// Copilot lens: normalizes the Copilot session's MCP events and the showcase
// server's wire trace (#94) into two lanes, then correlates them. Pure logic,
// no SDK dependency, so it runs under plain `node --test`.

import { DEFAULT_SERVER_NAME } from "./declaration.mjs";

// Copilot app session events that concern MCP servers
// (copilot-sdk/generated/session-events.d.ts).
export const COPILOT_EVENT_TYPES = [
    "session.mcp_servers_loaded",
    "session.mcp_server_status_changed",
    "session.mcp_server_tools_loaded",
    "session.mcp_server_removed",
    "session.mcp_server_needs_reconnect",
    "mcp.tools.list_changed",
    "mcp.prompts.list_changed",
    "mcp.resources.list_changed",
    "tool.execution_start",
    "tool.execution_progress",
    "tool.execution_complete",
    "elicitation.requested",
    "elicitation.completed",
    "sampling.requested",
    "sampling.completed",
    "mcp.oauth_required",
    "mcp.oauth_completed",
    "mcp.headers_refresh_required",
    "mcp.headers_refresh_completed",
];

// The runtime stamps every MCP tools/call with these _meta keys
// (copilot-sdk/types.d.ts, PreMcpToolCallHookOutput).
export const TOOL_CALL_META_KEY = "com.github.copilot/toolCallId";

const DOCS = "https://github.com/bradygaster/UsingMcpServers/blob/main/docs/copilot-behavior/";

// Wire traffic paired with the Copilot event that would surface it. `copilot: []`
// means the host exposes no session event for that traffic at all.
export const FEATURES = [
    { id: "tools", label: "Tool calls", doc: "tools.md", wire: ["tools/call"], copilot: ["tool.execution_start"] },
    { id: "progress", label: "Progress notifications", doc: "progress-and-cancellation.md", wire: ["notifications/progress"], copilot: ["tool.execution_progress"] },
    { id: "elicitation", label: "Elicitation", doc: "elicitation.md", wire: ["elicitation/create"], copilot: ["elicitation.requested"] },
    { id: "sampling", label: "Sampling", doc: "sampling.md", wire: ["sampling/createMessage"], copilot: ["sampling.requested"] },
    { id: "tools-list-changed", label: "tools/list_changed", doc: "dynamic-tools.md", wire: ["notifications/tools/list_changed"], copilot: ["mcp.tools.list_changed"] },
    { id: "prompts-list-changed", label: "prompts/list_changed", doc: "prompts.md", wire: ["notifications/prompts/list_changed"], copilot: ["mcp.prompts.list_changed"] },
    { id: "resources-list-changed", label: "resources/list_changed", doc: "resources.md", wire: ["notifications/resources/list_changed"], copilot: ["mcp.resources.list_changed"] },
    { id: "logging", label: "Logging", doc: "logging.md", wire: ["notifications/message"], copilot: [] },
    { id: "resource-updated", label: "Resource subscriptions", doc: "subscriptions.md", wire: ["notifications/resources/updated"], copilot: [] },
    { id: "roots", label: "Roots", doc: "roots.md", wire: ["roots/list"], copilot: [] },
    { id: "completions", label: "Completions", doc: "completions.md", wire: ["completion/complete"], copilot: [] },
    { id: "cancellation", label: "Cancellation", doc: "progress-and-cancellation.md", wire: ["notifications/cancelled"], copilot: [] },
].map((f) => ({ ...f, doc: DOCS + f.doc }));

// Window for time-only matches, where neither side carries a shared id.
export const TIME_WINDOW_MS = 5000;

const SERVER_TO_CLIENT_REQUESTS = new Set(["elicitation/create", "sampling/createMessage", "roots/list"]);

function belongsTo(event, serverName, toolCalls, requests) {
    const d = event.data ?? {};
    switch (event.type) {
        case "session.mcp_servers_loaded":
            return (d.servers ?? []).some((s) => s.name === serverName);
        case "tool.execution_start":
            return d.mcpServerName === serverName || d.mcpConfigServerName === serverName;
        case "tool.execution_progress":
        case "tool.execution_complete":
            return toolCalls.has(d.toolCallId);
        case "elicitation.requested":
            return d.elicitationSource === serverName || toolCalls.has(d.toolCallId);
        case "elicitation.completed":
        case "sampling.completed":
        case "mcp.oauth_completed":
        case "mcp.headers_refresh_completed":
            return requests.has(d.requestId);
        default:
            return d.serverName === serverName;
    }
}

function copilotSummary(type, d) {
    switch (type) {
        case "session.mcp_servers_loaded":
            return "servers loaded";
        case "session.mcp_server_status_changed":
            return `status: ${d.status}${d.error ? ` (${d.error})` : ""}`;
        case "session.mcp_server_tools_loaded":
            return `${d.toolCount} tools loaded`;
        case "tool.execution_start":
            return `call ${d.mcpToolName ?? d.toolName}`;
        case "tool.execution_progress":
            return d.progressMessage ?? "progress";
        case "tool.execution_complete":
            return d.success ? "call succeeded" : `call failed${d.error?.message ? `: ${d.error.message}` : ""}`;
        case "elicitation.requested":
            return `elicitation (${d.mode ?? "form"}): ${d.message}`;
        case "elicitation.completed":
            return `elicitation ${d.action ?? "completed"}`;
        case "sampling.requested":
            return "sampling requested";
        case "sampling.completed":
            return "sampling completed";
        default:
            return type;
    }
}

/**
 * Stateful Copilot-event normalizer: keeps only events for one MCP server.
 * Follow-up events (progress, complete, *.completed) carry no server name, so
 * they're kept when their toolCallId/requestId was seen on a kept event.
 */
export function createCopilotNormalizer(serverName = DEFAULT_SERVER_NAME) {
    const toolCalls = new Set();
    const requests = new Set();
    let seq = 0;
    return (event) => {
        if (!event || !COPILOT_EVENT_TYPES.includes(event.type)) return null;
        if (!belongsTo(event, serverName, toolCalls, requests)) return null;
        const d = event.data ?? {};
        if (event.type === "tool.execution_start") toolCalls.add(d.toolCallId);
        if (d.requestId && /requested|required$/.test(event.type)) requests.add(d.requestId);
        let summary = copilotSummary(event.type, d);
        if (event.type === "session.mcp_servers_loaded") {
            const s = d.servers.find((x) => x.name === serverName);
            summary = `server loaded${s?.status ? `: ${s.status}` : ""}${s?.error ? ` (${s.error})` : ""}`;
        }
        return {
            lane: "copilot",
            key: `c${++seq}`,
            at: Date.parse(event.timestamp) || Date.now(),
            type: event.type,
            summary,
            toolCallId: d.toolCallId,
            toolName: d.mcpToolName,
            requestId: d.requestId,
            mcpRequestId: d.mcpRequestId == null ? undefined : String(d.mcpRequestId),
        };
    };
}

/** Normalizes one #94 wire-trace event (see docs/canvas.md for its shape). */
export function normalizeWireEvent(event) {
    if (!event || typeof event.seq !== "number") return null;
    const params = event.payload?.params;
    const meta = params?._meta ?? {};
    let summary = `${event.kind} ${event.method ?? ""}`.trim();
    if (event.method === "tools/call" && event.kind === "request" && params?.name) summary += ` ${params.name}`;
    if (event.method === "notifications/progress" && params?.message) summary += `: ${params.message}`;
    // MRTR (2026-07-28): server-to-client requests ride inside the result as inputRequests.
    const inputRequests = Object.values(event.payload?.result?.inputRequests ?? {})
        .map((r) => r?.method)
        .filter((m) => typeof m === "string");
    if (inputRequests.length) summary += ` (input_required: ${inputRequests.join(", ")})`;
    return {
        lane: "wire",
        key: `w${event.seq}`,
        seq: event.seq,
        at: Date.parse(event.timestamp) || Date.now(),
        direction: event.direction,
        kind: event.kind,
        method: event.method,
        id: event.id,
        sessionId: event.sessionId,
        progressToken: event.progressToken ?? (meta.progressToken == null ? undefined : String(meta.progressToken)),
        toolCallId: typeof meta[TOOL_CALL_META_KEY] === "string" ? meta[TOOL_CALL_META_KEY] : undefined,
        toolName: event.method === "tools/call" && event.kind === "request" ? params?.name : undefined,
        inputRequests: inputRequests.length ? inputRequests : undefined,
        summary,
    };
}

/**
 * Correlates both lanes. Pure and order-independent: the two lanes arrive on
 * separate streams, so it reruns over the full (bounded) entry list. Returns
 * entries sorted by time, each with `group` (null when uncorrelated) and
 * `match`, the evidence used: toolCallId, jsonrpc-id, progressToken,
 * requestId, open-call (the only tools/call in flight on that session) or time.
 */
export function correlate(copilotEntries, wireEntries) {
    const all = [...copilotEntries, ...wireEntries]
        .map((e) => ({ ...e, group: null, match: null }))
        .sort((a, b) => a.at - b.at || a.key.localeCompare(b.key));
    const wire = all.filter((e) => e.lane === "wire");
    const copilot = all.filter((e) => e.lane === "copilot");
    const assign = (e, group, match) => {
        if (group && !e.group) Object.assign(e, { group, match });
    };
    const reqKey = (session, direction, id) => `${session ?? ""}|${direction}|${id}`;
    const opposite = (d) => (d === "in" ? "out" : "in");

    // Tool calls: Copilot's toolCallId, echoed in the wire request's _meta.
    const tokenGroup = new Map();
    for (const e of all) if (e.toolCallId) assign(e, `call:${e.toolCallId}`, "toolCallId");
    // Fallback when _meta lacks the toolCallId: same tool name, nearest in time.
    const claimed = new Set(wire.filter((w) => w.toolCallId).map((w) => w.toolCallId));
    for (const w of wire) {
        if (w.group || w.kind !== "request" || w.method !== "tools/call") continue;
        const c = nearest(copilot, w.at, (x) => x.type === "tool.execution_start" && x.toolName === w.toolName && !claimed.has(x.toolCallId));
        if (c) {
            claimed.add(c.toolCallId);
            assign(w, c.group, "time");
        }
    }
    for (const e of wire) {
        if (e.kind === "request" && e.method === "tools/call" && e.group && e.progressToken) tokenGroup.set(e.progressToken, e.group);
    }

    // Server-to-client requests made while exactly one tools/call is in flight on that session.
    const open = new Map();
    for (const e of wire) {
        const sessionCalls = open.get(e.sessionId) ?? new Map();
        open.set(e.sessionId, sessionCalls);
        if (e.method === "tools/call" && e.kind === "request") sessionCalls.set(e.id, e);
        else if (e.method === "tools/call") sessionCalls.delete(e.id);
        else if (e.kind === "request" && SERVER_TO_CLIENT_REQUESTS.has(e.method) && sessionCalls.size === 1) {
            const [call] = sessionCalls.values();
            if (call.group) assign(e, call.group, "open-call");
        }
    }

    // Copilot sampling.requested carries the wire request's JSON-RPC id.
    for (const c of copilot) {
        if (c.type !== "sampling.requested" || c.mcpRequestId == null) continue;
        const w = wire.find((x) => x.kind === "request" && x.method === "sampling/createMessage" && x.id === c.mcpRequestId);
        if (!w) continue;
        if (!w.group) assign(w, `sampling:${w.id}`, "jsonrpc-id");
        assign(c, w.group, "jsonrpc-id");
    }

    // elicitation.requested carries no toolCallId: use the only Copilot tool call in flight.
    const inFlight = new Set();
    for (const c of copilot) {
        if (c.type === "tool.execution_start") inFlight.add(c.group);
        else if (c.type === "tool.execution_complete") inFlight.delete(c.group);
        else if (c.type === "elicitation.requested" && !c.group && inFlight.size === 1) assign(c, [...inFlight][0], "open-call");
    }

    // Otherwise: nearest wire elicitation/create in time.
    for (const c of copilot) {
        if (c.type !== "elicitation.requested" || c.group) continue;
        const w = nearest(wire, c.at, (x) => x.kind === "request" && x.method === "elicitation/create");
        if (w) {
            if (!w.group) assign(w, `elicitation:${w.key}`, "time");
            assign(c, w.group, "time");
        }
    }

    // *.completed events follow their *.requested/*.required by requestId.
    const byRequest = new Map(copilot.filter((c) => c.requestId && c.group).map((c) => [c.requestId, c.group]));
    for (const c of copilot) if (c.requestId) assign(c, byRequest.get(c.requestId), "requestId");

    // Responses inherit their request's group by (session, JSON-RPC id).
    const requestGroup = new Map();
    for (const e of wire) {
        if (e.kind === "request" && e.group) requestGroup.set(reqKey(e.sessionId, e.direction, e.id), e.group);
    }
    for (const e of wire) {
        if (e.kind === "response" || e.kind === "error") {
            assign(e, requestGroup.get(reqKey(e.sessionId, opposite(e.direction), e.id)), "jsonrpc-id");
        }
        if (e.method === "notifications/progress" && e.progressToken) assign(e, tokenGroup.get(e.progressToken), "progressToken");
    }

    // list_changed: no shared id exists on either side, so time is the only evidence.
    for (const c of copilot) {
        const m = /^mcp\.(tools|prompts|resources)\.list_changed$/.exec(c.type);
        if (!m) continue;
        const w = nearest(wire, c.at, (x) => !x.group && x.method === `notifications/${m[1]}/list_changed`);
        if (w) {
            assign(w, `list:${w.key}`, "time");
            assign(c, w.group, "time");
        }
    }
    return all;
}

function nearest(entries, at, predicate) {
    let best = null;
    for (const e of entries) {
        if (!predicate(e)) continue;
        const gap = Math.abs(e.at - at);
        if (gap <= TIME_WINDOW_MS && (!best || gap < Math.abs(best.at - at))) best = e;
    }
    return best;
}

/**
 * Feature findings: wire traffic seen with no matching Copilot event is "not
 * observed" (or "no host event" when the host has no event type for it). A
 * finding, not a failure.
 */
export function findings(copilotEntries, wireEntries) {
    const methods = new Set(wireEntries.flatMap((w) => [w.method, ...(w.inputRequests ?? [])]));
    const types = new Set(copilotEntries.map((c) => c.type));
    return FEATURES.filter((f) => f.wire.some((m) => methods.has(m))).map((f) => {
        const observed = f.copilot.some((t) => types.has(t));
        const status = observed ? "observed" : f.copilot.length ? "not observed" : "no host event";
        return { id: f.id, label: f.label, doc: f.doc, status, copilotTypes: f.copilot };
    });
}

const POLL_METHODS = new Set(["ping", "tools/list", "prompts/list", "resources/list", "resources/templates/list", "skills/list"]);
const isPoll = (e) => e.lane === "wire" && !e.group && POLL_METHODS.has(e.method) && (e.kind === "request" || e.kind === "response");

/**
 * Folds each run of uncorrelated list/ping polling into one row. Copilot polls
 * skills/list and tools/list every few seconds, which otherwise buries the
 * correlated exchanges. Any other entry ends the run.
 */
export function collapsePolls(entries) {
    const out = [];
    let run = null;
    const flush = () => {
        if (!run) return;
        const counts = [...run.counts].map(([m, n]) => `${m} ×${n}`).join(", ");
        out.push({ lane: "wire", kind: "poll", key: `poll:${run.first.key}`, at: run.first.at, until: run.last.at, group: null, match: null, polls: run.total, summary: `polled ${counts}` });
        run = null;
    };
    for (const e of entries) {
        if (!isPoll(e)) {
            flush();
            out.push(e);
            continue;
        }
        run ??= { first: e, last: e, counts: new Map(), total: 0 };
        run.last = e;
        if (e.kind === "request") {
            run.counts.set(e.method, (run.counts.get(e.method) ?? 0) + 1);
            run.total++;
        }
    }
    flush();
    return out;
}

/** Bounded two-lane store behind the lens view. */
export function createLens({ serverName = DEFAULT_SERVER_NAME, capacity = 500 } = {}) {
    const normalize = createCopilotNormalizer(serverName);
    const copilot = [];
    const wire = [];
    const push = (list, entry) => {
        if (!entry) return false;
        list.push(entry);
        if (list.length > capacity) list.splice(0, list.length - capacity);
        return true;
    };
    let lastWireSeq = 0;
    const lens = {
        serverName,
        trace: { status: "connecting" },
        servers: null,
        addCopilotEvent: (event) => push(copilot, normalize(event)),
        addWireEvent(event) {
            const entry = normalizeWireEvent(event);
            if (!entry || entry.seq <= lastWireSeq) return false;
            lastWireSeq = entry.seq;
            return push(wire, entry);
        },
        get lastWireSeq() {
            return lastWireSeq;
        },
        get size() {
            return { copilot: copilot.length, wire: wire.length };
        },
        view: () => ({
            serverName,
            trace: lens.trace,
            servers: lens.servers,
            entries: collapsePolls(correlate(copilot, wire)),
            findings: findings(copilot, wire),
        }),
    };
    return lens;
}
