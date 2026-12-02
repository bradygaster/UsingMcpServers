// Drives lib/live-client.mjs against a real showcase server
// (dotnet run --project src/McpShowcase.Server, http://localhost:5200/).
// Skipped when the server isn't reachable, unless MCP_SHOWCASE_REQUIRE_SERVER=1.
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { createLiveClient, listDemos, runDemo, APP_MIME_TYPE } from "../lib/live-client.mjs";

const SERVER_URL = process.env.MCP_SHOWCASE_SERVER_URL ?? "http://localhost:5200/";
const REQUIRE = process.env.MCP_SHOWCASE_REQUIRE_SERVER === "1";

let reachable = false;
before(async () => {
    try {
        await fetch(SERVER_URL, { signal: AbortSignal.timeout(2000) });
        reachable = true;
    } catch (error) {
        if (REQUIRE) throw new Error(`MCP_SHOWCASE_REQUIRE_SERVER=1 but ${SERVER_URL} is unreachable: ${error.message}`);
    }
});

function live(t, fn) {
    return async (ctx) => {
        if (!reachable) return ctx.skip(`${SERVER_URL} is not running`);
        const lc = createLiveClient({ serverUrl: SERVER_URL });
        try {
            await fn(lc, ctx);
        } finally {
            await lc.disconnect().catch(() => {});
        }
    };
}

async function until(lc, predicate, ms = 15_000) {
    const deadline = Date.now() + ms;
    while (Date.now() < deadline) {
        const v = lc.view();
        const hit = predicate(v);
        if (hit) return hit;
        await new Promise((r) => setTimeout(r, 50));
    }
    throw new Error("Timed out waiting for the live client");
}

// Waits for the input request a run makes, failing fast if the run ends first.
function pendingFor(lc, run) {
    return until(lc, (v) => {
        const p = v.pending.find((x) => x.runId === run.id);
        if (p) return p;
        const r = v.runs.find((x) => x.id === run.id);
        if (r && r.status !== "running") throw new Error(`${r.name} ended ${r.status} without asking for input: ${JSON.stringify(r.error ?? r.result)}`);
    });
}

const text = (run) => (run.result?.content ?? []).map((c) => c.text ?? "").join("\n");

for (const era of ["2026-07-28", "2025-11-25"]) {
    test(`connects on ${era} and groups every tool under a feature`, live(null, async (lc) => {
        await lc.connect(era);
        const v = lc.view();
        assert.equal(v.status, "connected");
        assert.equal(v.server.protocolVersion, era);
        assert.ok(v.catalog.groups.length > 10);
        assert.deepEqual(v.catalog.groups.filter((g) => g.id === "other").flatMap((g) => g.tools.map((t) => t.name)), []);
        assert.ok(v.catalog.prompts.some((p) => p.name === "greeting"));
        assert.ok(v.catalog.templates.some((t) => t.uriTemplate === "showcase://notes/{id}"));
    }));
}

test("answers a form elicitation and returns the tool's result", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    const run = lc.run("tool", "register_attendee", { eventName: "MCP Dev Summit" });
    const pending = await pendingFor(lc, run);
    assert.equal(pending.kind, "elicitation");
    assert.ok(pending.params.requestedSchema.properties.email);
    await lc.answer(pending.id, { action: "accept", content: { name: "Ada", email: "ada@example.com", guests: 0, ticket: "general", sessions: ["keynote"] } });
    const done = await lc.waitFor(run.id, 15_000);
    assert.equal(done.status, "done");
    assert.match(text(done), /Registered Ada <ada@example.com>/);
}));

test("answers sampling with the canvas user as the model", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    const run = lc.run("tool", "summarize_with_client_model", { text: "Stateless MCP carries the protocol version on every request." });
    const pending = await pendingFor(lc, run);
    assert.equal(pending.kind, "sampling");
    await lc.answer(pending.id, { action: "accept", text: "MCP is stateless now.", model: "test-model" });
    const done = await lc.waitFor(run.id, 15_000);
    assert.equal(done.status, "done");
    assert.match(text(done), /test-model/);
}));

