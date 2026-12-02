// Fixtures were recorded in GitHub Copilot app 1.5.0 against the showcase
// server (SDK 2.4.0, protocol 2026-07-28), trimmed to the fields the lens reads.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createCopilotNormalizer, normalizeWireEvent, correlate, collapsePolls, findings, createLens } from "../lib/lens.mjs";

const load = (name) => JSON.parse(readFileSync(new URL(`./fixtures/${name}`, import.meta.url)));
const copilotEvents = load("copilot-events.json");
const wireEvents = load("wire-events.json");

const ECHO = "toolu_01PgRtgUTLQvFbqPMdS7iY1H";
const PROGRESS = "toolu_01PB6F4JLuHo3DioooXBJ1h9";
const BETA = "toolu_01Gv81NDu67DEMN2aK1VazvW";
const REGISTER = "toolu_01YVNdHSETXdA7EAFgM9SZHt";

function lanes() {
    const normalize = createCopilotNormalizer("showcase-http");
    return {
        copilot: copilotEvents.map(normalize).filter(Boolean),
        wire: wireEvents.map(normalizeWireEvent).filter(Boolean),
    };
}

test("normalizer keeps only the showcase server's events, including follow-ups without a server name", () => {
    const { copilot } = lanes();
    const types = copilot.map((c) => c.type);
    assert.ok(!copilot.some((c) => c.toolCallId === "toolu_01JgEHmK6QnqBHvucidVYb6g"), "non-MCP tool call dropped");
    assert.ok(!types.includes("mcp.oauth_required"), "another server's OAuth dropped");
    assert.equal(types.filter((t) => t === "tool.execution_progress").length, 3);
    assert.ok(types.includes("elicitation.completed"), "completion kept via requestId");
    assert.ok(types.includes("session.mcp_server_status_changed"));
    assert.equal(copilot.find((c) => c.toolCallId === ECHO && c.type === "tool.execution_start").summary, "call echo");
});

test("normalizer ignores unknown and malformed input", () => {
    const normalize = createCopilotNormalizer();
    assert.equal(normalize(null), null);
    assert.equal(normalize({ type: "assistant.message", data: {} }), null);
    assert.equal(normalizeWireEvent({ kind: "request" }), null);
});

test("wire normalizer reads Copilot's toolCallId from _meta and MRTR inputRequests", () => {
    const { wire } = lanes();
    const call = wire.find((w) => w.kind === "request" && w.method === "tools/call" && w.toolCallId === REGISTER);
    assert.equal(call.toolName, "register_attendee");
    const response = wire.find((w) => w.kind === "response" && w.id === call.id);
    assert.deepEqual(response.inputRequests, ["elicitation/create"]);
    assert.match(response.summary, /input_required: elicitation\/create/);
});

test("tool calls, responses and progress correlate on exact ids", () => {
    const { copilot, wire } = lanes();
    const entries = correlate(copilot, wire);
    const group = (id) => entries.filter((e) => e.group === `call:${id}`);

    for (const id of [ECHO, PROGRESS, BETA]) {
        const g = group(id);
        assert.ok(g.some((e) => e.lane === "copilot" && e.type === "tool.execution_start"), id);
        assert.ok(g.some((e) => e.lane === "copilot" && e.type === "tool.execution_complete"), id);
        assert.ok(g.some((e) => e.lane === "wire" && e.kind === "request" && e.match === "toolCallId"), id);
        assert.ok(g.some((e) => e.lane === "wire" && e.kind === "response" && e.match === "jsonrpc-id"), id);
    }
    const progress = group(PROGRESS);
    assert.equal(progress.filter((e) => e.type === "tool.execution_progress").length, 3);
    assert.equal(progress.filter((e) => e.method === "notifications/progress" && e.match === "progressToken").length, 3);
});

test("MRTR elicitation joins its tool call through the in-flight call", () => {
    const { copilot, wire } = lanes();
    const g = correlate(copilot, wire).filter((e) => e.group === `call:${REGISTER}`);
    assert.equal(g.find((e) => e.type === "elicitation.requested").match, "open-call");
    assert.equal(g.find((e) => e.type === "elicitation.completed").match, "requestId");
    assert.ok(g.some((e) => e.inputRequests?.includes("elicitation/create")));
});

test("list_changed matches by time only and is labeled that way", () => {
    const { copilot, wire } = lanes();
    const entries = correlate(copilot, wire);
    const c = entries.find((e) => e.type === "mcp.tools.list_changed");
    assert.equal(c.match, "time");
    const peers = entries.filter((e) => e.group === c.group && e.lane === "wire");
    assert.equal(peers.length, 1);
    assert.equal(peers[0].method, "notifications/tools/list_changed");
    // The server sent two (one per stream); the other stays explicitly uncorrelated.
    const other = entries.find((e) => e.method === "notifications/tools/list_changed" && e.group === null);
    assert.ok(other);
});

test("tool calls fall back to name and time when _meta has no toolCallId", () => {
    const at = Date.parse("2026-12-02T01:00:00Z");
    const copilot = [{ lane: "copilot", key: "c1", at, type: "tool.execution_start", toolCallId: "t1", toolName: "echo" }];
    const wire = [{ lane: "wire", key: "w1", at: at + 5, kind: "request", method: "tools/call", id: "1", toolName: "echo", direction: "in" }];
    const [, w] = correlate(copilot, wire);
    assert.deepEqual([w.group, w.match], ["call:t1", "time"]);
});

test("findings name features Copilot didn't surface and link their behavior record", () => {
    const { copilot, wire } = lanes();
    const byId = Object.fromEntries(findings(copilot, wire).map((f) => [f.id, f]));
    for (const id of ["tools", "progress", "elicitation", "tools-list-changed"]) assert.equal(byId[id].status, "observed", id);

    const withoutProgress = copilot.filter((c) => c.type !== "tool.execution_progress");
    const progress = findings(withoutProgress, wire).find((f) => f.id === "progress");
    assert.equal(progress.status, "not observed");
    assert.match(progress.doc, /docs\/copilot-behavior\/progress-and-cancellation\.md$/);

    const logging = findings([], [{ method: "notifications/message" }]).find((f) => f.id === "logging");
    assert.equal(logging.status, "no host event");
});

test("lens store dedupes replayed wire events and stays bounded", () => {
    const lens = createLens({ capacity: 5 });
    for (const e of wireEvents) lens.addWireEvent(e);
    assert.equal(lens.addWireEvent(wireEvents[0]), false, "replay after reconnect is ignored");
    assert.equal(lens.lastWireSeq, wireEvents.at(-1).seq);
    assert.deepEqual(lens.size, { copilot: 0, wire: 5 });
});

test("uncorrelated polling folds into one row per run without hiding real exchanges", () => {
    const { copilot, wire } = lanes();
    const entries = correlate(copilot, wire);
    const folded = collapsePolls(entries);
    assert.ok(folded.length < entries.length);
    assert.equal(folded.filter((e) => e.group).length, entries.filter((e) => e.group).length);
    assert.ok(!folded.some((e) => e.kind !== "poll" && !e.group && e.method === "skills/list"));
    const poll = folded.find((e) => e.kind === "poll");
    assert.match(poll.summary, /^polled (skills|tools)\/list ×\d+/);
    assert.ok(poll.until >= poll.at);
});
