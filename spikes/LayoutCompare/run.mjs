// Lays out every graphs/*.json with the JavaScript engines and writes layouts/<engine>-<graph>.json
// in the shared format (y down; boxes [left, top, width, height]; edges as SVG path data with
// absolute M/L/C only). MSAGL's layouts and our own sketch come from ArchGraph --export.
//
//   node run.mjs              all engines on all graphs but d
//   node run.mjs --stress     each engine on d (532 nodes, 2,507 edges), in a child process, 120 s cap
//   node run.mjs <engine> <graph>   one run (what --stress spawns)
import fs from "node:fs";
import path from "node:path";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import ELK from "elkjs/lib/elk.bundled.js";
import dagre from "@dagrejs/dagre";
import { Graphviz } from "@hpcc-js/wasm-graphviz";

const here = path.dirname(fileURLToPath(import.meta.url));
const graphsDir = path.join(here, "graphs");
const outDir = path.join(here, "layouts");
fs.mkdirSync(outDir, { recursive: true });

// Spacing shared with MSAGL's run: 16 between nodes, 40 between layers, container title band.
const GAP = 16, LAYER = 40, PAD_TOP = 30, PAD = 12;
const r1 = (v) => Math.round(v * 10) / 10;
const weight = (count) => 1 + Math.floor(Math.log2(count));

function load(key) { return JSON.parse(fs.readFileSync(path.join(graphsDir, key + ".json"), "utf8")); }

function children(g) {
  const kids = new Map([[null, { clusters: [], nodes: [] }]]);
  for (const c of g.clusters) kids.set(c.id, { clusters: [], nodes: [] });
  for (const c of g.clusters) kids.get(c.parent).clusters.push(c);
  for (const n of g.nodes) kids.get(n.parent).nodes.push(n);
  return kids;
}

const clusterMinWidth = (c) => c.label.length * 7 + 2 * PAD + 8;

// ---------------------------------------------------------------- ELK
const elk = new ELK();
function elkGraph(g, opts) {
  const kids = children(g);
  const build = (cid) => {
    const k = kids.get(cid);
    return [
      ...k.clusters.map((c) => ({
        id: c.id,
        layoutOptions: {
          "elk.padding": `[top=${PAD_TOP},left=${PAD},bottom=${PAD},right=${PAD}]`,
          "elk.nodeSize.constraints": "MINIMUM_SIZE",
          "elk.nodeSize.minimum": `(${clusterMinWidth(c)}, 40)`,
        },
        children: build(c.id),
      })),
      ...k.nodes.map((n) => ({ id: n.id, width: n.w, height: n.h })),
    ];
  };
  return {
    id: "root",
    layoutOptions: {
      "elk.json.shapeCoords": "ROOT",
      "elk.json.edgeCoords": "ROOT",
      "elk.spacing.nodeNode": String(GAP),
      "elk.layered.spacing.nodeNodeBetweenLayers": String(LAYER),
      "elk.spacing.edgeNode": "10",
      "elk.spacing.edgeEdge": "6",
      "elk.spacing.componentComponent": String(GAP * 2),
      "elk.direction": "DOWN",
      ...opts,
    },
    children: build(null),
    edges: g.edges.map((e, i) => ({ id: "e" + i, sources: [e.from], targets: [e.to] })),
  };
}

