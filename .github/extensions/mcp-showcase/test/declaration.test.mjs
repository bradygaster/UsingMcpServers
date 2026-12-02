import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { CANVAS, DEFAULT_SERVER_URL, parseOpenInput } from "../lib/declaration.mjs";

test("extension.json advertises exactly the canvas extension.mjs registers", () => {
    const sidecar = JSON.parse(readFileSync(new URL("../extension.json", import.meta.url), "utf8"));
    assert.equal(sidecar.version, 1);
    assert.equal(sidecar.initialization, "module");
    assert.deepEqual(sidecar.canvases, [CANVAS]);
});

test("open input defaults and validation", () => {
    assert.deepEqual(parseOpenInput(undefined), { serverUrl: DEFAULT_SERVER_URL, serverName: "showcase-http", view: "matrix" });
    assert.deepEqual(parseOpenInput({ serverUrl: "https://x.example/mcp", serverName: " mine ", view: "tour" }), { serverUrl: "https://x.example/mcp", serverName: "mine", view: "tour" });
    assert.throws(() => parseOpenInput({ serverUrl: "not a url" }), /not a valid URL/);
    assert.throws(() => parseOpenInput({ serverUrl: "file:///etc/passwd" }), /http or https/);
    assert.throws(() => parseOpenInput({ view: "nope" }), /Unknown view/);
    assert.throws(() => parseOpenInput({ serverName: "  " }), /serverName/);
});
