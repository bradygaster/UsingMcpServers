// Live client view: drives lib/live-client.mjs through /api/client/* and
// renders its state from the `client` server-sent event. Static parts (forms,
// open dialogs) are built once and kept, so streamed updates don't wipe input.

export function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (v == null || v === false) continue;
    if (k === "class") node.className = v;
    else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
    else if (k === "value") node.value = v;
    else if (k === "checked") node.checked = v;
    else node.setAttribute(k, v === true ? "" : v);
  }
  node.append(...children.flat().filter((c) => c != null && c !== false));
  return node;
}

export function fill(node, ...children) {
  node.replaceChildren(...children.flat().filter((c) => c != null && c !== false));
}

export async function api(op, body = {}) {
  const res = await fetch(`api/client/${op}`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify(body),
  });
  const json = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(json.error?.message ?? `HTTP ${res.status}`);
  return json.result;
}

function time(at) {
  const d = new Date(at);
  return d.toLocaleTimeString([], { hour12: false }) + "." + String(d.getMilliseconds()).padStart(3, "0");
}

const json = (v) => JSON.stringify(v, null, 2);

// ---------- JSON Schema → form ----------

function enumOptions(schema) {
  if (Array.isArray(schema.enum)) return schema.enum.map((v, i) => ({ value: v, label: schema.enumNames?.[i] ?? String(v) }));
  const list = schema.oneOf ?? schema.anyOf;
  if (Array.isArray(list) && list.every((o) => "const" in o)) return list.map((o) => ({ value: o.const, label: o.title ?? String(o.const) }));
  return null;
}

function multiOptions(schema) {
  if (schema.type !== "array" || !schema.items) return null;
  return enumOptions(schema.items);
}

function isSimple(schema) {
  if (!schema || typeof schema !== "object") return false;
  if (enumOptions(schema) || multiOptions(schema)) return true;
  return ["string", "number", "integer", "boolean"].includes(schema.type);
}

/** Builds inputs for an object schema; returns { node, read() }. */
function schemaForm(schema, { idPrefix }) {
  const props = schema?.properties ?? {};
  const required = new Set(schema?.required ?? []);
  const readers = [];
  const rows = Object.entries(props).map(([name, prop]) => {
    const id = `${idPrefix}-${name}`;
    const label = el("label", { for: id }, prop.title ?? name, required.has(name) ? el("span", { class: "req", title: "required" }, " *") : null);
    const hint = prop.description ? el("div", { class: "hint" }, prop.description) : null;
    let input;
    let read;
    const multi = multiOptions(prop);
    const single = enumOptions(prop);
    if (multi) {
      const defaults = new Set(prop.default ?? []);
      const boxes = multi.map((o, i) => el("label", { class: "check" }, el("input", { type: "checkbox", id: i ? null : id, "data-value": JSON.stringify(o.value), checked: defaults.has(o.value) }), " ", o.label));
      input = el("div", { class: "checks" }, boxes);
      read = () => boxes.map((b) => b.querySelector("input")).filter((i) => i.checked).map((i) => JSON.parse(i.dataset.value));
    } else if (single) {
      input = el("select", { id }, required.has(name) ? null : el("option", { value: "" }, "—"), single.map((o) => el("option", { value: JSON.stringify(o.value) }, o.label)));
      if (prop.default !== undefined) input.value = JSON.stringify(prop.default);
      read = () => (input.value === "" ? undefined : JSON.parse(input.value));
    } else if (prop.type === "boolean") {
      input = el("input", { type: "checkbox", id, checked: prop.default === true });
      read = () => input.checked;
    } else if (prop.type === "number" || prop.type === "integer") {
      input = el("input", { type: "number", id, step: prop.type === "integer" ? "1" : "any", min: prop.minimum, max: prop.maximum, value: prop.default });
      read = () => (input.value === "" ? undefined : Number(input.value));
    } else if (prop.type === "string") {
      const type = { email: "email", uri: "url", date: "date", "date-time": "datetime-local" }[prop.format] ?? "text";
      input = el("input", { type, id, minlength: prop.minLength, maxlength: prop.maxLength, value: prop.default, placeholder: prop.format ?? "" });
      read = () => (input.value === "" ? undefined : input.value);
    } else {
      input = el("textarea", { id, rows: 4, class: "code", placeholder: "JSON value" }, prop.default !== undefined ? json(prop.default) : "");
      read = () => {
        if (!input.value.trim()) return undefined;
        try {
          return JSON.parse(input.value);
        } catch {
          throw new Error(`${name}: not valid JSON`);
        }
      };
    }
    readers.push([name, read]);
    return el("div", { class: "field" }, label, input, hint);
  });
  return {
    node: el("div", { class: "form" }, rows.length ? rows : el("p", { class: "muted" }, "No arguments.")),
    read() {
      const out = {};
      for (const [name, read] of readers) {
        const v = read();
        if (v !== undefined) out[name] = v;
      }
      return out;
    },
  };
}