async function runElk(g, opts, spline) {
  const out = await elk.layout(elkGraph(g, opts));
  const nodes = {}, clusters = {}, edges = [];
  const clusterIds = new Set(g.clusters.map((c) => c.id));
  const walk = (n) => {
    for (const c of n.children ?? []) {
      (clusterIds.has(c.id) ? clusters : nodes)[c.id] = [r1(c.x), r1(c.y), r1(c.width), r1(c.height)];
      walk(c);
    }
  };
  walk(out);
  const allEdges = [];
  const collect = (n) => { for (const e of n.edges ?? []) allEdges.push(e); for (const c of n.children ?? []) collect(c); };
  collect(out);
  const byId = new Map(allEdges.map((e) => [e.id, e]));
  g.edges.forEach((ge, i) => {
    const e = byId.get("e" + i);
    const s = e?.sections?.[0];
    let d = null;
    if (s) {
      const pts = [s.startPoint, ...(s.bendPoints ?? []), s.endPoint];
      if (spline && pts.length >= 4 && (pts.length - 1) % 3 === 0) {
        d = `M${r1(pts[0].x)},${r1(pts[0].y)}`;
        for (let k = 1; k < pts.length; k += 3)
          d += ` C${r1(pts[k].x)},${r1(pts[k].y)} ${r1(pts[k + 1].x)},${r1(pts[k + 1].y)} ${r1(pts[k + 2].x)},${r1(pts[k + 2].y)}`;
      } else d = "M" + pts.map((p) => `${r1(p.x)},${r1(p.y)}`).join(" L");
    }
    edges.push({ from: ge.from, to: ge.to, count: ge.count, d });
  });
  return { nodes, clusters, edges };
}

// ---------------------------------------------------------------- dagre
function runDagre(g) {
  const dg = new dagre.graphlib.Graph({ compound: true, multigraph: false });
  dg.setGraph({ rankdir: "TB", nodesep: GAP, ranksep: LAYER, edgesep: 8, marginx: 0, marginy: 0 });
  dg.setDefaultEdgeLabel(() => ({}));
  for (const c of g.clusters) dg.setNode(c.id, { label: c.label, paddingTop: PAD_TOP, paddingLeft: PAD, paddingRight: PAD, paddingBottom: PAD });
  for (const n of g.nodes) dg.setNode(n.id, { width: n.w, height: n.h });
  for (const c of g.clusters) if (c.parent) dg.setParent(c.id, c.parent);
  for (const n of g.nodes) if (n.parent) dg.setParent(n.id, n.parent);
  for (const e of g.edges) dg.setEdge(e.from, e.to, { weight: weight(e.count) });
  dagre.layout(dg);
  const box = (v) => [r1(v.x - v.width / 2), r1(v.y - v.height / 2), r1(v.width), r1(v.height)];
  const nodes = {}, clusters = {};
  for (const n of g.nodes) nodes[n.id] = box(dg.node(n.id));
  for (const c of g.clusters) clusters[c.id] = box(dg.node(c.id));
  const edges = g.edges.map((e) => {
    const pts = dg.edge(e.from, e.to)?.points;
    return { from: e.from, to: e.to, count: e.count, d: pts ? "M" + pts.map((p) => `${r1(p.x)},${r1(p.y)}`).join(" L") : null };
  });
  return { nodes, clusters, edges };
}

