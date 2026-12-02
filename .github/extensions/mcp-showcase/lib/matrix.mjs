// Matrix view data: parses docs/behavior-matrix.md and the behavior records in
// docs/copilot-behavior/ on every call, so edits show up on refresh. Nothing is
// cached or copied. Any row or record that can't be parsed fails the whole load
// with a MatrixParseError listing every problem; rows are never dropped.

import { readFile, readdir } from "node:fs/promises";
import { join, posix } from "node:path";
import { fileURLToPath } from "node:url";
import { FEATURES as LIVE_FEATURES } from "./features.mjs";
import { FEATURES as LENS_FEATURES } from "./lens.mjs";

export const REPO_ROOT = fileURLToPath(new URL("../../../../", import.meta.url));
export const REPO_URL = "https://github.com/bradygaster/UsingMcpServers";
export const MATRIX_PATH = "docs/behavior-matrix.md";
export const RECORDS_DIR = "docs/copilot-behavior";
export const STATUSES = ["Supported", "Partially supported", "Not supported", "Untested"];
export const REVISIONS = ["2025-11-25", "2026-07-28"];

const FIXED_COLUMNS = { feature: 0, issue: 1 };
const TAIL_COLUMNS = ["Code", "Tests", "Evidence and replay"];
const LINK = /\[([^\]]*)\]\(([^)\s]+)\)/g;
const BOLD = /\*\*([^*]+)\*\*/g;
const REVISIONS_LINE = /^\*\*Protocol revisions:\*\*(.*)$/m;

export class MatrixParseError extends Error {
    constructor(problems) {
        super(`Behavior matrix could not be parsed:\n- ${problems.join("\n- ")}`);
        this.code = "parse_error";
        this.problems = problems;
    }
}

/** Splits a Markdown table row on unescaped pipes. */
export function splitRow(line) {
    const body = line.trim().replace(/^\|/, "").replace(/\|$/, "");
    return body.split(/(?<!\\)\|/).map((c) => c.trim().replace(/\\\|/g, "|"));
}

/** Returns the table rows (header first, separator dropped) that follow `heading`, or null. */
export function tableAfter(markdown, heading) {
    const lines = markdown.split(/\r?\n/);
    let i = lines.findIndex((l) => l.trim() === heading);
    if (i < 0) return null;
    while (++i < lines.length && !lines[i].trim().startsWith("|")) {
        if (/^#{1,6} /.test(lines[i])) return null;
    }
    const rows = [];
    for (; i < lines.length && lines[i].trim().startsWith("|"); i++) rows.push(lines[i]);
    if (rows.length < 2 || !/^\|[\s|:-]+\|$/.test(rows[1].trim())) return null;
    return [rows[0], ...rows.slice(2)].map((line) => ({ cells: splitRow(line) }));
}

function links(cell) {
    return [...cell.matchAll(LINK)].map((m) => ({ text: m[1], href: m[2] }));
}

/** Plain text of an inline Markdown cell (links keep their text, emphasis and code marks go). */
export function plain(cell) {
    return cell.replace(LINK, "$1").replace(/\*\*([^*]+)\*\*/g, "$1").replace(/`([^`]+)`/g, "$1").trim();
}

/** The first bold token in a cell that is a known status. */
export function cellStatus(cell) {
    for (const m of cell.matchAll(BOLD)) if (STATUSES.includes(m[1])) return m[1];
    return null;
}

/** Resolves a link from docs/behavior-matrix.md to a repo path or an absolute URL. */
function resolveLink(href) {
    if (/^[a-z]+:/i.test(href)) return { url: href };
    const [path, hash] = href.split("#");
    const repoPath = posix.normalize(posix.join("docs", path)).replace(/\/$/, "");
    const kind = path.endsWith("/") ? "tree" : "blob";
    return { path: repoPath, url: `${REPO_URL}/${kind}/main/${repoPath}${hash ? `#${hash}` : ""}` };
}

function parseSurfaces(markdown, problems) {
    // The surfaces table has no heading of its own; find it by its header row.
    const lines = markdown.split(/\r?\n/);
    const start = lines.findIndex((l) => /^\| *Surface *\| *Version *\| *Date *\|/.test(l));
    if (start < 0) {
        problems.push(`${MATRIX_PATH}: no surfaces table (| Surface | Version | Date | Mode |)`);
        return [];
    }
    const surfaces = [];
    for (let i = start + 2; i < lines.length && lines[i].trim().startsWith("|"); i++) {
        const [name, version, date, mode] = splitRow(lines[i]);
        if (!name || !version || !date) {
            problems.push(`${MATRIX_PATH}: surfaces table row ${i + 1} is missing a name, version or date`);
            continue;
        }
        surfaces.push({ name: plain(name), version: plain(version), date: plain(date), mode: mode ? plain(mode) : "" });
    }
    return surfaces;
}

/** Parses one behavior record's Markdown. Throws with a reason if it can't. */
export function parseRecord(markdown) {
    const title = markdown.match(/^# (.+)$/m)?.[1]?.trim();
    if (!title) throw new Error("no '# ' title");
    const line = markdown.match(REVISIONS_LINE);
    if (!line) throw new Error("no '**Protocol revisions:**' line");
    const revisions = [...line[1].matchAll(/`([^`]+)`/g)].map((m) => m[1]);
    if (revisions.length === 0) throw new Error("'**Protocol revisions:**' lists no revisions");
    const unknown = revisions.filter((r) => !REVISIONS.includes(r));
    if (unknown.length) throw new Error(`unknown protocol revision(s) ${unknown.join(", ")}; expected ${REVISIONS.join(" or ")}`);
    return { title, revisions };
}

