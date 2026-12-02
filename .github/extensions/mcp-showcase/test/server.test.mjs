import { test } from "node:test";
import assert from "node:assert/strict";
import { request } from "node:http";
import { startShowcaseServer } from "../lib/server.mjs";
import { DEFAULT_SERVER_URL, VIEW_IDS } from "../lib/declaration.mjs";
import { createLens } from "../lib/lens.mjs";

const start = () => startShowcaseServer({ instanceId: "t1", serverUrl: DEFAULT_SERVER_URL, view: "matrix" });

function get(url, { host, method = "GET" } = {}) {
    return new Promise((ok, fail) => {
        const req = request(url, { method, agent: false, headers: host ? { host } : {} }, (res) => {
            let body = "";
            res.on("data", (c) => (body += c));
            res.on("end", () => ok({ status: res.statusCode, headers: res.headers, body }));
        });
        req.on("error", fail);
        req.end();
    });
}

test("binds to loopback on an ephemeral port only", async () => {
    const s = await start();
    try {
        assert.equal(s.address.address, "127.0.0.1");
        assert.ok(s.address.port > 0);
        assert.match(s.url, /^http:\/\/127\.0\.0\.1:\d+\/$/);
    } finally {
        await s.close();
    }
});

test("serves the shell with a self-only CSP", async () => {
    const s = await start();
    try {
        const res = await get(s.url);
        assert.equal(res.status, 200);
        assert.match(res.body, /<title>MCP Showcase<\/title>/);
        assert.match(res.headers["content-security-policy"], /default-src 'self'/);
        assert.doesNotMatch(res.body, /https?:\/\//, "no external assets");
    } finally {
        await s.close();
    }
});

test("/api/state reports the instance, server URL, view and all views", async () => {
    const s = await start();
    try {
        const state = JSON.parse((await get(new URL("api/state", s.url))).body);
        assert.equal(state.instanceId, "t1");
        assert.equal(state.serverUrl, DEFAULT_SERVER_URL);
        assert.equal(state.view, "matrix");
        assert.deepEqual(state.views.map((v) => v.id), VIEW_IDS);
    } finally {
        await s.close();
    }
});

test("/api/events streams state, and setView pushes the new view", async () => {
    const s = await start();
    try {
        const frames = await new Promise((ok, fail) => {
            const req = request(new URL("api/events", s.url), (res) => {
                assert.equal(res.headers["content-type"], "text/event-stream; charset=utf-8");
                let buf = "";
                res.on("data", (c) => {
                    buf += c;
                    const parts = buf.split("\n\n").filter(Boolean);
                    if (parts.length === 1) s.setView("wire");
                    if (parts.length === 2) {
                        req.destroy();
                        ok(parts);
                    }
                });
            });
            req.on("error", fail);
            req.end();
        });
        assert.match(frames[0], /^event: state\ndata: .*"view":"matrix"/);
        assert.match(frames[1], /^event: state\ndata: .*"view":"wire"/);
    } finally {
        await s.close();
    }
});

test("setView rejects unknown views", async () => {
    const s = await start();
    try {
        assert.throws(() => s.setView("nope"), /Unknown view 'nope'/);
    } finally {
        await s.close();
    }
});

test("rejects foreign Host headers, path traversal and non-GET methods", async () => {
    const s = await start();
    try {
        assert.equal((await get(s.url, { host: "evil.example" })).status, 421);
        assert.equal((await get(new URL("/%2e%2e/extension.mjs", s.url))).status, 404);
        assert.equal((await get(new URL("/..%2fextension.json", s.url))).status, 404);
        assert.equal((await get(s.url, { method: "POST" })).status, 405);
        assert.equal((await get(s.url, { host: `localhost:${s.address.port}` })).status, 200);
    } finally {
        await s.close();
    }
});

test("close stops the listener and ends open event streams", async () => {
    const s = await start();
    const ended = new Promise((ok) => {
        request(new URL("api/events", s.url), (res) => {
            res.resume();
            res.on("end", ok);
            res.on("close", ok);
        }).end();
    });
    await new Promise((r) => setTimeout(r, 50));
    await s.close();
    await ended;
    await assert.rejects(get(s.url), { code: "ECONNREFUSED" });
});

test("serves the lens view only when a lens is attached", async () => {
    const plain = await start();
    const withLens = await startShowcaseServer({ instanceId: "t2", serverUrl: DEFAULT_SERVER_URL, view: "lens", lens: createLens() });
    try {
        assert.equal((await get(plain.url + "api/lens")).status, 404);
        const res = await get(withLens.url + "api/lens");
        assert.equal(res.status, 200);
        const body = JSON.parse(res.body);
        assert.equal(body.serverName, "showcase-http");
        assert.deepEqual(body.entries, []);
    } finally {
        await plain.close();
        await withLens.close();
    }
});
