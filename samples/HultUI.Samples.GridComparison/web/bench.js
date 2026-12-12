// The scenarios (Scenarios.cs, Trees.cs) and the harness (Harness.cs, FerroUI's measure) for the web
// grids of grid.js, and the page's other two modes: the real window (RealWindow.cs's contract) and
// one shot of a scenario. Browser.cs drives it over the DevTools protocol.
'use strict';

// ---------------------------------------------------------------------------------------------
// One frame.
//
// The grid's recorded changes are applied in a requestAnimationFrame callback; the browser then
// runs the frame's style, layout, paint and commit, and only after that a message posted from the
// callback is delivered. The frame's work is the time from the callback to the message (the
// method of Speedometer 3's "async" time), and the script between frames counts too. Time the
// main thread waits for the next frame (the display's pace, or the compositor) does not: it is
// neither the page's nor the browser's work. Raster and compositing run on other threads, as a
// HultUI record-only frame rasterizes nothing.
// ---------------------------------------------------------------------------------------------
const Clock = { busy: 0, resumed: 0, frames: 0 };
const channel = new MessageChannel();
let afterFrame = null;
channel.port1.onmessage = () => { const done = afterFrame; afterFrame = null; done(); };

function frame(work) {
  Clock.busy += performance.now() - Clock.resumed;
  return new Promise(resolve => {
    requestAnimationFrame(() => {
      const t = performance.now();
      if (work) work();
      afterFrame = () => {
        const e = performance.now();
        Clock.busy += e - t;
        Clock.frames++;
        Clock.resumed = e;
        resolve();
      };
      channel.port2.postMessage(0);
    });
  });
}

function host() { return document.getElementById('host'); }

/** A grid target (Scenarios.cs IGridTarget): 'table' or 'list'. */
class WebTarget {
  constructor(kind) { this.kind = kind; this.grid = null; }
  async create(spec) {
    this.items = makeRows(spec.rows, spec.rowCount);
    this.grid = new Grid(spec, this.items, this.kind, Viewport.width, Viewport.height);
    host().appendChild(this.grid.root);
    await this.frame();
  }
  async destroy() { if (this.grid) this.grid.root.remove(); this.grid = null; await frame(null); }
  setOffset(x, y) { this.grid.setOffset(x, y); }
  invalidateRows() { if (WebOptions.invalidate !== 'none') this.grid.invalidateRows(); }
  frame() { const g = this.grid; return frame(g ? () => g.flush() : null); }
  insertRow(index, row) { this.grid.insertRow(index, row); }
  removeRow(index) { this.grid.removeRow(index); }
  moveRow(from, to) { this.grid.moveRow(from, to); }
  /** Takes the grid out of the page; its elements are kept, as a web app keeps a detached view. */
  detach() { this.grid.root.remove(); }
  /** Puts it back; a scroll container loses its offset out of the page, so it is set again. */
  attach() { host().appendChild(this.grid.root); this.grid.scrolled = true; }
  sortNext() { this.grid.sortNext(); }
  checksum() { return this.grid ? this.grid.checksum() : 0; }
}

/** What the options of the run say (set by Browser.cs before each benchmark). */
const WebOptions = { invalidate: 'layout' };

// ---------------------------------------------------------------------------------------------
// The scenarios, line for line from Scenarios.cs.
// ---------------------------------------------------------------------------------------------
const Ops = { vertical: 10000, stationary: 25000, horizontal: 6000, horizontalColumn: 1000, edit: 1500, move: 6000, detach: 200 };

async function prepare(t, spec) {
  await t.create(spec);
  if (spec.initialX || spec.initialY) { t.setOffset(spec.initialX || 0, spec.initialY || 0); await t.frame(); }
}