/**
 * Loads the matrix from `root` (the repo checkout). Returns
 * { surfaces, rows, statuses, revisions, source } or throws MatrixParseError.
 */
export async function loadMatrix({ root = REPO_ROOT } = {}) {
    const problems = [];
    let markdown;
    try {
        markdown = await readFile(join(root, MATRIX_PATH), "utf8");
    } catch (error) {
        throw new MatrixParseError([`${MATRIX_PATH}: ${error.code === "ENOENT" ? "not found" : error.message}`]);
    }

    const surfaces = parseSurfaces(markdown, problems);
    const table = tableAfter(markdown, "## Matrix");
    if (!table) throw new MatrixParseError([...problems, `${MATRIX_PATH}: no table under '## Matrix'`]);

    const [header, ...body] = table;
    const width = header.cells.length;
    const surfaceCols = header.cells.slice(2, width - TAIL_COLUMNS.length);
    const tail = header.cells.slice(width - TAIL_COLUMNS.length);
    if (header.cells[0] !== "Feature" || header.cells[1] !== "Issue" || tail.join("|") !== TAIL_COLUMNS.join("|")) {
        problems.push(`${MATRIX_PATH}: unexpected '## Matrix' header: ${header.cells.join(" | ")}`);
    }
    const columns = surfaceCols.map((heading) => {
        const surface = surfaces.find((s) => heading === s.name || heading.startsWith(`${s.name} `));
        if (!surface) problems.push(`${MATRIX_PATH}: matrix column '${heading}' matches no row in the surfaces table`);
        return { heading, surface };
    });

    const rows = [];
    const recordIds = new Set();
    for (const [n, { cells }] of body.entries()) {
        const where = `${MATRIX_PATH} matrix row ${n + 1}`;
        if (cells.length !== width) {
            problems.push(`${where}: has ${cells.length} cells, expected ${width}`);
            continue;
        }
        const feature = cells[FIXED_COLUMNS.feature];
        const issue = Number(plain(cells[FIXED_COLUMNS.issue]).replace(/^#/, ""));
        if (!feature) problems.push(`${where}: empty feature cell`);
        if (!Number.isInteger(issue) || issue <= 0) problems.push(`${where}: issue cell '${cells[1]}' has no issue number`);

        const support = [];
        for (const [i, { heading, surface }] of columns.entries()) {
            const text = cells[2 + i];
            const status = cellStatus(text);
            if (!status) problems.push(`${where} (${plain(feature)}): '${heading}' cell has no status (${STATUSES.join(", ")})`);
            support.push({ surface: surface?.name ?? heading, version: surface?.version ?? "", date: surface?.date ?? "", status, text: plain(text), markdown: text });
        }

        const [code, tests, evidence] = cells.slice(width - TAIL_COLUMNS.length);
        const evidenceLinks = links(evidence).map((l) => ({ ...l, ...resolveLink(l.href) }));
        const recordLink = evidenceLinks.find((l) => l.path?.startsWith(`${RECORDS_DIR}/`) && l.path.endsWith(".md"));
        const recordPath = recordLink?.path ?? null;
        const id = recordPath ? posix.basename(recordPath, ".md") : `issue-${issue}`;

        let record = null;
        if (recordPath) {
            recordIds.add(id);
            try {
                record = { id, path: recordPath, url: recordLink.url, ...parseRecord(await readFile(join(root, recordPath), "utf8")) };
            } catch (error) {
                problems.push(`${recordPath}: ${error.code === "ENOENT" ? "not found" : error.message}`);
            }
        }

        rows.push({
            id,
            feature: plain(feature),
            featureMarkdown: feature,
            issue,
            issueUrl: `${REPO_URL}/issues/${issue}`,
            support,
            code: { text: plain(code), links: links(code).map((l) => ({ ...l, ...resolveLink(l.href) })) },
            tests: { text: plain(tests), links: links(tests).map((l) => ({ ...l, ...resolveLink(l.href) })) },
            evidence: { text: plain(evidence), links: evidenceLinks },
            record,
            revisions: record?.revisions ?? [],
            liveFeature: recordPath ? LIVE_FEATURES.find((f) => f.doc === `${id}.md`)?.id ?? null : null,
            lensFeatures: recordPath ? LENS_FEATURES.filter((f) => f.doc.endsWith(`/${id}.md`)).map((f) => f.id) : [],
        });
    }
    if (rows.length === 0) problems.push(`${MATRIX_PATH}: the '## Matrix' table has no rows`);

    // Every record must have a row, or it would silently never appear.
    let files = [];
    try {
        files = (await readdir(join(root, RECORDS_DIR))).filter((f) => f.endsWith(".md") && !f.startsWith("_"));
    } catch (error) {
        problems.push(`${RECORDS_DIR}: ${error.message}`);
    }
    for (const file of files) {
        if (!recordIds.has(posix.basename(file, ".md"))) problems.push(`${RECORDS_DIR}/${file}: no row in the '## Matrix' table links to it`);
    }

    if (problems.length) throw new MatrixParseError(problems);
    return { surfaces, rows, statuses: STATUSES, revisions: REVISIONS, source: { matrix: MATRIX_PATH, records: RECORDS_DIR, repoUrl: REPO_URL } };
}

/** Finds a row by id, issue number ("12" or "#12") or a unique case-insensitive feature-name match. */
export function findFeature(matrix, query) {
    if (typeof query !== "string" || !query.trim()) throw Object.assign(new Error("feature must be a non-empty string"), { code: "invalid_input" });
    const q = query.trim().toLowerCase();
    const issue = /^#?\d+$/.test(q) ? Number(q.replace("#", "")) : null;
    const exact = matrix.rows.find((r) => r.id === q || r.issue === issue || r.feature.toLowerCase() === q);
    if (exact) return exact;
    const partial = matrix.rows.filter((r) => r.feature.toLowerCase().includes(q) || r.record?.title.toLowerCase().includes(q));
    if (partial.length === 1) return partial[0];
    const hint = partial.length ? `matches ${partial.map((r) => r.id).join(", ")}` : `no match`;
    throw Object.assign(new Error(`Feature '${query}': ${hint}. Use a record id (${matrix.rows.map((r) => r.id).join(", ")}) or an issue number.`), { code: "invalid_input" });
}

/** Reads the Markdown of a row's record. `id` must name a row with a record. */
export async function readRecord(matrix, id, { root = REPO_ROOT } = {}) {
    const row = matrix.rows.find((r) => r.id === id);
    if (!row?.record) throw Object.assign(new Error(`No behavior record '${id}'.`), { code: "not_found" });
    return { id, path: row.record.path, url: row.record.url, markdown: await readFile(join(root, row.record.path), "utf8") };
}

/** JSON routes for lib/server.mjs: GET /api/matrix and GET /api/matrix/record?id=. */
export function matrixRoutes({ root = REPO_ROOT } = {}) {
    const fail = (error) => ({
        status: error.code === "not_found" ? 404 : error.code === "invalid_input" ? 400 : 500,
        body: { error: { code: error.code ?? "error", message: error.message, problems: error.problems } },
    });
    return {
        "/api/matrix": async () => {
            try {
                return { status: 200, body: await loadMatrix({ root }) };
            } catch (error) {
                return fail(error);
            }
        },
        "/api/matrix/record": async (url) => {
            try {
                const matrix = await loadMatrix({ root });
                return { status: 200, body: await readRecord(matrix, url.searchParams.get("id") ?? "", { root }) };
            } catch (error) {
                return fail(error);
            }
        },
    };
}
