// Guided tour (#99): one step per row of docs/behavior-matrix.md, in matrix
// order. Each step pairs the row (read fresh through lib/matrix.mjs) with a
// short explanation and a prepared prompt that asks Copilot to exercise the
// feature against the showcase server. Pure, no SDK dependency.

import { loadMatrix, REPO_ROOT } from "./matrix.mjs";

// Keyed by matrix row id (the behavior record's file name). test/tour.test.mjs
// checks this covers every matrix row and nothing else.
export const STEPS = {
    tools: {
        explain: "Tools are the core of MCP. The showcase tools return text, images, audio, resource links, embedded resources and structuredContent, carry annotations, and fail both ways: isError results and JSON-RPC errors.",
        prompt: "Using the showcase-http MCP server, call get_weather for Seattle, then get_image, then divide 1 by 0. Tell me what content types and error shapes came back.",
    },
    "dynamic-tools": {
        explain: "The server can add and remove tools at runtime and send notifications/tools/list_changed. A host that listens refreshes its tool list without reconnecting.",
        prompt: "Using the showcase-http MCP server, call set_beta_tools with enabled true. Then tell me whether beta_word_count is now available to you, and call it on \"hello MCP tour\".",
    },
    "progress-and-cancellation": {
        explain: "Long-running tools report notifications/progress against the caller's progressToken, and the caller can cancel with notifications/cancelled.",
        prompt: "Using the showcase-http MCP server, call long_running_task with 3 steps and report the progress messages you saw.",
    },
    logging: {
        explain: "The deprecated logging capability lets the server send notifications/message at a client-chosen level. Copilot has no session event for it, so the wire trace is the only place it shows.",
        prompt: "Using the showcase-http MCP server, call import_records with 5 records. Did you receive any log messages from the server?",
    },
    resources: {
        explain: "Resources, resource templates and subscriptions let a host read server data by URI and hear when it changes.",
        prompt: "Using the showcase-http MCP server, call save_note with title \"tour\" and body \"first\", then update_note to change its body to \"second\". Can you read the note as an MCP resource, and did you get a resources/updated notification?",
    },
    prompts: {
        explain: "Prompts are server-defined message templates a host can surface as slash commands. The showcase server defines a greeting prompt.",
        prompt: "Do you see any prompts (slash commands) from the showcase-http MCP server, such as greeting? If you can, use it with the name \"Tour\".",
    },
    completions: {
        explain: "completion/complete suggests values for prompt and resource-template arguments as the user types. A host has to ask; the server can't push them.",
        prompt: "Can you request argument completions (completion/complete) from the showcase-http MCP server, for example for the greeting prompt's name argument? Say plainly if your host doesn't expose completions.",
    },
    elicitation: {
        explain: "Elicitation lets a tool ask the user for structured input (form mode) or send them to a URL (URL mode) in the middle of a call. On 2026-07-28 it arrives as a multi round-trip input request.",
        prompt: "Using the showcase-http MCP server, call register_attendee for the event \"MCP tour\". Answer any form it shows with synthetic data, and tell me what the tool returned.",
    },
    sampling: {
        explain: "Sampling (deprecated) lets the server ask the host's model to generate text, so a tool can borrow the client's LLM.",
        prompt: "Using the showcase-http MCP server, call summarize_with_client_model on the text \"The Model Context Protocol connects AI hosts to tools and data.\" Did the server's sampling request reach your model?",
    },
    roots: {
        explain: "Roots (deprecated) let the server ask the client which directories it may work in. The directory-parameter tool shows the alternative: pass the path explicitly.",
        prompt: "Using the showcase-http MCP server, call count_files_in_roots, then count_files_in_directory for this repository's docs folder. Compare the two results.",
    },
    tasks: {
        explain: "The tasks extension turns a call into a durable task the client polls, cancels or approves. approve_deployment requires task support from the client.",
        prompt: "Using the showcase-http MCP server, call generate_report, then approve_deployment for the environment \"staging\". Tell me how each ran: inline, as a background task, or not at all.",
    },
    apps: {
        explain: "MCP Apps attach an interactive ui:// HTML view to a tool. pick_color ships a color picker; the canvas's Apps tab is a reference host for it.",
        prompt: "Using the showcase-http MCP server, call pick_color with initial \"#3366ff\". Did your host render its ui:// view, or only the text result?",
    },
    skills: {
        explain: "The skills extension lets a server publish skills (skill:// resources) that the host lists with skills/list and can load on demand.",
        prompt: "List any skills the showcase-http MCP server publishes to you, and read one if you can.",
    },
    events: {
        explain: "The events extension (SEP-3415) is a proposal for server-pushed events. The showcase only documents it; there is nothing to call yet.",
        prompt: "Without calling any tool, check the MCP Showcase canvas Matrix row for the events extension and tell me its status for each Copilot surface.",
    },
    authorization: {
        explain: "On HTTP the showcase server can require OAuth: a 401 with protected-resource metadata, then a bearer token on every request.",
        prompt: "Using the showcase-http MCP server, call whoami and tell me which identity the server sees for you.",
    },
    "protocol-revisions": {
        explain: "The showcase serves both 2025-11-25 (sessions) and 2026-07-28 (stateless, MRTR, subscriptions/listen). The client's initialize request picks one.",
        prompt: "Which MCP protocol revision is your connection to the showcase-http MCP server using? Call echo with message \"revision check\" and look at what you can tell about the session.",
    },
    "server-discover": {
        explain: "server/discover lets a 2026-07-28 client learn the server's versions and capabilities before it commits to one.",
        prompt: "Call echo on the showcase-http MCP server with message \"discover\". Then open the MCP Showcase canvas Wire trace tab and tell me whether your client sent server/discover before initialize.",
    },
    subscriptions: {
        explain: "On 2026-07-28, resource and list-change notifications arrive on a long-lived subscriptions/listen stream instead of per-session notifications.",
        prompt: "Using the showcase-http MCP server, call subscriptions_publish with topic \"tour\". Did a notification reach you over subscriptions/listen?",
    },
    mrtr: {
        explain: "Multi round-trip requests let one tools/call return input_required with several input requests (elicitation, sampling, roots), then resume when the client answers them.",
        prompt: "Using the showcase-http MCP server, call book_table for 2 people tonight. Answer each question it asks with synthetic choices and tell me how many rounds it took.",
    },
    handles: {
        explain: "Server-minted handles let a tool return an opaque id (a cart) that later calls pass back, so state lives on the server.",
        prompt: "Using the showcase-http MCP server, create a cart with cart_create, add two items with cart_add_item, then show it with cart_view.",
    },
    caching: {
        explain: "2026-07-28 results can carry caching hints, ttlMs and cacheScope, that tell the host how long a list or read stays fresh.",
        prompt: "Call echo on the showcase-http MCP server twice in a row with message \"cache\". Then look at the MCP Showcase canvas Wire trace tab: did your client re-list tools between the calls, or honor the server's ttlMs hint?",
    },
    "http-headers": {
        explain: "Over HTTP, standard headers (Mcp-Protocol-Version, Mcp-Session-Id) and x-mcp-header parameters let a tool argument travel as an HTTP header the server or a proxy can route on.",
        prompt: "Using the showcase-http MCP server, call get_regional_status for region \"westus\" and tell me which region the server says it routed to.",
    },
    "otel-tracing": {
        explain: "A client can propagate W3C trace context in params._meta.traceparent so the server's spans join the client's trace.",
        prompt: "Using the showcase-http MCP server, call get_trace_context and tell me whether your request carried a traceparent.",
    },
    "rich-schemas": {
        explain: "Tool inputs can use JSON Schema 2020-12 features: oneOf, enums with titles, formats, defaults and nested objects.",
        prompt: "Using the showcase-http MCP server, call quote_shipment for a 2 kg parcel from Seattle to Boston by ground, then route_package for the same parcel. Note any schema features you had trouble filling in.",
    },
    filters: {
        explain: "C# SDK filters wrap every request: the showcase uses them for per-user identity, hiding admin-only tools and rate limiting.",
        prompt: "Using the showcase-http MCP server, call whoami, then tell me whether admin_report is in your tool list.",
    },
    pagination: {
        explain: "List calls are paged with nextCursor; the showcase pages its tools so a client that ignores cursors misses some of them.",
        prompt: "How many tools do you have from the showcase-http MCP server? Check that both echo and whoami are among them.",
    },
    registry: {
        explain: "The server ships server.json metadata for the MCP Registry and a NuGet tool package, so hosts can discover and install it. Nothing is published.",
        prompt: "Without calling any tool, read server.json at the root of this repository and summarize how a host would install the showcase server from it.",
    },
};

