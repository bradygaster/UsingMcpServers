import { test } from "node:test";
import assert from "node:assert/strict";
import { cp, mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { request } from "node:http";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { MATRIX_PATH, MatrixParseError, RECORDS_DIR, REPO_ROOT, STATUSES, findFeature, loadMatrix, matrixRoutes, readRecord } from "../lib/matrix.mjs";
import { startShowcaseServer } from "../lib/server.mjs";
import { DEFAULT_SERVER_URL } from "../lib/declaration.mjs";

// Copies the matrix and records into a temp repo root the test can edit.
async function fixture(t) {
    const root = await mkdtemp(join(tmpdir(), "matrix-"));
    t.after(() => rm(root, { recursive: true, force: true }));
    await cp(join(REPO_ROOT, MATRIX_PATH), join(root, MATRIX_PATH), { recursive: true });
    await cp(join(REPO_ROOT, RECORDS_DIR), join(root, RECORDS_DIR), { recursive: true });
    const edit = async (path, fn) => writeFile(join(root, path), fn(await readFile(join(root, path), "utf8")));
    return { root, edit };
}

function get(url) {
    return new Promise((ok, fail) => {
        request(url, { agent: false }, (res) => {
            let body = "";
            res.on("data", (c) => (body += c));
            res.on("end", () => ok({ status: res.statusCode, body: JSON.parse(body) }));
        }).on("error", fail).end();
    });
}

test("every row of the real matrix loads, with a status per surface", async () => {
    const markdown = await readFile(join(REPO_ROOT, MATRIX_PATH), "utf8");
    const section = markdown.split(/^## Matrix\s*$/m)[1].split(/^## /m)[0];
    const dataRows = section.split("\n").filter((l) => l.startsWith("|")).slice(2);

    const matrix = await loadMatrix();
    assert.equal(matrix.rows.length, dataRows.length);
    assert.deepEqual(matrix.surfaces.map((s) => s.name), ["Copilot CLI", "VS Code Copilot Chat", "Copilot app"]);
    for (const row of matrix.rows) {
        assert.equal(row.support.length, 3, row.id);
        for (const s of row.support) assert.ok(STATUSES.includes(s.status), `${row.id} / ${s.surface}`);
    }
    const tools = matrix.rows.find((r) => r.id === "tools");
    assert.equal(tools.issue, 12);
    assert.deepEqual(tools.revisions, ["2025-11-25", "2026-07-28"]);
    assert.equal(tools.liveFeature, "tools");
    assert.equal(tools.support[0].version, "1.0.118");
    assert.deepEqual(matrix.rows.find((r) => r.id === "mrtr").revisions, ["2026-07-28"]);
    assert.match(tools.code.links[0].url, /^https:\/\/github\.com\/bradygaster\/UsingMcpServers\/(blob|tree)\/main\//);
});

test("a record without a Protocol revisions line fails the load and names the file", async (t) => {
    const { root, edit } = await fixture(t);
    await edit(`${RECORDS_DIR}/tools.md`, (s) => s.replace(/^\*\*Protocol revisions:\*\*.*\n/m, ""));
    await assert.rejects(loadMatrix({ root }), (error) => error instanceof MatrixParseError && error.problems.some((p) => p.includes("tools.md")));
});

test("a matrix cell with no status fails the load", async (t) => {
    const { root, edit } = await fixture(t);
    await edit(MATRIX_PATH, (s) => s.replace("**Untested**: research only", "research only"));
    await assert.rejects(loadMatrix({ root }), (error) => error instanceof MatrixParseError && error.problems.some((p) => /has no status/.test(p)));
});

test("a record with no matrix row fails the load", async (t) => {
    const { root } = await fixture(t);
    await writeFile(join(root, RECORDS_DIR, "orphan.md"), "# Orphan\n\n**Protocol revisions:** `2026-07-28`\n");
    await assert.rejects(loadMatrix({ root }), (error) => error.problems?.some((p) => p.includes("orphan.md")));
});

test("edits to the matrix and records show on the next load", async (t) => {
    const { root, edit } = await fixture(t);
    await edit(MATRIX_PATH, (s) => s.replace(/(\| Logging \(deprecated\)[^\n]*?\| )\*\*Not supported\*\*/, "$1**Supported**"));
    await edit(`${RECORDS_DIR}/logging.md`, (s) => s.replace(/^# .*$/m, "# Logging, edited"));
    const matrix = await loadMatrix({ root });
    assert.equal(matrix.rows.find((r) => r.id === "logging").support[0].status, "Supported");
    assert.match((await readRecord(matrix, "logging", { root })).markdown, /^# Logging, edited/);
});

test("findFeature matches id, issue and name, and rejects unknown or ambiguous input", async () => {
    const matrix = await loadMatrix();
    assert.equal(findFeature(matrix, "mrtr").id, "mrtr");
    assert.equal(findFeature(matrix, "#22").id, "tasks");
    assert.equal(findFeature(matrix, "33").id, "mrtr");
    assert.equal(findFeature(matrix, "Sampling").id, "sampling");
    assert.throws(() => findFeature(matrix, "no such feature"), (e) => e.code === "invalid_input");
    assert.throws(() => findFeature(matrix, ""), (e) => e.code === "invalid_input");
});

test("server serves /api/matrix routes, and focusFeature switches to the matrix", async (t) => {
    const s = await startShowcaseServer({ instanceId: "m1", serverUrl: DEFAULT_SERVER_URL, view: "lens", routes: matrixRoutes() });
    t.after(() => s.close());
    const all = await get(new URL("api/matrix", s.url));
    assert.equal(all.status, 200);
    assert.ok(all.body.rows.length > 0);
    const record = await get(new URL("api/matrix/record?id=tools", s.url));
    assert.equal(record.status, 200);
    assert.match(record.body.markdown, /^# /);
    assert.equal((await get(new URL("api/matrix/record?id=nope", s.url))).status, 404);

    s.focusFeature("tools");
    s.focusFeature("mrtr");
    const state = (await get(new URL("api/state", s.url))).body;
    assert.equal(state.view, "matrix");
    assert.deepEqual(state.matrixFocus, { feature: "mrtr", seq: 2 });
});
