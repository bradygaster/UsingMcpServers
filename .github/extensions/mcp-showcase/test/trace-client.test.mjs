import { test } from "node:test";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { parseSse, followTrace, traceUrl } from "../lib/trace-client.mjs";

test("parseSse splits frames, skips comments and keeps the remainder", () => {
    const { frames, rest } = parseSse(": wire trace\n\nid: 1\nevent: trace\ndata: {\"seq\":1}\n\nid: 2\nevent: tr");
    assert.deepEqual(frames, [{ event: "trace", id: "1", data: "{\"seq\":1}" }]);
    assert.equal(rest, "id: 2\nevent: tr");
});

test("traceUrl resolves against the server URL", () => {
    assert.equal(traceUrl("http://localhost:5200/"), "http://localhost:5200/_showcase/trace");
});

async function serve(handler) {
    const server = createServer(handler);
    await new Promise((ok) => server.listen(0, "127.0.0.1", ok));
    return { url: `http://127.0.0.1:${server.address().port}/`, close: () => new Promise((ok) => (server.closeAllConnections(), server.close(ok))) };
}

test("followTrace reports a disabled trace on 404", async () => {
    const srv = await serve((req, res) => (res.writeHead(404), res.end()));
    const statuses = [];
    const done = new Promise((ok) => {
        const t = followTrace({ serverUrl: srv.url, onEvent() {}, retryMs: 10_000, onStatus: (s) => (statuses.push(s.status), s.status === "disabled" && ok(t)) });
    });
    await (await done).stop();
    await srv.close();
    assert.deepEqual(statuses, ["connecting", "disabled"]);
});

test("followTrace streams events and resumes with Last-Event-ID", async () => {
    const seen = [];
    let calls = 0;
    const srv = await serve((req, res) => {
        calls++;
        seen.push(req.headers["last-event-id"]);
        res.writeHead(200, { "Content-Type": "text/event-stream" });
        const seq = calls;
        res.end(`: wire trace\n\nid: ${seq}\nevent: trace\ndata: ${JSON.stringify({ seq })}\n\n`);
    });
    const events = [];
    await new Promise((ok) => {
        const t = followTrace({ serverUrl: srv.url, retryMs: 5, onStatus() {}, onEvent: (e) => (events.push(e.seq), events.length === 2 && t.stop().then(ok)) });
    });
    await srv.close();
    assert.deepEqual(events, [1, 2]);
    assert.deepEqual(seen.slice(0, 2), [undefined, "1"]);
});
