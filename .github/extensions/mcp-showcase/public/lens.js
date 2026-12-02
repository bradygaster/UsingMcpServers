// Copilot lens view: Copilot's MCP session events beside the server's wire
// trace, grouped by the correlation computed in lib/lens.mjs.

const MATCH_LABELS = {
  toolCallId: "toolCallId",
  "jsonrpc-id": "JSON-RPC id",
  progressToken: "progressToken",
  requestId: "requestId",
  "open-call": "in-flight call",
  time: "time only",
};

function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (k === "class") node.className = v;
    else if (k === "style") node.style.cssText = v;
    else node.setAttribute(k, v);
  }
  node.append(...children.filter((c) => c != null));
  return node;
}

function hue(group) {
  let h = 0;
  for (const ch of group) h = (h * 31 + ch.charCodeAt(0)) % 360;
  return h;
}

function time(at) {
  const d = new Date(at);
  return d.toLocaleTimeString([], { hour12: false }) + "." + String(d.getMilliseconds()).padStart(3, "0");
}

function serverStatus(lens) {
  if (!lens.servers) return "checking…";
  if (!Array.isArray(lens.servers)) return `unknown (${lens.servers.error})`;
  const s = lens.servers.find((x) => x.name === lens.serverName);
  return s ? s.status : "not configured in this session";
}

export function renderLens(root, lens) {
  const status = el("dl", { class: "lens-status" },
    el("dt", {}, "Copilot server"), el("dd", {}, el("code", {}, lens.serverName), " · ", serverStatus(lens)),
    el("dt", {}, "Wire trace"), el("dd", {}, lens.trace.status, lens.trace.detail ? el("span", { class: "muted" }, ` · ${lens.trace.detail}`) : null),
  );

  const findings = el("ul", { class: "findings", "aria-label": "Feature findings" });
  for (const f of lens.findings) {
    findings.append(el("li", { class: `finding ${f.status.replace(/ /g, "-")}` },
      el("strong", {}, f.label), ` ${f.status}`,
      f.status === "observed" ? null : el("span", { class: "muted" }, f.copilotTypes.length ? ` (no ${f.copilotTypes.join(", ")})` : " (Copilot has no session event for this)"),
      " · ", el("a", { href: f.doc, target: "_blank", rel: "noreferrer" }, "behavior record")));
  }
  if (!lens.findings.length) findings.append(el("li", { class: "muted" }, "No showcase traffic yet. Ask Copilot to call a showcase tool, for example echo."));

  const lanes = el("div", { class: "lanes", role: "table", "aria-label": "Copilot and wire timeline" },
    el("div", { class: "lane-head", role: "row" }, el("span", { role: "columnheader" }, "Copilot session events"), el("span", { role: "columnheader" }, "Server wire trace")));
  for (const e of lens.entries.slice(-300)) {
    const tag = e.group
      ? el("span", { class: "group", style: `--h:${hue(e.group)}`, title: `group ${e.group}` }, MATCH_LABELS[e.match] ?? e.match)
      : el("span", { class: "group none" }, e.kind === "poll" ? "polling" : "uncorrelated");
    const label = e.lane === "copilot" ? e.type : e.kind === "poll" ? "↔ server" : `${e.direction === "in" ? "→ server" : "← server"}`;
    const cell = el("div", { class: `cell ${e.lane}`, role: "cell" },
      el("div", { class: "meta" }, el("code", {}, e.until && e.until !== e.at ? `${time(e.at)}–${time(e.until)}` : time(e.at)), " ", el("code", {}, label), " ", tag),
      el("div", {}, e.summary));
    const row = el("div", { class: "row", role: "row" });
    if (e.lane === "copilot") row.append(cell, el("div", { role: "cell" }));
    else row.append(el("div", { role: "cell" }), cell);
    lanes.append(row);
  }

  root.replaceChildren(
    el("h2", {}, "Copilot lens"),
    status,
    el("h3", {}, "Findings"),
    findings,
    el("h3", {}, "Timeline"),
    el("p", { class: "muted" }, "Rows sharing a colored tag are the same exchange; the tag names the evidence. \"time only\" matches have no shared id. Uncorrelated list and ping polling is folded into one row per run. Events that open before the canvas aren't captured."),
    lanes,
  );
}

// Wire trace view (#94 scope, built here for #99's every-view walkthrough): the
// lens's wire lane on its own, so the server side of a tour step reads top to bottom.
export function renderWire(root, lens) {
  const rows = lens.entries.filter((e) => e.lane === "wire").slice(-300);
  const table = el("table", { class: "wire-table", "aria-label": "Wire trace" },
    el("thead", {}, el("tr", {}, el("th", {}, "Time"), el("th", {}, "Direction"), el("th", {}, "Kind"), el("th", {}, "Method"), el("th", {}, "Summary"))));
  const body = el("tbody");
  for (const e of rows) {
    body.append(el("tr", {},
      el("td", {}, el("code", {}, e.until && e.until !== e.at ? `${time(e.at)}–${time(e.until)}` : time(e.at))),
      el("td", {}, e.kind === "poll" ? "↔" : e.direction === "in" ? "→ server" : "← server"),
      el("td", {}, e.kind),
      el("td", {}, e.method ? el("code", {}, e.method) : ""),
      el("td", {}, e.summary ?? "")));
  }
  table.append(body);
  root.replaceChildren(
    el("h2", {}, "Wire trace"),
    el("p", {}, "Trace: ", lens.trace.status, lens.trace.detail ? el("span", { class: "muted" }, ` · ${lens.trace.detail}`) : null),
    el("p", { class: "muted" }, "JSON-RPC traffic the showcase server saw from every client (Copilot, the Live client, the Inspector), from its trace stream. Polling runs are folded into one row. The Copilot lens tab shows the same rows beside Copilot's own events."),
    rows.length ? table : el("p", { class: "muted" }, "No traffic yet. Start the server with --Showcase:Trace:Enabled=true and ask Copilot to call a showcase tool."),
  );
}
