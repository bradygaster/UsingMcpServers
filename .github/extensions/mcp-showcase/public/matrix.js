// Matrix view: the feature × Copilot-surface grid from docs/behavior-matrix.md,
// served fresh by GET api/matrix, with a detail pane that renders the behavior
// record (GET api/matrix/record?id=) on every open, so edits show on refresh.

import { renderMarkdown } from "./markdown.js";

function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (v == null || v === false) continue;
    if (k === "class") node.className = v;
    else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
    else if (k === "value") node.value = v;
    else node.setAttribute(k, v === true ? "" : v);
  }
  node.append(...children.flat().filter((c) => c != null && c !== false));
  return node;
}

const slug = (status) => (status ?? "missing").toLowerCase().replace(/\s+/g, "-");
const chip = (status) => el("span", { class: `chip status-${slug(status)}` }, status ?? "No status");
const link = (l) => el("a", { href: l.url ?? l.href, target: "_blank", rel: "noreferrer" }, l.text || l.path || l.href);

async function getJson(path) {
  const res = await fetch(path, { cache: "no-store" });
  const body = await res.json().catch(() => ({ error: { message: `HTTP ${res.status}` } }));
  if (!res.ok) throw Object.assign(new Error(body.error?.message ?? `HTTP ${res.status}`), { problems: body.error?.problems ?? [] });
  return body;
}

