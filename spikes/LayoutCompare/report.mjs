// Draws every layouts/*.json in one style and measures it, into compare.html (open it in a
// browser), svg/<engine>-<graph>.svg (full size) and metrics.txt.
//
// Measures, per layout:
//   size, aspect   bounding box of nodes and containers, width / height
//   fill           node area / bounding box area: how much of the picture is nodes
//   crossings      proper crossings between edges that share no end node (curves flattened)
//   through        edge passes over an unrelated node's box (shrunk 3 px): the worst readability fault
//   length         mean edge length in px
//   broken         nodes outside their container + overlapping nodes + overlapping sibling containers
//   moved (cg)     how far the nodes that stayed move when Junction.GitLab is collapsed (c → cg),
//                  after removing the median shift of the whole picture
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const graphs = Object.fromEntries(
  fs.readdirSync(path.join(here, "graphs")).map((f) => [f.replace(/\.json$/, ""), JSON.parse(fs.readFileSync(path.join(here, "graphs", f), "utf8"))]));
const layouts = fs.readdirSync(path.join(here, "layouts")).filter((f) => f.endsWith(".json"))
  .map((f) => JSON.parse(fs.readFileSync(path.join(here, "layouts", f), "utf8")));
const ENGINE_ORDER = ["msagl-sugiyama", "msagl-sugiyama-tuned", "msagl-incremental", "own-sketch", "hybrid-msagl",
  "elk-layered", "elk-layered-spline", "elk-layered-aspect", "elk-layered-wrap", "dagre", "graphviz-dot", "graphviz-fdp", "graphviz-osage"];
const GRAPH_ORDER = ["a", "a5", "a-tr", "a-k2", "b", "c", "cs", "c-tr", "c-k1", "cg"];
const esc = (s) => String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");

// ---------------------------------------------------------------- geometry
function parsePath(d) {
  // Absolute M/L/C only (every producer writes that). Returns polylines (one per M).
  const lines = [];
  let cur = null, last = null;
  for (const [, cmd, rest] of d.matchAll(/([MLC])([^MLC]*)/g)) {
    const n = rest.trim().split(/[\s,]+/).filter(Boolean).map(Number);
    if (cmd === "M") { last = [n[0], n[1]]; cur = [last]; lines.push(cur); for (let k = 2; k + 1 < n.length; k += 2) cur.push(last = [n[k], n[k + 1]]); }
    else if (cmd === "L") for (let k = 0; k + 1 < n.length; k += 2) cur.push(last = [n[k], n[k + 1]]);
    else for (let k = 0; k + 5 < n.length; k += 6) {
      const [p0, p1, p2, p3] = [last, [n[k], n[k + 1]], [n[k + 2], n[k + 3]], [n[k + 4], n[k + 5]]];
      for (let s = 1; s <= 8; s++) {
        const t = s / 8, u = 1 - t;
        cur.push([u * u * u * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t * t * t * p3[0],
                  u * u * u * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t * t * t * p3[1]]);
      }
      last = p3;
    }
  }
  return lines;
}
const segsOf = (lines) => lines.flatMap((l) => l.slice(1).map((p, i) => [l[i], p]));
function cross(a, b, c, d) {
  const o = (p, q, r) => (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0]);
  const d1 = o(c, d, a), d2 = o(c, d, b), d3 = o(a, b, c), d4 = o(a, b, d);
  return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
}
function segHitsRect([a, b], [x, y, w, h]) {
  const inside = (p) => p[0] > x && p[0] < x + w && p[1] > y && p[1] < y + h;
  if (inside(a) || inside(b)) return true;
  const c = [[x, y], [x + w, y], [x + w, y + h], [x, y + h]];
  for (let k = 0; k < 4; k++) if (cross(a, b, c[k], c[(k + 1) % 4])) return true;
  return false;
}
const overlap = (p, q) => Math.max(0, Math.min(p[0] + p[2], q[0] + q[2]) - Math.max(p[0], q[0])) * Math.max(0, Math.min(p[1] + p[3], q[1] + q[3]) - Math.max(p[1], q[1]));
const insideBox = (p, q) => p[0] >= q[0] - 1 && p[1] >= q[1] - 1 && p[0] + p[2] <= q[0] + q[2] + 1 && p[1] + p[3] <= q[1] + q[3] + 1;

