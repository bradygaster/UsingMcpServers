// get_state (#99): a compact, JSON-safe snapshot of one canvas instance so an
// agent can narrate what the panel shows. Pure, no SDK dependency.

import { summarizeRun } from "./live-client.mjs";

export const DEFAULT_EVENT_LIMIT = 20;
export const MAX_EVENT_LIMIT = 100;
const TEXT_LIMIT = 200;

const clip = (text) => (typeof text === "string" && text.length > TEXT_LIMIT ? `${text.slice(0, TEXT_LIMIT)}…` : text);

/** Validates get_state's `limit`; returns a whole number between 0 and MAX_EVENT_LIMIT. */
export function parseLimit(limit) {
    if (limit == null) return DEFAULT_EVENT_LIMIT;
    if (!Number.isInteger(limit) || limit < 0 || limit > MAX_EVENT_LIMIT) {
        throw Object.assign(new Error(`limit must be a whole number from 0 to ${MAX_EVENT_LIMIT}`), { code: "invalid_input" });
    }
    return limit;
}

/** One lens entry without its raw payload. */
export function compactEntry(e) {
    const out = { lane: e.lane, at: new Date(e.at).toISOString(), kind: e.kind };
    for (const key of ["type", "direction", "method", "id", "toolName", "status", "polls"]) if (e[key] != null) out[key] = e[key];
    if (e.summary) out.summary = clip(e.summary);
    if (e.group) out.correlated = true;
    return out;
}

/**
 * `state` is the server's instance state, `lensView` is lens.view(),
 * `clientView` is client.view() and `tour` the built tour (lib/tour.mjs) or null.
 */
export function describeState({ state, lensView, clientView, tour, limit = DEFAULT_EVENT_LIMIT }) {
    const step = state.tour && tour ? tour[state.tour.step - 1] : null;
    const lastRun = clientView?.runs?.at(-1) ?? null;
    return {
        instanceId: state.instanceId,
        view: state.view,
        serverUrl: state.serverUrl,
        serverName: state.serverName,
        selectedFeature: state.matrixFocus?.feature ?? null,
        tour: step ? { step: step.step, total: tour.length, id: step.id, feature: step.feature, prompt: step.prompt, asked: state.tour.asked ?? null } : null,
        lens: lensView
            ? {
                  trace: lensView.trace,
                  servers: lensView.servers,
                  findings: lensView.findings.map(({ id, label, status }) => ({ id, label, status })),
                  totalEvents: lensView.entries.length,
                  recentEvents: limit ? lensView.entries.slice(-limit).map(compactEntry) : [],
              }
            : null,
        client: clientView
            ? {
                  status: clientView.status,
                  era: clientView.era,
                  error: clientView.error,
                  pending: clientView.pending.map(({ id, kind, runId }) => ({ pendingId: id, kind, runId })),
                  lastRun: summarizeRun(lastRun, clientView.pending),
              }
            : null,
    };
}
