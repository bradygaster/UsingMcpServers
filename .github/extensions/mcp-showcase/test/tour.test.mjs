import { test } from "node:test";
import assert from "node:assert/strict";
import { request } from "node:http";
import { STEPS, buildTour, loadTour, resolveStep } from "../lib/tour.mjs";
import { loadMatrix } from "../lib/matrix.mjs";
import { describeState, parseLimit } from "../lib/agent-state.mjs";
import { startShowcaseServer } from "../lib/server.mjs";
import { DEFAULT_SERVER_URL } from "../lib/declaration.mjs";
import { createLens } from "../lib/lens.mjs";

function call(url, { method = "GET", body, type = "application/json" } = {}) {
    return new Promise((ok, fail) => {
        const req = request(url, { method, agent: false, headers: body == null ? {} : { "content-type": type } }, (res) => {
            let text = "";
            res.on("data", (c) => (text += c));
            res.on("end", () => ok({ status: res.statusCode, body: text ? JSON.parse(text) : null }));
        });
        req.on("error", fail);
        req.end(body == null ? undefined : JSON.stringify(body));
    });
}

test("the tour has exactly one step per matrix row, in matrix order", async () => {
    const matrix = await loadMatrix();
    const tour = await loadTour();
    assert.deepEqual(tour.map((s) => s.id), matrix.rows.map((r) => r.id));
    assert.deepEqual(tour.map((s) => s.step), tour.map((_, i) => i + 1));
    for (const s of tour) {
        assert.ok(s.explain && s.prompt, `${s.id} has an explanation and a prompt`);
        assert.equal(s.support.length, matrix.surfaces.length, `${s.id} shows its whole matrix row`);
    }
});

test("buildTour fails loudly when the matrix and tour drift", async () => {
    const matrix = await loadMatrix();
    const added = { ...matrix, rows: [...matrix.rows, { ...matrix.rows[0], id: "brand-new" }] };
    assert.throws(() => buildTour(added), /no tour step for matrix row\(s\) brand-new/);
    const removed = { ...matrix, rows: matrix.rows.filter((r) => r.id !== "tools") };
    assert.throws(() => buildTour(removed), /tour step\(s\) tools match no matrix row/);
    assert.ok(Object.hasOwn(STEPS, "tools"));
});

test("resolveStep takes numbers, next/previous, ids and issue numbers", async () => {
    const tour = await loadTour();
    const mrtr = tour.find((s) => s.id === "mrtr");
    assert.equal(resolveStep(tour, undefined), 1);
    assert.equal(resolveStep(tour, 3), 3);
    assert.equal(resolveStep(tour, "3"), 3);
    assert.equal(resolveStep(tour, "next", null), 1);
    assert.equal(resolveStep(tour, "next", 2), 3);
    assert.equal(resolveStep(tour, "next", tour.length), tour.length);
    assert.equal(resolveStep(tour, "previous", 1), 1);
    assert.equal(resolveStep(tour, "mrtr"), mrtr.step);
    assert.equal(resolveStep(tour, `#${mrtr.issue}`), mrtr.step);
    assert.throws(() => resolveStep(tour, 0), { code: "invalid_input" });
    assert.throws(() => resolveStep(tour, tour.length + 1), { code: "invalid_input" });
    assert.throws(() => resolveStep(tour, "nope"), { code: "invalid_input" });
});

async function startWithTour(t, { ask } = {}) {
    const lens = createLens();
    const s = await startShowcaseServer({ instanceId: "t1", serverUrl: DEFAULT_SERVER_URL, view: "matrix", lens, tour: () => loadTour(), ask });
    t.after(() => s.close());
    return { s, lens };
}

