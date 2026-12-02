// The MCP Apps sandbox origin: separate port, Host check, and a CSP built only
// from validated ui.csp domains. Browser-level isolation (opaque view origin,
// blocked fetch/top navigation) is verified manually; see docs/canvas.md.
import { test } from "node:test";
import assert from "node:assert/strict";
import { request } from "node:http";
import { startAppsSandbox, buildCsp, validateCsp, CspError } from "../lib/apps-sandbox.mjs";
import { startShowcaseServer } from "../lib/server.mjs";
import { DEFAULT_SERVER_URL } from "../lib/declaration.mjs";

function get(url, { host } = {}) {
    return new Promise((ok, fail) => {
        const req = request(url, { agent: false, headers: host ? { host } : {} }, (res) => {
            let body = "";
            res.on("data", (c) => (body += c));
            res.on("end", () => ok({ status: res.statusCode, headers: res.headers, body }));
        });
        req.on("error", fail);
        req.end();
    });
}

const directives = (csp) => Object.fromEntries(csp.split(";").map((d) => d.trim().split(/\s+/)).map(([k, ...v]) => [k, v]));
const proxyUrl = (sb, csp) => `${sb.url}?csp=${encodeURIComponent(JSON.stringify(csp))}`;

test("the canvas runs the sandbox on its own origin and may frame only it", async () => {
    const s = await startShowcaseServer({ instanceId: "apps", serverUrl: DEFAULT_SERVER_URL, view: "apps" });
    try {
        const canvasPort = new URL(s.url).port;
        const sandboxPort = new URL(s.sandboxUrl).port;
        assert.notEqual(sandboxPort, canvasPort);
        const state = JSON.parse((await get(new URL("api/state", s.url))).body);
        assert.equal(String(state.appsSandbox.port), sandboxPort);
        const csp = directives((await get(s.url)).headers["content-security-policy"]);
        assert.deepEqual(csp["frame-src"], [`http://127.0.0.1:${sandboxPort}`, `http://localhost:${sandboxPort}`]);
    } finally {
        await s.close();
    }
});

test("with no ui.csp the proxy page gets the spec's default policy", async () => {
    const sb = await startAppsSandbox({ hostPort: 4321 });
    try {
        const res = await get(sb.url);
        assert.equal(res.status, 200);
        const d = directives(res.headers["content-security-policy"]);
        assert.deepEqual(d["default-src"], ["'none'"]);
        assert.deepEqual(d["connect-src"], ["'none'"]);
        assert.deepEqual(d["frame-src"], ["'none'"]);
        assert.deepEqual(d["object-src"], ["'none'"]);
        assert.deepEqual(d["img-src"], ["'self'", "data:"]);
        assert.deepEqual(d["frame-ancestors"], ["http://127.0.0.1:4321", "http://localhost:4321"]);
        assert.doesNotMatch(res.headers["content-security-policy"], /unsafe-eval|\*/);
        assert.match(res.body, /<script src="proxy\.js"><\/script>/);
        assert.match(res.body, /name="mcp-host-origins" content="\[&quot;http:\/\/127\.0\.0\.1:4321&quot;/);
    } finally {
        await sb.close();
    }
});

test("declared domains extend only their matching directives", async () => {
    const sb = await startAppsSandbox({ hostPort: 4321 });
    try {
        const res = await get(proxyUrl(sb, { connectDomains: ["https://api.example.com"], resourceDomains: ["https://*.cdn.example"] }));
        assert.equal(res.status, 200);
        const d = directives(res.headers["content-security-policy"]);
        assert.deepEqual(d["connect-src"], ["https://api.example.com"]);
        assert.deepEqual(d["script-src"], ["'self'", "'unsafe-inline'", "https://*.cdn.example"]);
        assert.deepEqual(d["frame-src"], ["'none'"]);
        assert.deepEqual(d["default-src"], ["'none'"]);
    } finally {
        await sb.close();
    }
});

test("rejects ui.csp values that could inject or loosen directives", async () => {
    const sb = await startAppsSandbox({ hostPort: 4321 });
    try {
        for (const csp of [
            { connectDomains: ["https://a.com; script-src *"] },
            { connectDomains: ["'unsafe-eval'"] },
            { connectDomains: ["*"] },
            { connectDomains: ["javascript:alert(1)"] },
            { scriptDomains: ["https://a.com"] },
            { connectDomains: "https://a.com" },
            { connectDomains: Array.from({ length: 33 }, (_, i) => `https://h${i}.example`) },
        ]) {
            assert.throws(() => validateCsp(csp), CspError, JSON.stringify(csp));
            const res = await get(proxyUrl(sb, csp));
            assert.equal(res.status, 400, JSON.stringify(csp));
            assert.match(res.headers["content-security-policy"], /^default-src 'none'; frame-ancestors 'none'$/);
        }
        assert.equal((await get(`${sb.url}?csp=not-json`)).status, 400);
    } finally {
        await sb.close();
    }
});

test("answers only on its own Host, GET, and the two proxy paths", async () => {
    const sb = await startAppsSandbox({ hostPort: 4321 });
    try {
        assert.equal((await get(sb.url, { host: "evil.example" })).status, 421);
        assert.equal((await get(sb.url, { host: `localhost:${sb.port}` })).status, 200);
        const script = await get(sb.url.replace("proxy.html", "proxy.js"));
        assert.equal(script.status, 200);
        assert.match(script.headers["content-type"], /^text\/javascript/);
        assert.match(script.body, /proxy-ready/);
        assert.equal((await get(sb.url.replace("proxy.html", "secrets"))).status, 404);
    } finally {
        await sb.close();
    }
});

test("buildCsp never emits a domain validateCsp would reject", () => {
    assert.throws(() => buildCsp({ frameDomains: ["https://x.com 'unsafe-inline'"] }, ["http://127.0.0.1:1"]), CspError);
});