function bounds(L) {
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  for (const b of [...Object.values(L.nodes), ...Object.values(L.clusters)]) {
    x0 = Math.min(x0, b[0]); y0 = Math.min(y0, b[1]); x1 = Math.max(x1, b[0] + b[2]); y1 = Math.max(y1, b[1] + b[3]);
  }
  return { x0, y0, x1, y1, w: x1 - x0, h: y1 - y0 };
}

function measure(L, g) {
  const bb = bounds(L);
  const nodeArea = Object.values(L.nodes).reduce((s, b) => s + b[2] * b[3], 0);
  const edges = L.edges.filter((e) => e.d).map((e) => ({ ...e, segs: segsOf(parsePath(e.d)) }));
  // crossings, through a uniform grid
  const CELL = 64, grid = new Map(), seen = new Set();
  edges.forEach((e, ei) => e.segs.forEach((s, si) => {
    const [cx0, cx1] = [Math.floor(Math.min(s[0][0], s[1][0]) / CELL), Math.floor(Math.max(s[0][0], s[1][0]) / CELL)];
    const [cy0, cy1] = [Math.floor(Math.min(s[0][1], s[1][1]) / CELL), Math.floor(Math.max(s[0][1], s[1][1]) / CELL)];
    for (let cx = cx0; cx <= cx1; cx++) for (let cy = cy0; cy <= cy1; cy++) {
      const k = cx + "," + cy;
      if (!grid.has(k)) grid.set(k, []);
      grid.get(k).push([ei, si]);
    }
  }));
  let crossings = 0;
  for (const list of grid.values())
    for (let i = 0; i < list.length; i++) for (let j = i + 1; j < list.length; j++) {
      const [ea, sa] = list[i], [eb, sb] = list[j];
      if (ea === eb) continue;
      const A = edges[ea], B = edges[eb];
      if (A.from === B.from || A.from === B.to || A.to === B.from || A.to === B.to) continue;
      const key = ea < eb ? `${ea}:${sa}:${eb}:${sb}` : `${eb}:${sb}:${ea}:${sa}`;
      if (seen.has(key)) continue;
      seen.add(key);
      if (cross(A.segs[sa][0], A.segs[sa][1], B.segs[sb][0], B.segs[sb][1])) crossings++;
    }
  // edges over unrelated nodes
  let through = 0, length = 0;
  const nodeList = Object.entries(L.nodes);
  for (const e of edges) {
    for (const s of e.segs) length += Math.hypot(s[1][0] - s[0][0], s[1][1] - s[0][1]);
    for (const [id, b] of nodeList) {
      if (id === e.from || id === e.to) continue;
      const r = [b[0] + 3, b[1] + 3, b[2] - 6, b[3] - 6];
      if (e.segs.some((s) => segHitsRect(s, r))) through++;
    }
  }
  // broken containers
  const parentOf = new Map([...g.nodes.map((n) => [n.id, n.parent]), ...g.clusters.map((c) => [c.id, c.parent])]);
  let outside = 0, nodeOverlaps = 0, clusterOverlaps = 0;
  for (const [id, b] of Object.entries(L.nodes)) { const p = parentOf.get(id); if (p && L.clusters[p] && !insideBox(b, L.clusters[p])) outside++; }
  for (let i = 0; i < nodeList.length; i++) for (let j = i + 1; j < nodeList.length; j++) if (overlap(nodeList[i][1], nodeList[j][1]) > 4) nodeOverlaps++;
  const cl = Object.entries(L.clusters);
  for (let i = 0; i < cl.length; i++) for (let j = i + 1; j < cl.length; j++)
    if (parentOf.get(cl[i][0]) === parentOf.get(cl[j][0]) && overlap(cl[i][1], cl[j][1]) > 4) clusterOverlaps++;
  return {
    ms: L.ms, coldMs: L.coldMs, w: bb.w, h: bb.h, aspect: bb.w / bb.h, fill: nodeArea / (bb.w * bb.h),
    crossings, through, length: edges.length ? length / edges.length : 0,
    unrouted: L.edges.length - edges.length, outside, nodeOverlaps, clusterOverlaps,
  };
}