test("start_tour's setTourStep moves the shared step and switches to the Tour view", async (t) => {
    const { s } = await startWithTour(t);
    const first = await s.setTourStep();
    assert.equal(first.step, 1);
    assert.equal(first.id, "tools");
    assert.equal(first.total, (await loadTour()).length);
    assert.equal(s.state.view, "tour");
    const second = await s.setTourStep("next");
    assert.equal(second.step, 2);
    const viaPanel = await call(new URL("api/tour/step", s.url), { method: "POST", body: { step: "previous" } });
    assert.equal(viaPanel.status, 200);
    assert.equal(viaPanel.body.result.step, 1);
    const state = (await call(new URL("api/tour", s.url))).body;
    assert.equal(state.current.step, 1);
    assert.equal(state.canAsk, false);
    assert.equal((await call(new URL("api/tour/step", s.url), { method: "POST", body: { step: "nope" } })).status, 400);
});

test("Ask Copilot sends only the step's prepared prompt, over JSON POST", async (t) => {
    const sent = [];
    const { s } = await startWithTour(t, { ask: async (prompt) => (sent.push(prompt), "msg-1") });
    const tour = await loadTour();
    const res = await call(new URL("api/tour/ask", s.url), { method: "POST", body: { step: "mrtr", prompt: "ignored arbitrary text" } });
    assert.equal(res.status, 200);
    const mrtr = tour.find((x) => x.id === "mrtr");
    assert.deepEqual(sent, [mrtr.prompt]);
    assert.equal(res.body.result.messageId, "msg-1");
    assert.equal(s.state.tour.step, mrtr.step);
    assert.equal(s.state.tour.asked.messageId, "msg-1");

    const form = await call(new URL("api/tour/ask", s.url), { method: "POST", body: { step: "1" }, type: "text/plain" });
    assert.equal(form.status, 415);
    assert.equal(sent.length, 1);
});

test("Ask Copilot is unavailable without a session", async (t) => {
    const { s } = await startWithTour(t);
    const res = await call(new URL("api/tour/ask", s.url), { method: "POST", body: { step: "1" } });
    assert.equal(res.status, 501);
    assert.equal(res.body.error.code, "not_available");
});

test("get_state describes the view, tour step, recent lens events and Live client", async () => {
    const tour = await loadTour();
    const lens = createLens();
    lens.addWireEvent({ seq: 1, timestamp: "2026-12-02T10:00:00.000Z", direction: "in", kind: "request", method: "tools/call", id: "7", payload: { params: { name: "echo", arguments: { message: "x".repeat(500) } } } });
    lens.addWireEvent({ seq: 2, timestamp: "2026-12-02T10:00:00.050Z", direction: "out", kind: "response", method: "tools/call", id: "7", payload: { result: { content: [{ type: "text", text: "Echo" }] } } });
    const clientView = {
        status: "connected",
        era: "2026-07-28",
        error: null,
        pending: [{ id: 4, kind: "elicitation", runId: 2, params: { message: "Name?" } }],
        runs: [{ id: 2, kind: "tool", name: "register_attendee", feature: "elicitation", status: "awaiting_input", progress: [], result: null }],
    };
    const state = { instanceId: "t1", view: "tour", serverUrl: DEFAULT_SERVER_URL, serverName: "showcase-http", matrixFocus: null, tour: { step: 2, seq: 1, asked: null } };
    const out = describeState({ state, lensView: lens.view(), clientView, tour, limit: 1 });
    assert.equal(out.view, "tour");
    assert.equal(out.tour.id, tour[1].id);
    assert.equal(out.tour.total, tour.length);
    assert.equal(out.lens.totalEvents, 2);
    assert.equal(out.lens.recentEvents.length, 1);
    assert.equal(out.lens.recentEvents[0].lane, "wire");
    assert.equal(out.lens.recentEvents[0].at, "2026-12-02T10:00:00.050Z");
    assert.equal(out.client.lastRun.name, "register_attendee");
    assert.deepEqual(out.client.lastRun.awaitingInput, [{ pendingId: 4, kind: "elicitation", message: "Name?" }]);
    assert.ok(JSON.stringify(out).length < 4000, "compact");

    assert.equal(describeState({ state: { ...state, tour: null }, lensView: lens.view(), clientView, tour: null }).tour, null);
    assert.equal(parseLimit(undefined), 20);
    assert.throws(() => parseLimit(101), { code: "invalid_input" });
    assert.throws(() => parseLimit(1.5), { code: "invalid_input" });
});