const Bodies = {
  async createAndLayout(t, spec) { await prepare(t, spec); const c = t.checksum(); await t.destroy(); return c; },
  async verticalSmallScrolls(t, _, ops) { for (let i = 1; i <= ops; i++) { t.setOffset(0, i); await t.frame(); } return t.checksum(); },
  async verticalRowScrolls(t, _, ops) { for (let i = 1; i <= ops; i++) { t.setOffset(0, i * 24); t.invalidateRows(); await t.frame(); } return t.checksum(); },
  async verticalJitterScrolls(t, _, ops) { for (let i = 0; i < ops; i++) { t.setOffset(0, (i & 1) === 0 ? 100 : 0); await t.frame(); } return t.checksum(); },
  async stationaryFrames(t, _, ops) { for (let i = 0; i < ops; i++) { t.invalidateRows(); await t.frame(); } return t.checksum(); },
  async horizontalSmallScrolls(t, _, ops) { for (let i = 1; i <= ops; i++) { t.setOffset(i, 0); await t.frame(); } return t.checksum(); },
  async horizontalColumnScrolls(t, _, ops) { for (let i = 0; i < ops; i++) { t.setOffset((i & 1) === 0 ? 100 : 200, 0); await t.frame(); } return t.checksum(); },
  async horizontalFarColumnScrolls(t, _, ops) { for (let i = 0; i < ops; i++) { t.setOffset((i & 1) === 0 ? 90100 : 90000, 0); await t.frame(); } return t.checksum(); },
  async insertRemoveBurst(t, _, ops) {
    for (let i = 0; i < ops; i++) { t.insertRow(2, insertedRow(i)); await t.frame(); t.removeRow(2); await t.frame(); }
    return t.checksum();
  },
  async moveBurst(t, _, ops) {
    for (let i = 0; i < ops; i++) { t.moveRow(2, 12); await t.frame(); t.moveRow(12, 2); await t.frame(); }
    return t.checksum();
  },
  async detachReattach(t, _, ops) {
    for (let i = 0; i < ops; i++) { t.detach(); await t.frame(); t.attach(); await t.frame(); }
    return t.checksum();
  },
  async sortWithFrame(t) { t.sortNext(); await t.frame(); return t.checksum(); },
};

const virt = count => ({ kind: 'virtualization', count });

/** Every grid scenario, in the order of FerroUI's table (Scenarios.Grid). */
function gridScenarios() {
  const list = [{ name: 'create_and_layout_grid', spec: { rows: 'items', rowCount: 1000, columns: virt(12) }, ops: 1, life: 'invocation', body: Bodies.createAndLayout }];
  for (const layout of ['Fixed', 'Auto', 'Star'])
    list.push({ name: 'create_and_first_layout', spec: { rows: 'padded', rowCount: 1000, columns: { kind: 'first', count: 6, layout } }, ops: 1, life: 'invocation', body: Bodies.createAndLayout });
  for (const rows of [10000, 100000]) list.push({ name: 'vertical_small_scrolls', spec: { rows: 'items', rowCount: rows, columns: virt(12) }, ops: Ops.vertical, life: 'iteration', body: Bodies.verticalSmallScrolls });
  for (const rows of [10000, 100000]) list.push({ name: 'vertical_row_scrolls', spec: { rows: 'items', rowCount: rows, columns: virt(12) }, ops: Ops.vertical, life: 'iteration', body: Bodies.verticalRowScrolls });
  for (const rows of [10000, 100000]) list.push({ name: 'vertical_jitter_scrolls', spec: { rows: 'items', rowCount: rows, columns: virt(12) }, ops: Ops.vertical, life: 'iteration', body: Bodies.verticalJitterScrolls });
  list.push({ name: 'forced_stationary_vertical_layouts', spec: { rows: 'items', rowCount: 10000, columns: virt(12) }, ops: Ops.stationary, life: 'iteration', body: Bodies.stationaryFrames });
  list.push({ name: 'horizontal_small_scrolls', spec: { rows: 'items', rowCount: 1000, columns: virt(200) }, ops: Ops.horizontal, life: 'iteration', body: Bodies.horizontalSmallScrolls });
  list.push({ name: 'horizontal_column_scrolls', spec: { rows: 'items', rowCount: 1000, columns: virt(200) }, ops: Ops.horizontalColumn, life: 'iteration', body: Bodies.horizontalColumnScrolls });
  list.push({ name: 'horizontal_far_column_scrolls', spec: { rows: 'items', rowCount: 1000, columns: virt(1000), initialX: 90000 }, ops: Ops.horizontalColumn, life: 'iteration', body: Bodies.horizontalFarColumnScrolls });
  list.push({ name: 'sort_thousand_rows_with_frame', spec: { rows: 'descending', rowCount: 1000, columns: { kind: 'idtitle', count: 2 } }, ops: 1, life: 'shared', body: Bodies.sortWithFrame });
  for (const rows of [10000, 100000]) list.push({ name: 'collection_insert_remove_burst', spec: { rows: 'items', rowCount: rows, columns: virt(12) }, ops: Ops.edit, life: 'iteration', body: Bodies.insertRemoveBurst });
  for (const rows of [10000, 100000]) list.push({ name: 'collection_move_burst', spec: { rows: 'items', rowCount: rows, columns: virt(12) }, ops: Ops.move, life: 'iteration', body: Bodies.moveBurst });
  list.push({ name: 'detach_reattach', spec: { rows: 'items', rowCount: 10000, columns: virt(50) }, ops: Ops.detach, life: 'iteration', body: Bodies.detachReattach });
  return list;
}