// ---------------------------------------------------------------- Graphviz
let graphviz;
const q = (s) => '"' + s.replace(/\\/g, "\\\\").replace(/"/g, '\\"') + '"';
function dotSource(g, engine) {
  const kids = children(g);
  const lines = [
    "digraph G {",
    `graph [compound=true, newrank=true, splines=${engine === "osage" ? "false" : "true"}, nodesep=${GAP / 72}, ranksep=${LAYER / 72}, ` +
      `fontname="Segoe UI", fontsize=12, margin=0, pack=true, packmode="graph", ratio=auto${engine === "fdp" ? ", K=0.6" : ""}];`,
    `node [shape=box, fixedsize=true, fontsize=12, label=""];`,
    `edge [arrowsize=0.6];`,
  ];
  const emit = (cid, indent) => {
    const k = kids.get(cid);
    for (const c of k.clusters) {
      lines.push(`${indent}subgraph ${q("cluster_" + c.id)} { label=${q(c.label)}; labeljust=l; margin=${PAD};`);
      emit(c.id, indent + "  ");
      lines.push(`${indent}}`);
    }
    for (const n of k.nodes) lines.push(`${indent}${q(n.id)} [width=${n.w / 72}, height=${n.h / 72}];`);
  };
  emit(null, "  ");
  for (const e of g.edges) lines.push(`  ${q(e.from)} -> ${q(e.to)} [weight=${weight(e.count)}];`);
  lines.push("}");
  return lines.join("\n");
}

async function runGraphviz(g, engine) {
  graphviz ??= await Graphviz.load();
  const out = JSON.parse(graphviz.layout(dotSource(g, engine), "json", engine));
  const [, , , H] = out.bb.split(",").map(Number);
  const nodes = {}, clusters = {};
  const byGvid = new Map();
  for (const o of out.objects ?? []) {
    byGvid.set(o._gvid, o);
    if (o.bb && o.name?.startsWith("cluster_")) {
      const [x0, y0, x1, y1] = o.bb.split(",").map(Number);
      clusters[o.name.slice("cluster_".length)] = [r1(x0), r1(H - y1), r1(x1 - x0), r1(y1 - y0)];
    } else if (o.pos) {
      const [x, y] = o.pos.split(",").map(Number);
      const w = o.width * 72, h = o.height * 72;
      nodes[o.name] = [r1(x - w / 2), r1(H - y - h / 2), r1(w), r1(h)];
    }
  }
  const P = (s) => { const [x, y] = s.split(",").map(Number); return `${r1(x)},${r1(H - y)}`; };
  const edges = [];
  const done = new Set();
  for (const e of out.edges ?? []) {
    const from = byGvid.get(e.tail).name, to = byGvid.get(e.head).name;
    done.add(from + "\u0000" + to);
    let d = null;
    if (e.pos) {
      let tip = null;
      const pts = [];
      for (const part of e.pos.trim().split(/\s+/)) {
        if (part.startsWith("e,")) tip = part.slice(2);
        else if (part.startsWith("s,")) continue;
        else pts.push(part);
      }
      if (engine === "osage" || pts.length < 4) d = "M" + pts.map(P).join(" L");
      else {
        d = "M" + P(pts[0]);
        for (let k = 1; k + 2 < pts.length; k += 3) d += ` C${P(pts[k])} ${P(pts[k + 1])} ${P(pts[k + 2])}`;
      }
      if (tip) d += " L" + P(tip);
    }
    const ge = g.edges.find((x) => x.from === from && x.to === to);
    edges.push({ from, to, count: ge?.count ?? 1, d });
  }
  // osage leaves edges unrouted; draw them straight between centres so the picture is complete.
  if (engine === "osage")
    for (const e of edges)
      if (!e.d && nodes[e.from] && nodes[e.to]) {
        const [a, b] = [nodes[e.from], nodes[e.to]];
        e.d = `M${r1(a[0] + a[2] / 2)},${r1(a[1] + a[3] / 2)} L${r1(b[0] + b[2] / 2)},${r1(b[1] + b[3] / 2)}`;
      }
  return { nodes, clusters, edges };
}

// ---------------------------------------------------------------- the engines
const ENGINES = {
  "elk-layered": {
    note: "ELK layered, containers included in one layout (INCLUDE_CHILDREN), orthogonal edges",
    run: (g) => runElk(g, { "elk.algorithm": "layered", "elk.hierarchyHandling": "INCLUDE_CHILDREN", "elk.edgeRouting": "ORTHOGONAL" }, false),
  },
  "elk-layered-spline": {
    note: "ELK layered, INCLUDE_CHILDREN, spline edges",
    run: (g) => runElk(g, { "elk.algorithm": "layered", "elk.hierarchyHandling": "INCLUDE_CHILDREN", "elk.edgeRouting": "SPLINES" }, true),
  },
  "elk-layered-aspect": {
    note: "ELK layered, INCLUDE_CHILDREN, orthogonal, aspect ratio 1.6 and model order kept",
    run: (g) => runElk(g, {
      "elk.algorithm": "layered", "elk.hierarchyHandling": "INCLUDE_CHILDREN", "elk.edgeRouting": "ORTHOGONAL",
      "elk.aspectRatio": "1.6", "elk.layered.considerModelOrder.strategy": "NODES_AND_EDGES",
      "elk.layered.crossingMinimization.forceNodeModelOrder": "false",
    }, false),
  },
  "elk-layered-wrap": {
    note: "ELK layered, INCLUDE_CHILDREN, orthogonal, graph wrapping (MULTI_EDGE) and connected-component compaction, aspect 1.6",
    run: (g) => runElk(g, {
      "elk.algorithm": "layered", "elk.hierarchyHandling": "INCLUDE_CHILDREN", "elk.edgeRouting": "ORTHOGONAL",
      "elk.aspectRatio": "1.6", "elk.layered.wrapping.strategy": "MULTI_EDGE",
      "elk.layered.compaction.connectedComponents": "true", "elk.separateConnectedComponents": "true",
    }, false),
  },
  dagre: { note: "dagre (compound), polyline edges", run: (g) => runDagre(g) },
  "graphviz-dot": { note: "Graphviz dot with clusters (newrank), spline edges", run: (g) => runGraphviz(g, "dot") },
  "graphviz-fdp": { note: "Graphviz fdp (force-directed) with clusters, spline edges", run: (g) => runGraphviz(g, "fdp") },
  "graphviz-osage": { note: "Graphviz osage: containers packed, edges straight (not routed)", run: (g) => runGraphviz(g, "osage") },
};

async function once(engineKey, graphKey) {
  const g = load(graphKey);
  const eng = ENGINES[engineKey];
  let t = performance.now();
  await eng.run(g);
  const coldMs = performance.now() - t;
  t = performance.now();
  const res = await eng.run(g);
  const ms = performance.now() - t;
  const out = { engine: engineKey, graph: graphKey, note: eng.note, ms: r1(ms), coldMs: r1(coldMs), ...res };
  fs.writeFileSync(path.join(outDir, `${engineKey}-${graphKey}.json`), JSON.stringify(out));
  return out;
}

const args = process.argv.slice(2);
if (args.length === 2) {
  const out = await once(args[0], args[1]);
  console.log(`${args[0]} ${args[1]} ${out.ms} ms (cold ${out.coldMs})`);
} else if (args[0] === "--stress") {
  for (const engine of Object.keys(ENGINES)) {
    const t = performance.now();
    const r = spawnSync(process.execPath, [fileURLToPath(import.meta.url), engine, "d"], { timeout: 120_000, encoding: "utf8" });
    const wall = ((performance.now() - t) / 1000).toFixed(1);
    if (r.error?.code === "ETIMEDOUT" || r.signal) console.log(`  ${engine.padEnd(20)} d: stopped after 120 s (${wall} s wall)`);
    else if (r.status !== 0) console.log(`  ${engine.padEnd(20)} d: FAILED ${(r.stderr || "").split("\n").find((l) => l.trim()) ?? ""}`);
    else console.log(`  ${engine.padEnd(20)} d: ${r.stdout.trim()} (${wall} s wall, two runs + start)`);
  }
} else {
  const graphs = fs.readdirSync(graphsDir).map((f) => f.replace(/\.json$/, "")).filter((k) => k !== "d").sort();
  for (const graphKey of graphs) {
    const line = [];
    for (const engine of Object.keys(ENGINES)) {
      try {
        const out = await once(engine, graphKey);
        const routed = out.edges.filter((e) => e.d).length;
        line.push(`${engine} ${out.ms} ms${routed < out.edges.length ? ` (${routed}/${out.edges.length} edges)` : ""}`);
      } catch (e) {
        line.push(`${engine} FAILED ${String(e?.message ?? e).split("\n")[0].slice(0, 120)}`);
      }
    }
    console.log(`${graphKey}: ${line.join("; ")}`);
  }
}