function moved(before, after) {
  const ids = Object.keys(after.nodes).filter((id) => before.nodes[id]);
  const c = (b) => [b[0] + b[2] / 2, b[1] + b[3] / 2];
  const dx = ids.map((id) => c(after.nodes[id])[0] - c(before.nodes[id])[0]).sort((a, b) => a - b);
  const dy = ids.map((id) => c(after.nodes[id])[1] - c(before.nodes[id])[1]).sort((a, b) => a - b);
  const [mx, my] = [dx[dx.length >> 1], dy[dy.length >> 1]];
  const d = ids.map((id) => Math.hypot(c(after.nodes[id])[0] - c(before.nodes[id])[0] - mx, c(after.nodes[id])[1] - c(before.nodes[id])[1] - my)).sort((a, b) => a - b);
  return { n: d.length, median: d[d.length >> 1], p90: d[Math.floor(d.length * 0.9)], over100: d.filter((v) => v > 100).length };
}

// ---------------------------------------------------------------- drawing
function svg(L, g, title) {
  const bb = bounds(L);
  const pad = 20, top = title ? 28 : 0;
  const W = bb.w + 2 * pad, H = bb.h + 2 * pad + top;
  const tx = pad - bb.x0, ty = pad + top - bb.y0;
  const depth = (id) => { let d = 0; for (let p = g.clusters.find((c) => c.id === id)?.parent; p; p = g.clusters.find((c) => c.id === p)?.parent) d++; return d; };
  const labelOf = new Map([...g.nodes.map((n) => [n.id, n.label]), ...g.clusters.map((c) => [c.id, c.label])]);
  const out = [`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${W.toFixed(0)} ${H.toFixed(0)}" width="${W.toFixed(0)}" height="${H.toFixed(0)}" font-family="Segoe UI, sans-serif" font-size="12">`,
    `<rect width="100%" height="100%" fill="#fff"/>`];
  if (title) out.push(`<text x="${pad}" y="20" font-size="14" font-weight="600">${esc(title)}</text>`);
  out.push(`<g transform="translate(${tx.toFixed(1)},${ty.toFixed(1)})">`);
  for (const [id, b] of Object.entries(L.clusters).sort((p, q) => depth(p[0]) - depth(q[0]))) {
    out.push(`<rect x="${b[0]}" y="${b[1]}" width="${b[2]}" height="${b[3]}" rx="6" fill="#4f46e5" fill-opacity="0.06" stroke="#4f46e5" stroke-opacity="0.5"/>`);
    out.push(`<text x="${(b[0] + 8).toFixed(1)}" y="${(b[1] + 17).toFixed(1)}" fill="#3730a3" font-weight="600">${esc(labelOf.get(id) ?? id)}</text>`);
  }
  for (const e of L.edges) {
    if (!e.d) continue;
    const w = Math.min(4, 0.6 + Math.log10(e.count + 1));
    out.push(`<path d="${e.d}" fill="none" stroke="#64748b" stroke-opacity="0.55" stroke-width="${w.toFixed(2)}"/>`);
    const pl = parsePath(e.d).at(-1);
    if (pl && pl.length >= 2) {
      const [p, q] = [pl.at(-2), pl.at(-1)];
      const len = Math.hypot(q[0] - p[0], q[1] - p[1]) || 1, ux = (q[0] - p[0]) / len, uy = (q[1] - p[1]) / len;
      const bx = q[0] - ux * 7, by = q[1] - uy * 7;
      out.push(`<path d="M${q[0].toFixed(1)},${q[1].toFixed(1)} L${(bx - uy * 3.5).toFixed(1)},${(by + ux * 3.5).toFixed(1)} L${(bx + uy * 3.5).toFixed(1)},${(by - ux * 3.5).toFixed(1)}Z" fill="#64748b" fill-opacity="0.8"/>`);
    }
  }
  for (const [id, b] of Object.entries(L.nodes)) {
    out.push(`<rect x="${b[0]}" y="${b[1]}" width="${b[2]}" height="${b[3]}" rx="4" fill="#fff" stroke="#334155"/>`);
    out.push(`<text x="${(b[0] + 8).toFixed(1)}" y="${(b[1] + b[3] / 2 + 4).toFixed(1)}">${esc(labelOf.get(id) ?? id)}</text>`);
  }
  out.push("</g></svg>");
  return out.join("\n");
}