function parameters(spec) {
  let p = `Rows=${spec.rowCount}, Columns=${spec.columns.count}`;
  if (spec.columns.kind === 'first') p += `, Layout=${spec.columns.layout}`;
  return p + ', Text=Platform';
}

const Targets = { table: 'WebTable', list: 'WebList' };

/** The trees (Trees.cs): expand the root, a frame, collapse, a frame. */
class WebTree {
  constructor(kind) {
    this.tree = new Tree(kind, Viewport.width, Viewport.height);
    host().appendChild(this.tree.el);
  }
  async show() { await frame(() => this.tree.flush()); }
  async expandCollapse(frames) {
    this.tree.setExpanded(true);
    if (frames) await frame(() => this.tree.flush());
    const count = this.tree.shown;
    this.tree.setExpanded(false);
    if (frames) await frame(() => this.tree.flush());
    return count;
  }
  dispose() { this.tree.el.remove(); }
}

/** The source-only scenarios: the models without the page (Trees.cs Models). */
const Models = {
  sort() {
    const rows = makeRows('descending', 1000);
    let descending = false;
    const byId = (a, b) => a.id - b.id, byIdDown = (a, b) => b.id - a.id;
    return () => { descending = !descending; return rows.slice().sort(descending ? byIdDown : byId)[0].id; };
  },
  tree() {
    const root = { id: 0, title: 'Row 0', expanded: false, children: makeRows('descending', 1000) };
    const flatten = () => { const out = [{ depth: 0, item: root }]; if (root.expanded) for (const c of root.children) out.push({ depth: 1, item: c }); return out; };
    return () => { root.expanded = true; const count = flatten().length; root.expanded = false; return count + flatten().length; };
  },
};

/** Every benchmark: { target, scenario, parameters, operations, single, create(ops) -> instance }. */
function benchmarks() {
  const list = [];
  for (const s of gridScenarios()) {
    // Neither HultUI target has an automatic width, and the web grids keep to them: n/a.
    if (s.spec.columns.layout === 'Auto') continue;
    for (const kind of ['table', 'list']) {
      list.push({
        target: Targets[kind], scenario: s.name, parameters: parameters(s.spec), operations: s.ops,
        single: s.life === 'iteration',
        create(ops) {
          const t = new WebTarget(kind);
          let created = false;
          if (s.life === 'invocation') return { invoke: () => s.body(t, s.spec, ops), dispose: async () => {} };
          if (s.life === 'iteration') {
            return {
              async setup() { if (created) await t.destroy(); await prepare(t, s.spec); created = true; },
              invoke: () => s.body(t, s.spec, ops),
              dispose: async () => { if (created) await t.destroy(); },
            };
          }
          return {
            init: () => prepare(t, s.spec),
            invoke: () => s.body(t, s.spec, ops),
            dispose: async () => { await t.destroy(); },
          };
        },
      });
    }
  }
  const tree = 'Rows=1000, Columns=2, Text=Platform';
  list.push({ target: 'WebTable', scenario: 'sort_thousand_rows', parameters: tree, operations: 1, single: false,
    create() { const next = Models.sort(); return { invoke: async () => next(), dispose: async () => {} }; } });
  list.push({ target: 'WebTable', scenario: 'expand_collapse_thousand_rows', parameters: tree, operations: 1, single: false,
    create() { const next = Models.tree(); return { invoke: async () => next(), dispose: async () => {} }; } });
  for (const kind of ['table', 'list']) {
    list.push({ target: Targets[kind], scenario: 'expand_collapse_thousand_rows_with_frames', parameters: tree, operations: 1, single: false,
      create() {
        let t = null;
        return {
          async init() { t = new WebTree(kind); await t.show(); },
          invoke: () => t.expandCollapse(true),
          dispose: async () => { t.dispose(); await frame(null); },
        };
      } });
  }
  return list;
}

