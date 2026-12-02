// Canvas shell: tabs driven by /api/state, kept in sync over /api/events.

import { renderLens, renderWire } from "./lens.js";
import { mountClient } from "./client.js";
import { mountApps } from "./apps.js";
import { mountMatrix } from "./matrix.js";
import { mountTour } from "./tour.js";

const tabs = document.getElementById("tabs");
const panels = document.getElementById("panels");
const dot = document.getElementById("conn-dot");
const serverUrl = document.getElementById("server-url");

let views = [];
let pendingLens = null;
let liveClient = null;
let pendingClient = null;
let apps = null;
let sandboxPort = null;
let matrixView = null;
let tourView = null;

function showClient(view) {
  const panel = document.getElementById("panel-client");
  if (!panel) return (pendingClient = view);
  liveClient ??= mountClient(panel);
  liveClient.update(view);
  showApps(view);
}

function showApps(view) {
  const panel = document.getElementById("panel-apps");
  if (!panel) return;
  if (!apps) {
    apps = mountApps(panel);
    apps.setSandboxPort(sandboxPort);
  }
  apps.update(view);
}

function showLens(lens) {
  const panel = document.getElementById("panel-lens");
  if (!panel) return (pendingLens = lens);
  renderLens(panel, lens);
  const wire = document.getElementById("panel-wire");
  if (wire) renderWire(wire, lens);
}

function select(id) {
  for (const button of tabs.querySelectorAll("button")) {
    button.setAttribute("aria-selected", String(button.dataset.view === id));
    button.tabIndex = button.dataset.view === id ? 0 : -1;
  }
  for (const panel of panels.children) panel.hidden = panel.dataset.view !== id;
}

function render(state) {
  serverUrl.textContent = state.serverUrl;
  sandboxPort = state.appsSandbox?.port ?? null;
  apps?.setSandboxPort(sandboxPort);
  if (views.length === 0) {
    views = state.views;
    for (const view of views) {
      const button = document.createElement("button");
      button.type = "button";
      button.role = "tab";
      button.id = `tab-${view.id}`;
      button.dataset.view = view.id;
      button.setAttribute("aria-controls", `panel-${view.id}`);
      button.textContent = view.label;
      button.addEventListener("click", () => select(view.id));
      tabs.append(button);

      const panel = document.createElement("section");
      panel.role = "tabpanel";
      panel.id = `panel-${view.id}`;
      panel.dataset.view = view.id;
      panel.setAttribute("aria-labelledby", button.id);
      const box = document.createElement("div");
      box.className = "placeholder";
      const h2 = document.createElement("h2");
      h2.textContent = view.label;
      const summary = document.createElement("p");
      summary.textContent = view.summary;
      const status = document.createElement("p");
      status.className = "muted";
      status.textContent = `Not built yet (tracked in #${view.issue}).`;
      box.append(h2, summary, status);
      panel.append(box);
      panels.append(panel);
    }
  }
  const matrixPanel = document.getElementById("panel-matrix");
  if (matrixPanel && !matrixView) matrixView = mountMatrix(matrixPanel, { goTo: select });
  matrixView?.focus(state.matrixFocus);
  const tourPanel = document.getElementById("panel-tour");
  if (tourPanel && !tourView) tourView = mountTour(tourPanel, { goTo: select });
  tourView?.update(state.tour);
  select(state.view);
  if (pendingLens) showLens(pendingLens), (pendingLens = null);
  if (pendingClient) showClient(pendingClient), (pendingClient = null);
}

tabs.addEventListener("keydown", (event) => {
  if (event.key !== "ArrowRight" && event.key !== "ArrowLeft") return;
  const ids = views.map((v) => v.id);
  const current = ids.indexOf(document.activeElement?.dataset.view);
  if (current < 0) return;
  const next = ids[(current + (event.key === "ArrowRight" ? 1 : ids.length - 1)) % ids.length];
  select(next);
  document.getElementById(`tab-${next}`).focus();
});

const events = new EventSource("api/events");
events.addEventListener("state", (event) => render(JSON.parse(event.data)));
events.addEventListener("lens", (event) => showLens(JSON.parse(event.data)));
events.addEventListener("client", (event) => showClient(JSON.parse(event.data)));
events.addEventListener("open", () => dot.classList.add("live"));
events.addEventListener("error", () => dot.classList.remove("live"));