/** Builds the tour from a loaded matrix. Throws if a row has no step or a step has no row. */
export function buildTour(matrix) {
    const ids = matrix.rows.map((r) => r.id);
    const missing = ids.filter((id) => !Object.hasOwn(STEPS, id));
    const extra = Object.keys(STEPS).filter((id) => !ids.includes(id));
    if (missing.length || extra.length) {
        const parts = [missing.length && `no tour step for matrix row(s) ${missing.join(", ")}`, extra.length && `tour step(s) ${extra.join(", ")} match no matrix row`].filter(Boolean);
        throw Object.assign(new Error(`Tour is out of sync with docs/behavior-matrix.md: ${parts.join("; ")}.`), { code: "parse_error" });
    }
    return matrix.rows.map((row, i) => ({
        step: i + 1,
        id: row.id,
        feature: row.feature,
        issue: row.issue,
        explain: STEPS[row.id].explain,
        prompt: STEPS[row.id].prompt,
        support: row.support.map(({ surface, version, date, status, text }) => ({ surface, version, date, status, summary: text })),
        record: row.record ? { path: row.record.path, url: row.record.url } : null,
        evidence: row.evidence.links.map(({ text, url }) => ({ text, url })),
        liveFeature: row.liveFeature,
        lensFeatures: row.lensFeatures,
    }));
}

export async function loadTour({ root = REPO_ROOT } = {}) {
    return buildTour(await loadMatrix({ root }));
}

/**
 * Resolves `target` to a 1-based step number. `target` is a step number,
 * "next" or "previous" (relative to `current`, 1-based or null), a row id
 * ("mrtr") or an issue number ("#33").
 */
export function resolveStep(tour, target, current = null) {
    const fail = (message) => {
        throw Object.assign(new Error(message), { code: "invalid_input" });
    };
    if (target == null) return 1;
    if (target === "next") return current == null ? 1 : Math.min(current + 1, tour.length);
    if (target === "previous") return current == null ? 1 : Math.max(current - 1, 1);
    if (typeof target === "string" && /^\s*\d+\s*$/.test(target)) target = Number(target);
    if (typeof target === "number") {
        if (!Number.isInteger(target) || target < 1 || target > tour.length) fail(`step must be between 1 and ${tour.length}`);
        return target;
    }
    if (typeof target !== "string" || !target.trim()) fail("step must be a step number, 'next', 'previous', a feature id or an issue number");
    const q = target.trim().toLowerCase();
    const issue = /^#\d+$/.test(q) ? Number(q.slice(1)) : null;
    const found = tour.find((s) => s.id === q || s.issue === issue);
    if (!found) fail(`No tour step '${target}'. Use 1-${tour.length}, 'next', 'previous', a feature id (${tour.map((s) => s.id).join(", ")}) or an issue number.`);
    return found.step;
}