function fullName(b) { return `comparison::${b.target}.${b.scenario}[${b.parameters}]`; }

// ---------------------------------------------------------------------------------------------
// The harness: FerroUI's measure, as Harness.cs ports it.
// ---------------------------------------------------------------------------------------------
async function timeIteration(instance, invocations, single) {
  if (single) await instance.setup();
  if (self.gc) { self.gc(); self.gc(); }
  const frames0 = Clock.frames;
  const start = performance.now();
  Clock.busy = 0;
  Clock.resumed = start;
  let sink = 0;
  for (let i = 0; i < invocations; i++) sink += await instance.invoke();
  const end = performance.now();
  Clock.busy += end - Clock.resumed;
  self.sink = (self.sink | 0) + sink;
  return { wall: end - start, busy: Clock.busy, frames: Clock.frames - frames0 };
}

async function measure(name, o) {
  WebOptions.invalidate = o.invalidate || 'layout';
  const b = benchmarks().find(x => fullName(x) === name);
  if (!b) throw new Error('no benchmark ' + name);

  // A short pre-warm in this page (Harness.cs PreWarm: the setup and a shortened invocation).
  const warm = b.create(Math.min(b.operations, 200));
  if (warm.init) await warm.init();
  for (let pass = 0; pass < 2; pass++) { if (warm.setup) await warm.setup(); await warm.invoke(); }
  await warm.dispose();

  // A grid for the whole benchmark is made outside the time, as Registry.cs makes it.
  const instance = b.create(b.operations);
  if (instance.init) await instance.init();
  const single = b.single;
  let invocations = 1;
  if (!single) {
    for (;;) {
      const elapsed = (await timeIteration(instance, invocations, false)).wall;
      if (elapsed >= o.minIterationMs || invocations >= 2 ** 40) break;
      const needed = elapsed === 0 ? invocations * 16 : Math.min(Math.ceil(invocations * (o.minIterationMs / elapsed) * 1.1), invocations * 16);
      invocations = Math.max(needed, invocations + 1);
    }
  }
  for (let i = 0; i < o.warmup; i++) await timeIteration(instance, invocations, single);

  const operations = invocations * b.operations;
  const busy = [], wall = [];
  let frames = 0;
  for (let i = 0; i < o.iterations; i++) {
    const it = await timeIteration(instance, invocations, single);
    busy.push(it.busy * 1e6 / operations);
    wall.push(it.wall * 1e6 / operations);
    frames += it.frames;
  }
  await instance.dispose();

  const mean = v => v.reduce((a, x) => a + x, 0) / v.length;
  const sorted = busy.slice().sort((a, b) => a - b);
  const m = mean(busy);
  const median = sorted.length % 2 === 0 ? (sorted[sorted.length / 2 - 1] + sorted[sorted.length / 2]) / 2 : sorted[(sorted.length - 1) / 2];
  const sd = Math.sqrt(busy.reduce((a, x) => a + (x - m) * (x - m), 0) / Math.max(1, busy.length - 1));
  return {
    Target: b.target, Scenario: b.scenario, Parameters: b.parameters, Invocations: invocations, Operations: b.operations,
    MeanNs: m, MedianNs: median, MinNs: sorted[0], StdDevNs: sd, AllocatedBytesPerOp: 0, Gen0: 0, Gen1: 0, Gen2: 0,
    Frames: frames, EmptyFrames: 0, WallMeanNs: mean(wall),
  };
}

