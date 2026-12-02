// Minimal Markdown → DOM renderer for the behavior records: headings,
// paragraphs, lists, tables, fenced code, block quotes and inline code, bold,
// italic and links. Builds nodes directly (no innerHTML), so record text can't
// inject markup. Relative links resolve against `base` (the record's GitHub URL).

const INLINE = /(`[^`]+`)|(\*\*[^*]+\*\*)|(\*[^*\s][^*]*\*|_[^_\s][^_]*_)|(!?\[[^\]]*\]\([^)\s]+\))|(<https?:\/\/[^>\s]+>)/;

function safeHref(href, base) {
  try {
    const url = new URL(href, base);
    return url.protocol === "https:" || url.protocol === "http:" ? url.href : null;
  } catch {
    return null;
  }
}

function inline(text, base) {
  const out = [];
  let rest = text;
  while (rest) {
    const m = rest.match(INLINE);
    if (!m) {
      out.push(document.createTextNode(rest));
      break;
    }
    if (m.index) out.push(document.createTextNode(rest.slice(0, m.index)));
    const token = m[0];
    if (m[1]) {
      const code = document.createElement("code");
      code.textContent = token.slice(1, -1);
      out.push(code);
    } else if (m[2]) {
      const strong = document.createElement("strong");
      strong.append(...inline(token.slice(2, -2), base));
      out.push(strong);
    } else if (m[3]) {
      const em = document.createElement("em");
      em.append(...inline(token.slice(1, -1), base));
      out.push(em);
    } else {
      const link = m[4] ? token.match(/^(!?)\[([^\]]*)\]\(([^)\s]+)\)$/) : [null, "", token.slice(1, -1), token.slice(1, -1)];
      const href = safeHref(link[3], base);
      // Images become links: the canvas CSP only allows same-origin images.
      const label = link[1] ? `Image: ${link[2] || link[3]}` : link[2];
      if (href) {
        const a = document.createElement("a");
        a.href = href;
        a.target = "_blank";
        a.rel = "noreferrer";
        a.append(...inline(label, base));
        out.push(a);
      } else {
        out.push(document.createTextNode(label));
      }
    }
    rest = rest.slice(m.index + token.length);
  }
  return out;
}

function cells(line) {
  return line.trim().replace(/^\|/, "").replace(/\|$/, "").split(/(?<!\\)\|/).map((c) => c.trim().replace(/\\\|/g, "|"));
}

/** Renders `markdown` into a DocumentFragment. */
export function renderMarkdown(markdown, base) {
  const frag = document.createDocumentFragment();
  const lines = markdown.replace(/\r\n?/g, "\n").split("\n");
  const el = (tag, text) => {
    const node = document.createElement(tag);
    if (text != null) node.append(...inline(text, base));
    return node;
  };
  let i = 0;
  while (i < lines.length) {
    const line = lines[i];
    if (!line.trim()) {
      i++;
      continue;
    }
    const fence = line.match(/^\s*(```|~~~)(.*)$/);
    if (fence) {
      const body = [];
      for (i++; i < lines.length && !lines[i].trim().startsWith(fence[1]); i++) body.push(lines[i]);
      i++;
      const pre = document.createElement("pre");
      const code = document.createElement("code");
      code.textContent = body.join("\n");
      pre.append(code);
      frag.append(pre);
      continue;
    }
    const heading = line.match(/^(#{1,6})\s+(.*)$/);
    if (heading) {
      frag.append(el(`h${Math.min(6, heading[1].length + 1)}`, heading[2]));
      i++;
      continue;
    }
    if (line.trim().startsWith("|") && /^\s*\|[\s|:-]+\|\s*$/.test(lines[i + 1] ?? "")) {
      const table = document.createElement("table");
      const head = document.createElement("tr");
      for (const c of cells(line)) head.append(el("th", c));
      table.append(Object.assign(document.createElement("thead")), document.createElement("tbody"));
      table.tHead.append(head);
      for (i += 2; i < lines.length && lines[i].trim().startsWith("|"); i++) {
        const tr = document.createElement("tr");
        for (const c of cells(lines[i])) tr.append(el("td", c));
        table.tBodies[0].append(tr);
      }
      const wrap = document.createElement("div");
      wrap.className = "md-table";
      wrap.append(table);
      frag.append(wrap);
      continue;
    }
    const item = line.match(/^(\s*)([-*+]|\d+[.)])\s+(.*)$/);
    if (item) {
      const list = document.createElement(/\d/.test(item[2]) ? "ol" : "ul");
      while (i < lines.length) {
        const m = lines[i].match(/^(\s*)([-*+]|\d+[.)])\s+(.*)$/);
        if (m) {
          list.append(el("li", m[3]));
          i++;
        } else if (lines[i].trim() && /^\s+/.test(lines[i]) && list.lastChild) {
          list.lastChild.append(" ", ...inline(lines[i].trim(), base));
          i++;
        } else break;
      }
      frag.append(list);
      continue;
    }
    if (line.startsWith(">")) {
      const quote = [];
      for (; i < lines.length && lines[i].startsWith(">"); i++) quote.push(lines[i].replace(/^>\s?/, ""));
      const bq = document.createElement("blockquote");
      bq.append(renderMarkdown(quote.join("\n"), base));
      frag.append(bq);
      continue;
    }
    const para = [];
    for (; i < lines.length && lines[i].trim() && !/^(#{1,6}\s|\s*(```|~~~)|\s*\||>|\s*([-*+]|\d+[.)])\s)/.test(lines[i]); i++) para.push(lines[i].trim());
    if (para.length === 0) para.push(lines[i++].trim());
    frag.append(el("p", para.join(" ")));
  }
  return frag;
}