test("attributes concurrent input requests to the run that caused them", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    const busy = lc.run("tool", "long_running_task", { steps: 30, stepDelayMs: 500 });
    const task = lc.run("tool", "approve_deployment", { environment: "qa", service: "checkout" });
    const pending = await until(lc, (v) => v.pending[0]);
    assert.equal(pending.runId, task.id, "task input_required claims the request");
    assert.equal(lc.view().runs.find((r) => r.id === task.id).task?.status, "input_required");
    await lc.answer(pending.id, { action: "accept", content: { approve: true } });
    assert.match(text(await lc.waitFor(task.id, 15_000)), /approved/);

    const mrtr = lc.run("tool", "register_attendee", { eventName: "Concurrency" });
    const second = await until(lc, (v) => v.pending[0]);
    assert.equal(second.runId, mrtr.id, "the MRTR progress note claims the request");
    await lc.answer(second.id, { action: "decline" });
    await lc.waitFor(mrtr.id, 15_000);

    const multi = lc.run("tool", "book_table", { restaurant: "Concurrency", partySize: 2 });
    const round = await until(lc, (v) => (v.pending.length === 2 ? v.pending : null));
    assert.deepEqual(round.map((p) => p.runId), [multi.id, multi.id], "every request in one MRTR round belongs to the run");
    for (const p of round) await lc.answer(p.id, { action: "decline" });
    await lc.waitFor(multi.id, 15_000);
    await lc.cancel(busy.id);
}));

test("cancels a running tool with notifications/cancelled", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    const run = lc.run("tool", "long_running_task", { steps: 20, stepDelayMs: 500 });
    await until(lc, (v) => v.runs.find((r) => r.id === run.id && r.progress.length > 0));
    await lc.cancel(run.id);
    const done = await lc.waitFor(run.id, 5_000);
    assert.equal(done.status, "cancelled");
    assert.ok(lc.view().feed.some((f) => f.method === "notifications/cancelled"));
}));

test("hears resources/updated on the listen stream after subscribing", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    await lc.subscribe("showcase://notes/todo");
    const run = lc.run("tool", "update_note", { id: "todo", text: `live client test ${Date.now()}` });
    await lc.waitFor(run.id, 10_000);
    await until(lc, (v) => v.feed.find((f) => f.method === "notifications/resources/updated"), 5_000);
}));

test("roots changes notify on 2025-11-25 and are noted as not applicable on 2026-07-28", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    await lc.setRoots([{ uri: "file:///tmp", name: "tmp" }]);
    assert.equal(lc.view().feed.at(-1).kind, "info");
    await lc.connect("2025-11-25");
    await lc.setRoots([{ uri: "file:///var", name: "var" }]);
    assert.equal(lc.view().feed.at(-1).kind, "notification");
}));

test("listDemos and runDemo give agents a compact catalog and result", live(null, async (lc) => {
    const demos = await listDemos(lc);
    assert.ok(demos.features.some((f) => f.tools.some((t) => t.name === "echo")));
    const result = await runDemo(lc, { name: "echo", args: { message: "hi" } });
    assert.equal(result.status, "done");
    assert.match(result.content[0].text, /hi/);
    const prompt = await runDemo(lc, { kind: "prompt", name: "greeting", args: { name: "Brady" } });
    assert.match(prompt.content[0].text, /Brady/);
}));

for (const era of ["2026-07-28", "2025-11-25"]) {
    test(`advertises the MCP Apps extension on ${era}, so pick_color offers its view`, live(null, async (lc) => {
        await lc.connect(era);
        const result = await lc.callForApp("pick_color", { initial: "#3366ff" }, { from: "host" });
        assert.match(result.content[0].text, /Showing the color picker/);
    }));
}

test("readApp returns the color picker view and rejects non-ui:// URIs", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    const app = await lc.readApp("ui://showcase/color-picker.html");
    assert.equal(app.mimeType, APP_MIME_TYPE);
    assert.match(app.html, /ui\/initialize/);
    assert.equal(app.ui.prefersBorder, true);
    await assert.rejects(lc.readApp("https://example.com/x.html"), { code: "invalid_input" });
}));

test("callForApp enforces tool visibility: app-only tools are for views, not the host", live(null, async (lc) => {
    await lc.connect("2026-07-28");
    const applied = await lc.callForApp("apply_color", { color: "#123456" }, { from: "view" });
    assert.match(applied.content[0].text, /Applied #123456/);
    assert.equal(lc.view().runs.find((r) => r.name === "apply_color").from, "app");
    await assert.rejects(lc.callForApp("apply_color", { color: "#123456" }, { from: "host" }), { code: "forbidden" });
    await assert.rejects(lc.callForApp("no_such_tool", {}, { from: "view" }), { code: "not_found" });
}));