// ---------- content rendering ----------

function renderContent(item) {
  if (!item || typeof item !== "object") return el("pre", { class: "code" }, String(item));
  if (item.type === "text" || (typeof item.text === "string" && !item.type)) return el("pre", { class: "text" }, item.text);
  if (item.type === "image") return el("img", { class: "content-img", alt: "Image content", src: `data:${item.mimeType};base64,${item.data}` });
  if (item.type === "audio") return el("audio", { controls: true, src: `data:${item.mimeType};base64,${item.data}` });
  if (item.type === "resource_link") return el("div", { class: "chip-row" }, el("span", { class: "chip" }, "resource_link"), el("code", {}, item.uri), item.name ? ` ${item.name}` : null);
  if (item.type === "resource") {
    const r = item.resource ?? {};
    return el("div", {}, el("div", { class: "chip-row" }, el("span", { class: "chip" }, "embedded resource"), el("code", {}, r.uri)), r.text ? el("pre", { class: "text" }, r.text) : el("span", { class: "muted" }, `${r.mimeType ?? "blob"}`));
  }
  if (item.uri && (item.text || item.blob)) return el("div", {}, el("code", {}, item.uri), item.text ? el("pre", { class: "text" }, item.text) : el("span", { class: "muted" }, ` ${item.mimeType ?? "blob"}`));
  return el("pre", { class: "code" }, json(item));
}

function renderResult(run) {
  if (run.error) return el("div", { class: "error" }, `${run.error.name}${run.error.code != null ? ` (${run.error.code})` : ""}: ${run.error.message}`);
  const r = run.result;
  if (!r) return null;
  const parts = [];
  if (r.isError) parts.push(el("div", { class: "error" }, "isError: true (a tool error the model can see and recover from)"));
  if (r.description) parts.push(el("p", { class: "muted" }, r.description));
  for (const m of r.messages ?? []) parts.push(el("div", { class: "message" }, el("span", { class: "chip" }, m.role), renderContent(m.content)));
  for (const c of r.content ?? []) parts.push(renderContent(c));
  for (const c of r.contents ?? []) parts.push(renderContent(c));
  if (r.structuredContent !== undefined) parts.push(el("details", {}, el("summary", {}, "structuredContent"), el("pre", { class: "code" }, json(r.structuredContent))));
  if (r._meta) parts.push(el("details", {}, el("summary", {}, "_meta"), el("pre", { class: "code" }, json(r._meta))));
  if (!parts.length) parts.push(el("pre", { class: "code" }, json(r)));
  return el("div", { class: "result" }, parts);
}

// ---------- view ----------

