// Tour view (#99): one step per matrix row, served by GET api/tour. The server
// holds the current step (start_tour and the panel share it); this view
// renders it and posts navigation and "Ask Copilot to try this".

function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (v == null || v === false) continue;
    if (k === "class") node.className = v;
    else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
    else node.setAttribute(k, v === true ? "" : v);
  }
  node.append(...children.flat().filter((c) => c != null && c !== false));
  return node;
}

const slug = (status) => (status ?? "missing").toLowerCase().replace(/\s+/g, "-");

async function post(path, body) {
  const res = await fetch(path, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
  const json = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(json.error?.message ?? `HTTP ${res.status}`);
  return json.result;
}

/** Mounts the Tour view into `root`. `goTo(viewId)` switches canvas tabs. */
export function mountTour(root, { goTo }) {
  let steps = [];
  let canAsk = false;
  let current = null;
  let note = "";

  const list = el("ol", { class: "tour-steps", "aria-label": "Tour steps" });
  const detail = el("article", { class: "tour-detail", "aria-live": "polite" });
  root.replaceChildren(el("div", { class: "tour" },
    el("h2", {}, "Guided tour"),
    el("p", { class: "muted" }, "One step per row of the behavior matrix. Ask Copilot to try a step, then watch the Copilot lens and Wire trace tabs. An agent can drive the same tour with the start_tour and get_state canvas actions."),
    el("div", { class: "tour-body" }, list, detail)));

  async function load() {
    try {
      const res = await fetch("api/tour", { cache: "no-store" });
      const body = await res.json();
      if (!res.ok) throw new Error(body.error?.message ?? `HTTP ${res.status}`);
      steps = body.steps;
      canAsk = body.canAsk;
      current ??= body.current;
      draw();
    } catch (error) {
      detail.replaceChildren(el("p", { class: "error" }, `Couldn't load the tour: ${error.message}`));
    }
  }

  async function go(step) {
    note = "";
    try {
      await post("api/tour/step", { step: String(step) });
    } catch (error) {
      note = error.message;
      draw();
    }
  }

  async function ask(step) {
    note = "Sending the prompt to Copilot…";
    draw();
    try {
      await post("api/tour/ask", { step: String(step) });
      note = "Sent. Copilot runs it as your next message; watch the Copilot lens and Wire trace.";
    } catch (error) {
      note = error.message;
    }
    draw();
  }

  function draw() {
    const n = current?.step ?? 1;
    list.replaceChildren(...steps.map((s) => el("li", {},
      el("button", { type: "button", class: "link", "aria-current": s.step === n ? "step" : null, onclick: () => go(s.step) }, s.feature))));
    const s = steps[n - 1];
    if (!s) return detail.replaceChildren(el("p", { class: "muted" }, "Loading the tour…"));
    const asked = current?.asked?.step === n ? current.asked : null;
    detail.replaceChildren(...[
      el("p", { class: "muted" }, `Step ${n} of ${steps.length} · `, el("a", { href: `https://github.com/bradygaster/UsingMcpServers/issues/${s.issue}`, target: "_blank", rel: "noreferrer" }, `#${s.issue}`)),
      el("h3", {}, s.feature),
      el("p", {}, s.explain),
      el("table", { class: "tour-support" },
        el("thead", {}, el("tr", {}, el("th", {}, "Surface"), el("th", {}, "Status"), el("th", {}, "Observed"))),
        el("tbody", {}, s.support.map((c) => el("tr", {},
          el("td", {}, `${c.surface} ${c.version}`),
          el("td", {}, el("span", { class: `chip status-${slug(c.status)}` }, c.status ?? "No status")),
          el("td", { class: "muted" }, c.summary))))),
      el("h4", {}, "Prompt"),
      el("blockquote", { class: "tour-prompt" }, s.prompt),
      el("div", { class: "tour-actions" },
        el("button", { type: "button", class: "primary", disabled: !canAsk, title: canAsk ? null : "Only available inside the Copilot app", onclick: () => ask(n) }, "Ask Copilot to try this"),
        el("button", { type: "button", disabled: n <= 1, onclick: () => go(n - 1) }, "Previous"),
        el("button", { type: "button", disabled: n >= steps.length, onclick: () => go(n + 1) }, "Next"),
        el("button", { type: "button", onclick: () => goTo("lens") }, "Copilot lens"),
        el("button", { type: "button", onclick: () => goTo("wire") }, "Wire trace"),
        s.record ? el("a", { href: s.record.url, target: "_blank", rel: "noreferrer" }, "Behavior record") : null),
      asked ? el("p", { class: "muted", role: "status" }, `Asked at ${new Date(asked.at).toLocaleTimeString()}.`) : null,
      note ? el("p", { class: "muted", role: "status" }, note) : null,
    ].filter(Boolean));
  }

  void load();
  return {
    update(tour) {
      if (!tour || tour.seq === current?.seq) return;
      current = tour;
      if (steps.length) draw();
    },
  };
}