/** Mounts the Matrix view into `root`. `goTo(viewId)` switches canvas tabs. */
export function mountMatrix(root, { goTo }) {
  let matrix = null;
  let selected = null;
  let lastSeq = 0;
  const filters = { surface: "all", status: "all", revision: "all" };

  const status = el("p", { class: "muted", role: "status" }, "Loading the matrix…");
  const surfaceSel = el("select", { "aria-label": "Surface", onchange: (e) => ((filters.surface = e.target.value), draw()) });
  const statusSel = el("select", { "aria-label": "Status", onchange: (e) => ((filters.status = e.target.value), draw()) });
  const revisionSel = el("select", { "aria-label": "Spec version", onchange: (e) => ((filters.revision = e.target.value), draw()) });
  const toolbar = el("div", { class: "matrix-toolbar" },
    el("label", {}, "Surface ", surfaceSel),
    el("label", {}, "Status ", statusSel),
    el("label", {}, "Spec version ", revisionSel),
    el("button", { type: "button", onclick: () => load() }, "Refresh"),
    status);
  const grid = el("div", { class: "matrix-grid" });
  const detail = el("aside", { class: "matrix-detail", "aria-live": "polite" }, el("p", { class: "muted" }, "Select a feature to read its behavior record."));
  root.replaceChildren(el("div", { class: "matrix" }, toolbar, el("div", { class: "matrix-body" }, grid, detail)));

  function options(select, values, current) {
    select.replaceChildren(...values.map(([value, label]) => el("option", { value, selected: value === current }, label)));
    select.value = values.some(([v]) => v === current) ? current : "all";
  }

  function visibleColumns() {
    return matrix.surfaces.map((s, i) => ({ ...s, index: i })).filter((s) => filters.surface === "all" || s.name === filters.surface);
  }

  function visibleRows(columns) {
    return matrix.rows.filter((row) => {
      // A row with no record (no revisions listed) applies to every revision.
      if (filters.revision !== "all" && row.revisions.length && !row.revisions.includes(filters.revision)) return false;
      if (filters.status !== "all" && !columns.some((c) => row.support[c.index].status === filters.status)) return false;
      return true;
    });
  }

  function draw() {
    if (!matrix) return;
    const columns = visibleColumns();
    const rows = visibleRows(columns);
    const table = el("table", { class: "matrix-table" },
      el("thead", {}, el("tr", {},
        el("th", { scope: "col" }, "Feature"),
        el("th", { scope: "col" }, "Spec"),
        ...columns.map((c) => el("th", { scope: "col" }, c.name, el("div", { class: "muted small" }, [c.version, c.date].filter((x) => x && x !== "—").join(" · ") || "not captured"))))),
      el("tbody", {}, rows.map((row) => el("tr", {
        "data-feature": row.id,
        class: row.id === selected ? "selected" : null,
        tabindex: "0",
        "aria-selected": String(row.id === selected),
        onclick: () => open(row.id),
        onkeydown: (e) => (e.key === "Enter" || e.key === " ") && (e.preventDefault(), open(row.id)),
      },
        el("th", { scope: "row" }, row.feature, el("div", { class: "muted small" }, `#${row.issue}`)),
        el("td", { class: "small" }, row.revisions.length ? row.revisions.join(", ") : "any"),
        ...columns.map((c) => {
          const s = row.support[c.index];
          return el("td", { title: s.text }, chip(s.status), el("div", { class: "muted small" }, [s.version, s.date].filter((x) => x && x !== "—").join(" · ")));
        })))));
    grid.replaceChildren(rows.length ? table : el("p", { class: "muted" }, "No features match these filters."));
    status.textContent = `${rows.length} of ${matrix.rows.length} features · ${matrix.source.matrix}`;
  }

  async function open(id) {
    selected = id;
    draw();
    grid.querySelector(`tr[data-feature="${CSS.escape(id)}"]`)?.scrollIntoView({ block: "nearest" });
    const row = matrix?.rows.find((r) => r.id === id);
    if (!row) return detail.replaceChildren(el("p", { class: "error" }, `No feature '${id}' in the matrix.`));
    const jumps = el("div", { class: "matrix-jumps" },
      el("button", { type: "button", disabled: !row.liveFeature, title: row.liveFeature ? null : "The Live client has no catalog group for this feature", onclick: () => jumpToClient(row.liveFeature) }, "Open in Live client"),
      el("button", { type: "button", onclick: () => jumpToLens(row.id) }, "Open in Copilot lens"));
    const refs = el("dl", { class: "matrix-refs" },
      el("dt", {}, "Issue"), el("dd", {}, el("a", { href: row.issueUrl, target: "_blank", rel: "noreferrer" }, `#${row.issue}`)),
      ...[["Code", row.code], ["Tests", row.tests], ["Evidence", row.evidence]].flatMap(([label, cell]) => [
        el("dt", {}, label),
        el("dd", {}, cell.links.length ? cell.links.flatMap((l, i) => [i ? ", " : null, link(l)]) : cell.text || "—"),
      ]));
    const support = el("ul", { class: "matrix-support" }, row.support.map((s) => el("li", {}, el("strong", {}, s.surface), " ", chip(s.status), el("div", { class: "small" }, s.text))));
    const body = el("div", { class: "markdown" }, el("p", { class: "muted" }, "Loading the record…"));
    detail.replaceChildren(el("h2", {}, row.feature), jumps, support, refs, body);
    if (!row.record) return body.replaceChildren(el("p", { class: "muted" }, "This row has no behavior record; see its evidence link."));
    try {
      const record = await getJson(`api/matrix/record?id=${encodeURIComponent(id)}`);
      if (selected !== id) return;
      body.replaceChildren(el("p", { class: "muted small" }, link({ url: record.url, text: record.path })), renderMarkdown(record.markdown, record.url));
    } catch (error) {
      body.replaceChildren(el("p", { class: "error" }, error.message));
    }
  }

  function jumpToClient(feature) {
    goTo("client");
    const group = document.querySelector(`#panel-client details[data-feature="${CSS.escape(feature)}"]`);
    if (!group) return;
    group.open = true;
    group.scrollIntoView({ block: "start" });
    flash(group);
  }

  function jumpToLens(id) {
    goTo("lens");
    const finding = [...document.querySelectorAll("#panel-lens .finding")].find((f) => f.querySelector(`a[href$="/${id}.md"]`));
    if (!finding) return;
    finding.scrollIntoView({ block: "center" });
    flash(finding);
  }

  function flash(node) {
    node.classList.add("matrix-flash");
    setTimeout(() => node.classList.remove("matrix-flash"), 1600);
  }

  async function load() {
    status.textContent = "Loading the matrix…";
    try {
      matrix = await getJson("api/matrix");
    } catch (error) {
      matrix = null;
      status.textContent = "";
      grid.replaceChildren(el("div", { class: "error" },
        el("p", {}, `Couldn't load the matrix: ${error.message}`),
        error.problems.length ? el("ul", {}, error.problems.map((p) => el("li", {}, p))) : null));
      return;
    }
    options(surfaceSel, [["all", "All surfaces"], ...matrix.surfaces.map((s) => [s.name, s.name])], filters.surface);
    options(statusSel, [["all", "Any status"], ...matrix.statuses.map((s) => [s, s])], filters.status);
    options(revisionSel, [["all", "Any revision"], ...matrix.revisions.map((r) => [r, r])], filters.revision);
    filters.surface = surfaceSel.value;
    filters.status = statusSel.value;
    filters.revision = revisionSel.value;
    draw();
    if (selected) await open(selected);
  }

  const ready = load();
  return {
    /** Applies a `matrixFocus` from server state (set by the show_feature action). */
    async focus(focus) {
      if (!focus || focus.seq <= lastSeq) return;
      lastSeq = focus.seq;
      await ready;
      if (!matrix?.rows.some((r) => r.id === focus.feature)) await load();
      filters.surface = filters.status = filters.revision = "all";
      surfaceSel.value = statusSel.value = revisionSel.value = "all";
      await open(focus.feature);
    },
  };
}