export function mountClient(panel) {
  let state = null;
  let selected = null;
  let catalogSig = "";
  const dialogs = new Map();

  const notice = el("div", { class: "notice", role: "status", "aria-live": "polite" });
  function flash(message, isError = false) {
    notice.textContent = message;
    notice.classList.toggle("error", isError);
  }
  async function act(op, body, done) {
    try {
      const result = await api(op, body);
      flash("");
      done?.(result);
      return result;
    } catch (error) {
      flash(error.message, true);
    }
  }

  // toolbar
  const eraSelect = el("select", { id: "lc-era", "aria-label": "Protocol revision" });
  const connectBtn = el("button", { type: "button", class: "primary", onclick: () => act("connect", { era: eraSelect.value }) }, "Connect");
  const disconnectBtn = el("button", { type: "button", onclick: () => act("disconnect") }, "Disconnect");
  const status = el("span", { class: "lc-status" });
  const logSelect = el("select", { id: "lc-log", "aria-label": "Log level", onchange: () => act("loglevel", { level: logSelect.value || null }) });
  const toolbar = el("div", { class: "lc-toolbar" },
    el("label", { for: "lc-era" }, "Protocol"), eraSelect, connectBtn, disconnectBtn, status,
    el("span", { class: "spacer" }),
    el("label", { for: "lc-log" }, "Log level"), logSelect,
    el("button", { type: "button", onclick: () => act("clear") }, "Clear"));
  const serverInfo = el("div", { class: "lc-server muted" });

  // columns
  const catalog = el("nav", { class: "lc-catalog", "aria-label": "Demos" });
  const detail = el("section", { class: "lc-detail", "aria-label": "Selected demo" }, el("p", { class: "muted" }, "Pick a demo from the list to see its inputs and run it. Connect first if the status says disconnected."));
  const pending = el("section", { class: "lc-pending", "aria-label": "Server requests waiting for you" });
  const runs = el("section", { class: "lc-runs", "aria-label": "Runs" });

  const rootsList = el("ul", { class: "lc-list" });
  const rootUri = el("input", { type: "text", placeholder: "file:///path/to/folder", "aria-label": "Root URI" });
  const rootName = el("input", { type: "text", placeholder: "name", "aria-label": "Root name", size: 8 });
  const roots = el("details", { class: "box", open: true }, el("summary", {}, "Roots"),
    el("p", { class: "hint" }, "Answered automatically to roots/list. Changes send notifications/roots/list_changed on 2025-11-25; 2026-07-28 has no such notification."),
    rootsList,
    el("div", { class: "row" }, rootUri, rootName, el("button", { type: "button", onclick: () => {
      if (!rootUri.value.trim()) return;
      act("roots", { roots: [...state.roots, { uri: rootUri.value.trim(), name: rootName.value.trim() || undefined }] }, () => (rootUri.value = rootName.value = ""));
    } }, "Add")));

  const subUri = el("input", { type: "text", list: "lc-resource-uris", placeholder: "showcase://notes/todo", "aria-label": "Resource URI" });
  const subsList = el("ul", { class: "lc-list" });
  const subsHint = el("p", { class: "hint" });
  const subs = el("details", { class: "box", open: true }, el("summary", {}, "Subscriptions"), subsHint, subsList,
    el("datalist", { id: "lc-resource-uris" }),
    el("div", { class: "row" }, subUri, el("button", { type: "button", onclick: () => subUri.value && act("subscribe", { uri: subUri.value }, () => (subUri.value = "")) }, "Subscribe")));

  const feedFilter = new Set();
  const feedKinds = ["notification", "progress", "request", "response", "task", "cancel", "info", "error"];
  const feedChips = el("div", { class: "chip-row" }, feedKinds.map((k) => el("label", { class: "check" }, el("input", { type: "checkbox", checked: true, onchange: (e) => (e.target.checked ? feedFilter.delete(k) : feedFilter.add(k), renderFeed()) }), ` ${k}`)));
  const feedList = el("ol", { class: "lc-feed", reversed: true });
  const feed = el("details", { class: "box", open: true }, el("summary", {}, "Notifications and events"), feedChips, feedList);

  fill(panel, el("div", { class: "lc" }, toolbar, serverInfo, notice,
    el("div", { class: "lc-grid" }, catalog, el("div", { class: "lc-main" }, pending, detail, runs), el("div", { class: "lc-side" }, roots, subs, feed))));

  function renderToolbar() {
    if (!eraSelect.options.length) {
      for (const era of state.eras) eraSelect.append(el("option", { value: era }, era === "2026-07-28" ? "2026-07-28 (stateless)" : "2025-11-25 (session)"));
      logSelect.append(el("option", { value: "" }, "off"), ...state.logLevels.map((l) => el("option", { value: l }, l)));
    }
    if (state.era && document.activeElement !== eraSelect) eraSelect.value = state.era;
    if (document.activeElement !== logSelect) logSelect.value = state.logLevel ?? "";
    status.textContent = state.status + (state.error ? `: ${state.error}` : "");
    status.dataset.status = state.status;
    connectBtn.textContent = state.status === "connected" ? "Reconnect" : "Connect";
    disconnectBtn.disabled = state.status !== "connected";
    const s = state.server;
    fill(serverInfo, ...(s
      ? [`${s.info?.title ?? s.info?.name} ${s.info?.version ?? ""} · protocol `, el("code", {}, s.protocolVersion),
        ` · capabilities: ${Object.keys(s.capabilities ?? {}).join(", ")}`,
        ` · tasks: ${typeof s.tasks === "string" ? s.tasks : s.tasks?.execution ? "available" : "not advertised"}`,
        s.instructions ? el("details", {}, el("summary", {}, "Server instructions"), el("pre", { class: "text" }, s.instructions)) : null]
      : [`Server: ${state.serverUrl}`]).filter(Boolean));
  }

  function renderCatalog() {
    const c = state.catalog;
    const sig = c ? JSON.stringify([c.groups.map((g) => g.tools.map((t) => t.name)), c.prompts.map((p) => p.name), c.resources.map((r) => r.uri), c.templates.map((t) => t.uriTemplate)]) : "";
    if (sig === catalogSig) return;
    catalogSig = sig;
    if (!c) return fill(catalog, el("p", { class: "muted" }, "Not connected."));
    const item = (label, sel, title) => el("li", {}, el("button", { type: "button", class: "link", title, "aria-current": selected && selected.key === sel.key ? "true" : null, onclick: () => select(sel) }, label));
    const pageNote = Object.entries(c.pages).filter(([, n]) => n > 1).map(([k, n]) => `${k}: ${n} pages`).join(", ");
    fill(catalog, 
      ...c.groups.map((g) => el("details", { open: true, "data-feature": g.id }, el("summary", {}, g.label, el("span", { class: "count" }, String(g.tools.length))),
        el("ul", {}, g.tools.map((t) => item(t.name, { key: `tool:${t.name}`, kind: "tool", name: t.name, schema: t.inputSchema, item: t, feature: g }, t.description))))),
      el("details", { open: true }, el("summary", {}, "Prompts", el("span", { class: "count" }, String(c.prompts.length))),
        el("ul", {}, c.prompts.map((p) => item(p.name, { key: `prompt:${p.name}`, kind: "prompt", name: p.name, item: p, schema: promptSchema(p) }, p.description)))),
      el("details", { open: true }, el("summary", {}, "Resources", el("span", { class: "count" }, String(c.resources.length + c.templates.length))),
        el("ul", {}, c.resources.map((r) => item(r.uri, { key: `resource:${r.uri}`, kind: "resource", name: r.uri, item: r }, r.description)),
          c.templates.map((t) => item(t.uriTemplate, { key: `template:${t.uriTemplate}`, kind: "template", name: t.uriTemplate, item: t, schema: templateSchema(t.uriTemplate) }, t.description)))),
      pageNote ? el("p", { class: "hint" }, `Pagination: ${pageNote}`) : null,
    );
    const datalist = panel.querySelector("#lc-resource-uris");
    fill(datalist, ...c.resources.map((r) => el("option", { value: r.uri })));
  }

  function promptSchema(p) {
    return { type: "object", properties: Object.fromEntries((p.arguments ?? []).map((a) => [a.name, { type: "string", title: a.title ?? a.name, description: a.description }])), required: (p.arguments ?? []).filter((a) => a.required).map((a) => a.name) };
  }

  function templateSchema(uriTemplate) {
    const vars = [...uriTemplate.matchAll(/\{([^}]+)\}/g)].map((m) => m[1]);
    return { type: "object", properties: Object.fromEntries(vars.map((v) => [v, { type: "string" }])), required: vars };
  }

  // Suggestions from completion/complete as the user types a prompt or template argument.
  function attachCompletion(form, sel) {
    const ref = sel.kind === "prompt" ? { type: "ref/prompt", name: sel.name } : { type: "ref/resource", uri: sel.name };
    for (const input of form.node.querySelectorAll("input[type=text]")) {
      const name = input.id.slice("lc-arg-".length);
      const list = el("datalist", { id: `${input.id}-list` });
      input.setAttribute("list", list.id);
      input.after(list);
      let timer;
      const ask = () => {
        clearTimeout(timer);
        timer = setTimeout(async () => {
          let context;
          try {
            context = { arguments: Object.fromEntries(Object.entries(form.read()).filter(([k]) => k !== name).map(([k, v]) => [k, String(v)])) };
          } catch {}
          const completion = await api("complete", { ref, argument: { name, value: input.value }, context }).catch(() => null);
          if (completion) fill(list, ...completion.values.map((v) => el("option", { value: v })));
        }, 150);
      };
      input.addEventListener("input", ask);
      input.addEventListener("focus", ask);
    }
  }

  function select(sel) {
    selected = sel;
    for (const b of catalog.querySelectorAll("button.link")) b.removeAttribute("aria-current");
    [...catalog.querySelectorAll("button.link")].find((b) => b.textContent === sel.name)?.setAttribute("aria-current", "true");
    const form = sel.schema ? schemaForm(sel.schema, { idPrefix: "lc-arg" }) : null;
    if (form && (sel.kind === "prompt" || sel.kind === "template")) attachCompletion(form, sel);
    const complex = sel.kind === "tool" && Object.values(sel.schema?.properties ?? {}).some((p) => !isSimple(p));
    const raw = el("textarea", { class: "code", rows: 8, "aria-label": "Arguments as JSON" }, "{}");
    const useRaw = el("input", { type: "checkbox", id: "lc-raw", checked: false });
    const runBtn = el("button", { type: "button", class: "primary", onclick: () => {
      let args;
      try {
        args = useRaw.checked ? JSON.parse(raw.value || "{}") : form ? form.read() : {};
      } catch (error) {
        return flash(error.message, true);
      }
      if (sel.kind === "template") {
        const uri = sel.name.replace(/\{([^}]+)\}/g, (_, v) => encodeURIComponent(args[v] ?? ""));
        return act("run", { kind: "resource", name: uri });
      }
      act("run", { kind: sel.kind, name: sel.name, args: sel.kind === "resource" ? {} : args });
    } }, sel.kind === "resource" || sel.kind === "template" ? "Read" : sel.kind === "prompt" ? "Get prompt" : "Run");
    const extra = [];
    if (sel.kind === "tool" && sel.item.annotations) {
      extra.push(el("div", { class: "chip-row" }, Object.entries(sel.item.annotations).map(([k, v]) => el("span", { class: "chip" }, `${k}: ${v}`))));
    }
    if (sel.feature?.doc) extra.push(el("p", { class: "hint" }, "What Copilot does with this: ", el("code", {}, `docs/copilot-behavior/${sel.feature.doc}`)));
    fill(detail, 
      el("h2", {}, sel.name),
      sel.item.description ? el("p", {}, sel.item.description) : null,
      ...extra,
      form ? form.node : null,
      sel.kind === "tool" ? el("div", {}, el("label", { class: "check" }, useRaw, " Edit arguments as JSON", complex ? " (this schema has nested or composed parts)" : ""), raw) : null,
      sel.kind === "tool" ? el("details", {}, el("summary", {}, "inputSchema"), el("pre", { class: "code" }, json(sel.schema))) : null,
      el("div", { class: "row" }, runBtn),
    );
    raw.hidden = !useRaw.checked;
    useRaw.addEventListener("change", () => {
      raw.hidden = !useRaw.checked;
      if (useRaw.checked && form) {
        try {
          raw.value = json(form.read());
        } catch {}
      }
    });
    if (complex) useRaw.click();
  }

  function elicitationDialog(p) {
    const params = p.params ?? {};
    const respond = (action, content) => act("answer", { pendingId: p.id, response: { action, ...(content ? { content } : {}) } });
    if (params.mode === "url") {
      return el("div", {},
        el("p", {}, params.message),
        el("p", {}, el("a", { href: params.url, target: "_blank", rel: "noopener noreferrer" }, params.url)),
        el("p", { class: "hint" }, "URL mode: the client never sees what you enter on that page. Accept once you've finished there."),
        el("div", { class: "row" },
          el("button", { type: "button", class: "primary", onclick: () => respond("accept") }, "Accept (I finished)"),
          el("button", { type: "button", onclick: () => respond("decline") }, "Decline"),
          el("button", { type: "button", onclick: () => respond("cancel") }, "Cancel")));
    }
    const form = schemaForm(params.requestedSchema, { idPrefix: `lc-el-${p.id}` });
    return el("div", {},
      el("p", {}, params.message),
      form.node,
      el("div", { class: "row" },
        el("button", { type: "button", class: "primary", onclick: () => {
          try {
            respond("accept", form.read());
          } catch (error) {
            flash(error.message, true);
          }
        } }, "Accept"),
        el("button", { type: "button", onclick: () => respond("decline") }, "Decline"),
        el("button", { type: "button", onclick: () => respond("cancel") }, "Cancel")));
  }

  function samplingDialog(p) {
    const params = p.params ?? {};
    const text = el("textarea", { rows: 4, "aria-label": "Response text" });
    const model = el("input", { type: "text", value: "canvas-user", "aria-label": "Model name" });
    return el("div", {},
      params.systemPrompt ? el("p", {}, el("strong", {}, "System prompt: "), params.systemPrompt) : null,
      ...(params.messages ?? []).map((m) => el("div", { class: "message" }, el("span", { class: "chip" }, m.role), renderContent(m.content))),
      el("p", { class: "hint" }, `maxTokens: ${params.maxTokens ?? "—"}`, params.modelPreferences ? ` · modelPreferences: ${JSON.stringify(params.modelPreferences)}` : "", params.tools ? ` · tools offered: ${params.tools.map((t) => t.name).join(", ")}` : ""),
      el("p", { class: "hint" }, "You are the model. Write the reply the server gets back."),
      text,
      el("div", { class: "row" }, el("label", {}, "model ", model),
        el("button", { type: "button", class: "primary", onclick: () => act("answer", { pendingId: p.id, response: { action: "accept", text: text.value, model: model.value } }) }, "Send reply"),
        el("button", { type: "button", onclick: () => act("answer", { pendingId: p.id, response: { action: "decline" } }) }, "Decline")));
  }

  function renderPending() {
    const ids = new Set(state.pending.map((p) => p.id));
    for (const [id, node] of dialogs) if (!ids.has(id)) node.remove(), dialogs.delete(id);
    for (const p of state.pending) {
      if (dialogs.has(p.id)) continue;
      const run = state.runs.find((r) => r.id === p.runId);
      const title = p.kind === "sampling" ? "sampling/createMessage" : `elicitation/create (${p.params?.mode ?? "form"})`;
      const node = el("article", { class: "dialog", "aria-label": title },
        el("header", {}, el("strong", {}, title), run ? el("span", { class: "muted" }, ` for ${run.name}${run.task ? ` · task ${run.task.status}` : ""}`) : null),
        p.kind === "sampling" ? samplingDialog(p) : elicitationDialog(p));
      dialogs.set(p.id, node);
      pending.append(node);
      node.querySelector("input, select, textarea, button")?.focus();
    }
  }

  const toggled = new Map();
  function renderRuns() {
    const list = [...state.runs].reverse();
    fill(runs, 
      el("h3", {}, "Runs"),
      list.length ? null : el("p", { class: "muted" }, "Nothing run yet."),
      ...list.map((run) => {
        const last = run.progress.at(-1);
        const active = run.status === "running" || run.status === "awaiting_input";
        const det = el("details", { open: toggled.get(run.id) ?? (active || run.id === list[0]?.id) },
          el("summary", {},
            el("span", { class: `badge ${run.status}` }, run.status.replace("_", " ")), " ",
            el("strong", {}, run.name || run.kind), " ",
            el("span", { class: "muted" }, `${run.kind} · ${time(run.startedAt)}${run.endedAt ? ` · ${run.endedAt - run.startedAt} ms` : ""}`)),
          run.task ? el("p", {}, el("span", { class: "chip" }, "task"), ` ${run.task.taskId} · ${run.task.status}${run.task.statusMessage ? ` · ${run.task.statusMessage}` : ""}${run.task.pollInterval ? ` · poll ${run.task.pollInterval} ms` : ""}`) : null,
          last ? el("div", { class: "progress" }, el("progress", { max: last.total ?? 1, value: last.total ? last.progress : undefined }), ` ${last.progress}${last.total ? `/${last.total}` : ""} ${last.message ?? ""}`) : null,
          active ? el("button", { type: "button", onclick: () => act("cancel", { runId: run.id }) }, run.task ? "Cancel task" : "Cancel") : null,
          el("details", {}, el("summary", {}, "arguments"), el("pre", { class: "code" }, json(run.args))),
          renderResult(run));
        // The toggle event also fires for the initial open attribute, so record clicks instead.
        det.querySelector("summary").addEventListener("click", () => toggled.set(run.id, !det.open));
        return det;
      }));
  }

  function renderSide() {
    fill(rootsList, ...state.roots.map((r, i) => el("li", {}, el("code", {}, r.uri), r.name ? ` ${r.name} ` : " ",
      el("button", { type: "button", class: "link", "aria-label": `Remove root ${r.uri}`, onclick: () => act("roots", { roots: state.roots.filter((_, j) => j !== i) }) }, "remove"))));
    subsHint.textContent = state.era === "2026-07-28"
      ? `subscriptions/listen stream${state.listening?.error ? ` failed: ${state.listening.error}` : state.listening ? " open (tools, prompts and resources list_changed, plus these resources)" : " not open"}.`
      : "resources/subscribe on the session. Updates arrive on the session's GET stream.";
    fill(subsList, ...state.subscriptions.map((uri) => el("li", {}, el("code", {}, uri), " ",
      el("button", { type: "button", class: "link", "aria-label": `Unsubscribe ${uri}`, onclick: () => act("unsubscribe", { uri }) }, "unsubscribe"))));
    renderFeed();
  }

  function renderFeed() {
    const items = state.feed.filter((f) => !feedFilter.has(f.kind)).slice(-150).reverse();
    fill(feedList, ...items.map((f) => el("li", { class: `feed-${f.kind}` },
      el("span", { class: "muted" }, time(f.at)), " ", el("span", { class: "chip" }, f.kind), " ", el("code", {}, f.method),
      el("details", {}, el("summary", {}, summarize(f)), el("pre", { class: "code" }, json(f.detail))))));
  }

  function summarize(f) {
    const d = f.detail ?? {};
    if (f.method === "notifications/message") return `[${d.level}] ${typeof d.data === "string" ? d.data : JSON.stringify(d.data)}`;
    if (f.method === "notifications/progress") return `${d.progress}${d.total ? `/${d.total}` : ""} ${d.message ?? ""}`;
    if (f.method === "notifications/resources/updated") return d.uri;
    if (f.kind === "task") return `${d.taskId} → ${d.status}${d.statusMessage ? `: ${d.statusMessage}` : ""}`;
    if (f.kind === "error") return d.message;
    return "details";
  }

  return {
    update(next) {
      state = next;
      renderToolbar();
      renderCatalog();
      renderPending();
      renderRuns();
      renderSide();
    },
  };
}