function list() { return benchmarks().map(fullName); }

// ---------------------------------------------------------------------------------------------
// --browser-shots: one operation of a scenario, where its effect shows (Shots.cs OneOperation).
// ---------------------------------------------------------------------------------------------
async function shot(kind, scenario, layout) {
  host().textContent = '';
  const s = gridScenarios().find(x => x.name === scenario && (!layout || x.spec.columns.layout === layout));
  const t = new WebTarget(kind);
  await prepare(t, s.spec);
  let did = 'first frame';
  switch (scenario) {
    case 'vertical_small_scrolls': t.setOffset(0, 37); did = 'scrolled to y 37'; break;
    case 'vertical_row_scrolls': t.setOffset(0, 240); t.invalidateRows(); did = 'scrolled to y 240, told'; break;
    case 'vertical_jitter_scrolls': t.setOffset(0, 100); did = 'scrolled to y 100'; break;
    case 'forced_stationary_vertical_layouts': t.invalidateRows(); did = 'told'; break;
    case 'horizontal_small_scrolls': t.setOffset(37, 0); did = 'scrolled to x 37'; break;
    case 'horizontal_column_scrolls': t.setOffset(200, 0); did = 'scrolled to x 200'; break;
    case 'horizontal_far_column_scrolls': t.setOffset(90100, 0); did = 'scrolled to x 90,100'; break;
    case 'collection_insert_remove_burst': t.insertRow(2, insertedRow(7)); did = 'inserted at 2'; break;
    case 'collection_move_burst': t.moveRow(2, 12); did = 'moved 2 to 12'; break;
    case 'detach_reattach': t.detach(); await t.frame(); t.attach(); did = 'detached, attached'; break;
    case 'sort_thousand_rows_with_frame': t.sortNext(); did = 'sorted descending'; break;
  }
  await t.frame();
  // Two more frames, so the screenshot is of what the frame drew.
  await frame(null);
  await frame(null);
  return { did, rows: t.checksum() };
}

async function shotTree(kind) {
  host().textContent = '';
  const t = new WebTree(kind);
  await t.show();
  t.tree.setExpanded(true);
  await t.show();
  await frame(null);
  return { rows: t.tree.shown };
}

// ---------------------------------------------------------------------------------------------
// The real window (RealWindow.cs's contract): the grid fills the window and moves down `step` px
// a frame, at the display's pace; START after `warmup` frames, END after `frames` more. The marks go
// to Browser.cs's server, which prints them.
// ---------------------------------------------------------------------------------------------
function realWindow(q) {
  const kind = q.get('target') || 'table', columns = +(q.get('columns') || 12), rowCount = +(q.get('rows') || 10000);
  const step = +(q.get('step') || 1), warmup = +(q.get('warmup') || 600), frames = +(q.get('frames') || 3000);
  document.title = 'realwindow-web-' + kind;
  const mark = text => navigator.sendBeacon('/mark', text);
  const items = makeRows('items', rowCount);
  let grid = null, width = 0, height = 0, y = 0, n = 0;
  const build = () => {
    width = innerWidth; height = innerHeight;
    if (grid) grid.root.remove();
    grid = new Grid({ columns: virt(columns) }, items, kind, width, height);
    host().appendChild(grid.root);
    mark(`SIZE ${width} ${height}`);
  };
  build();
  addEventListener('resize', () => { if (innerWidth !== width || innerHeight !== height) build(); });
  const tick = () => {
    n++;
    if (n === warmup) mark(`START ${Date.now()}`);
    if (n === warmup + frames) { mark(`END ${Date.now()} ${frames}`); return; }
    const end = Math.max(0, rowCount * Viewport.rowHeight - height);
    y += step;
    if (y > end) y = 0;
    grid.setOffset(0, y);
    grid.flush();
    requestAnimationFrame(tick);
  };
  requestAnimationFrame(tick);
}

const q = new URLSearchParams(location.search);
if (q.get('mode') === 'window') addEventListener('DOMContentLoaded', () => realWindow(q));
self.bench = { measure, list, shot, shotTree, isolated: () => self.crossOriginIsolated };