// ---------------------------------------------------------------- report
fs.mkdirSync(path.join(here, "svg"), { recursive: true });
const byKey = new Map(layouts.map((L) => [L.engine + "|" + L.graph, L]));
const metrics = new Map();
for (const L of layouts) {
  if (!GRAPH_ORDER.includes(L.graph)) continue; // d is timing only (run.mjs --stress); too big to measure this way
  const g = graphs[L.graph];
  metrics.set(L.engine + "|" + L.graph, measure(L, g));
  fs.writeFileSync(path.join(here, "svg", `${L.engine}-${L.graph}.svg`), svg(L, g, `${g.title} — ${L.engine}: ${L.note}`));
}
const engines = ENGINE_ORDER.filter((e) => layouts.some((L) => L.engine === e));
const f0 = (v) => v.toFixed(0), f2 = (v) => v.toFixed(2);
const txt = [];
const html = [`<!doctype html><meta charset="utf-8"><title>Layout comparison (plan 23)</title>
<style>
body{font:14px "Segoe UI",sans-serif;margin:20px;color:#0f172a;background:#f8fafc}
h1{font-size:20px}h2{font-size:17px;margin-top:36px}
table{border-collapse:collapse;margin:8px 0 14px;background:#fff}td,th{border:1px solid #cbd5e1;padding:3px 8px;text-align:right}th{background:#e2e8f0}td:first-child,th:first-child{text-align:left}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(420px,1fr));gap:12px}
.card{background:#fff;border:1px solid #cbd5e1;border-radius:6px;padding:6px}
.card h3{font-size:13px;margin:2px 4px 6px}.card .note{font-size:11px;color:#475569;margin:0 4px 6px}
.card a{display:block;height:340px}.card a svg{width:100%;height:100%}
.best{background:#dcfce7}.worst{background:#fee2e2}
</style>
<h1>Graph layout engines on HultUI's own graphs (plan 23 step 0, layout comparison)</h1>
<p>Same graphs, node sizes and spacing for every engine; drawn here in one style. Click a picture for full size.
Green: best in the column; red: worst. "through": edge passes over an unrelated node. "broken": nodes outside their container,
overlapping nodes, overlapping sibling containers.</p>`];
for (const gk of GRAPH_ORDER) {
  const g = graphs[gk];
  if (!g) continue;
  const rows = engines.filter((e) => byKey.has(e + "|" + gk)).map((e) => [e, metrics.get(e + "|" + gk)]);
  const cols = [["ms", "warm ms", (m) => m.ms, "low"], ["size", "size px", (m) => m.w * m.h, "low"], ["aspect", "aspect", (m) => Math.abs(Math.log(m.aspect / 1.6)), "low"],
    ["fill", "fill", (m) => m.fill, "high"], ["crossings", "crossings", (m) => m.crossings, "low"], ["through", "through", (m) => m.through, "low"],
    ["length", "mean edge px", (m) => m.length, "low"], ["broken", "broken", (m) => m.outside + m.nodeOverlaps + m.clusterOverlaps + m.unrouted, "low"]];
  const show = {
    ms: (m) => f0(m.ms), size: (m) => `${f0(m.w)}×${f0(m.h)}`, aspect: (m) => f2(m.aspect), fill: (m) => (m.fill * 100).toFixed(0) + " %",
    crossings: (m) => f0(m.crossings), through: (m) => f0(m.through), length: (m) => f0(m.length),
    broken: (m) => { const b = m.outside + m.nodeOverlaps + m.clusterOverlaps + m.unrouted; return b ? `${b} (${[m.outside && m.outside + " out", m.nodeOverlaps && m.nodeOverlaps + " overlap", m.clusterOverlaps && m.clusterOverlaps + " cl.overlap", m.unrouted && m.unrouted + " unrouted"].filter(Boolean).join(", ")})` : "0"; },
  };
  // The index holds every table; each graph's pictures go on a page of their own (compare-<graph>.html),
  // drawn inline: the browser pane opens a file page without the files it links, and one page
  // with every picture is over its 5 MB limit.
  const section = [];
  section.push(`<h2>${esc(gk)}: ${esc(g.title)} — ${g.nodes.length} nodes, ${g.clusters.length} containers, ${g.edges.length} edges</h2><table><tr><th>engine</th>${cols.map((c) => `<th>${c[1]}</th>`).join("")}</tr>`);
  txt.push(`${gk}: ${g.title} (${g.nodes.length} nodes, ${g.clusters.length} containers, ${g.edges.length} edges)`);
  txt.push("  " + ["engine".padEnd(22), ...cols.map((c) => c[1].padStart(12))].join(""));
  for (const [e, m] of rows) {
    const cells = cols.map(([k, , v, better]) => {
      const vals = rows.map(([, mm]) => v(mm));
      const best = better === "low" ? Math.min(...vals) : Math.max(...vals), worst = better === "low" ? Math.max(...vals) : Math.min(...vals);
      const cls = v(m) === best ? "best" : v(m) === worst ? "worst" : "";
      return `<td class="${cls}">${esc(show[k](m))}</td>`;
    });
    section.push(`<tr><td>${esc(e)}</td>${cells.join("")}</tr>`);
    txt.push("  " + [e.padEnd(22), ...cols.map(([k]) => show[k](m).split(" (")[0].padStart(12))].join(""));
  }
  section.push(`</table>`);
  html.push(...section, `<p><a href="compare-${gk}.html">Pictures for ${esc(gk)} →</a></p>`);
  const page = [html[0].replace("<title>Layout comparison (plan 23)", `<title>Layout comparison: ${esc(gk)}`), `<p><a href="compare.html">← all graphs</a></p>`, ...section, `<div class="grid">`];
  for (const [e] of rows) {
    const L = byKey.get(e + "|" + gk);
    page.push(`<div class="card"><h3>${esc(e)}</h3><p class="note">${esc(L.note)}</p><a href="svg/${e}-${gk}.svg" target="_blank">${svg(L, g, null).replace(/ width="\d+" height="\d+"/, "")}</a></div>`);
  }
  page.push(`</div>`);
  fs.writeFileSync(path.join(here, `compare-${gk}.html`), page.join("\n"));
  txt.push("");
}
// stability: c → cg
html.push(`<h2>Collapsing Junction.GitLab (c → cg): how far the other nodes move with a full re-layout</h2>
<p>After removing the median shift of the whole picture. A stable layout keeps most nodes under 100 px. (own-sketch would keep every place by design if it only closed the gap; here it lays out cg from scratch like the rest.)</p><table><tr><th>engine</th><th>nodes compared</th><th>median px</th><th>90th px</th><th>moved &gt; 100 px</th></tr>`);
txt.push("Collapse Junction.GitLab (c -> cg), full re-layout, median shift removed: median / 90th px, nodes moved > 100 px");
for (const e of engines) {
  const [a, b] = [byKey.get(e + "|c"), byKey.get(e + "|cg")];
  if (!a || !b) continue;
  const m = moved(a, b);
  html.push(`<tr><td>${esc(e)}</td><td>${m.n}</td><td>${f0(m.median)}</td><td>${f0(m.p90)}</td><td>${m.over100} (${f0(100 * m.over100 / m.n)} %)</td></tr>`);
  txt.push(`  ${e.padEnd(22)} ${f0(m.median).padStart(6)} ${f0(m.p90).padStart(6)} ${String(m.over100).padStart(5)} of ${m.n}`);
}
html.push(`</table>`);
fs.writeFileSync(path.join(here, "compare.html"), html.join("\n"));
fs.writeFileSync(path.join(here, "metrics.txt"), txt.join("\n") + "\n");
console.log(txt.join("\n"));
