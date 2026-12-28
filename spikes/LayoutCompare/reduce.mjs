// Fewer edges, same nodes: derives graphs/<key>-tr.json (transitive reduction) and
// graphs/<key>-k<n>.json (each node's n heaviest outgoing edges) from the exported views, so the
// engines can also be compared on inputs a reader could follow. Lattice would lay out such a
// skeleton and draw the rest on hover or selection.
//
//   node reduce.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const dir = path.join(here, "graphs");
const load = (k) => JSON.parse(fs.readFileSync(path.join(dir, k + ".json"), "utf8"));
const save = (g) => fs.writeFileSync(path.join(dir, g.key + ".json"), JSON.stringify(g));

// Transitive reduction on the condensation: edges inside a cycle (strongly connected component)
// all stay; an edge between components goes when the target component is reachable another way.
function transitiveReduction(g) {
  const ids = g.nodes.map((n) => n.id);
  const out = new Map(ids.map((id) => [id, []]));
  for (const e of g.edges) out.get(e.from).push(e.to);
  // Tarjan
  let index = 0;
  const idx = new Map(), low = new Map(), on = new Set(), stack = [], comp = new Map();
  let ncomp = 0;
  const strong = (v) => {
    idx.set(v, index); low.set(v, index); index++; stack.push(v); on.add(v);
    for (const w of out.get(v)) {
      if (!idx.has(w)) { strong(w); low.set(v, Math.min(low.get(v), low.get(w))); }
      else if (on.has(w)) low.set(v, Math.min(low.get(v), idx.get(w)));
    }
    if (low.get(v) === idx.get(v)) { let w; do { w = stack.pop(); on.delete(w); comp.set(w, ncomp); } while (w !== v); ncomp++; }
  };
  for (const v of ids) if (!idx.has(v)) strong(v);
  const cout = new Map();
  for (const e of g.edges) {
    const [a, b] = [comp.get(e.from), comp.get(e.to)];
    if (a === b) continue;
    if (!cout.has(a)) cout.set(a, new Set());
    cout.get(a).add(b);
  }
  // reachable from a without the direct edge a→b
  const redundant = (a, b) => {
    const seen = new Set(), todo = [...(cout.get(a) ?? [])].filter((x) => x !== b);
    while (todo.length) {
      const x = todo.pop();
      if (x === b) return true;
      if (seen.has(x)) continue;
      seen.add(x);
      for (const y of cout.get(x) ?? []) todo.push(y);
    }
    return false;
  };
  const keep = new Map();
  const edges = g.edges.filter((e) => {
    const [a, b] = [comp.get(e.from), comp.get(e.to)];
    if (a === b) return true;
    const k = a + ">" + b;
    if (!keep.has(k)) keep.set(k, !redundant(a, b));
    return keep.get(k);
  });
  const sizes = [...new Set(comp.values())].map((c) => [...comp.values()].filter((x) => x === c).length);
  return { edges, note: `transitive reduction (${sizes.filter((s) => s > 1).length} cycles, largest ${Math.max(...sizes)} nodes)` };
}

function heaviest(g, n) {
  const byFrom = new Map();
  for (const e of g.edges) { if (!byFrom.has(e.from)) byFrom.set(e.from, []); byFrom.get(e.from).push(e); }
  const edges = [...byFrom.values()].flatMap((list) => list.sort((p, q) => q.count - p.count).slice(0, n));
  return { edges, note: `each node's ${n} heaviest outgoing edge${n > 1 ? "s" : ""}` };
}

for (const [base, make, suffix] of [
  ["a", transitiveReduction, "tr"], ["a", (g) => heaviest(g, 2), "k2"],
  ["c", transitiveReduction, "tr"], ["c", (g) => heaviest(g, 1), "k1"],
]) {
  const g = load(base);
  const { edges, note } = make(g);
  const r = { ...g, key: `${base}-${suffix}`, title: `${g.title}, ${note}`, edges };
  save(r);
  console.log(`${r.key}: ${g.edges.length} → ${edges.length} edges (${note})`);
}
