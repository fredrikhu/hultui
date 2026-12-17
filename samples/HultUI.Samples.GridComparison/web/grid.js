// The web side of the grid comparison: the same rows, columns and viewport as Model.cs, and two
// hand-written DOM grids, the counterparts of the HultUI targets (Targets.cs):
//
// - "table" (TableView's counterpart): a header with every column's label, sort mark and resize
//   grip, and rows that hold a cell for every column (no column virtualization).
// - "list" (the bare VirtualList's counterpart): a header line and rows that hold only the cells
//   of the columns on screen (a binary search over the column edges), placed at their offset.
//
// Both virtualize their rows the way fast web grids do: a native scroll container over a canvas
// as tall as every row, the rows on screen absolutely placed in it, a row that scrolls out handed
// to the row that scrolls in, and a row's text replaced only when its item changed.
'use strict';

const Viewport = { width: 800, height: 500, rowHeight: 24, fontSize: 12, fontFamily: 'Arial' };

// How rows are placed and isolated, from the page's address (?place=top|transform&contain=1). The
// defaults were the fastest of the four in a trial (2026-11-25), by up to 5 %: `top`, no containment.
const Placement = (() => {
  const q = new URLSearchParams(location.search);
  return { top: q.get('place') !== 'transform', contain: q.get('contain') === '1' };
})();

function placeRow(el, y) {
  if (Placement.top) el.style.top = y + 'px';
  else el.style.transform = `translateY(${y}px)`;
}

/** The rows of a set (Model.cs RowSets.Make). */
function makeRows(set, count) {
  const rows = new Array(count);
  for (let x = 0; x < count; x++) {
    if (set === 'items') rows[x] = { id: x, title: 'Item ' + x };
    else if (set === 'padded') rows[x] = { id: x, title: 'Item ' + x + 'x'.repeat(x % 20) };
    else rows[x] = { id: count - x, title: 'Row ' + (count - x) };
  }
  return rows;
}

/** The row the insert/remove burst inserts at its i-th operation. */
function insertedRow(i) { return { id: -i, title: 'Inserted ' + i }; }

/** The columns of a scenario (Model.cs ColumnSet.Columns): { header, cell, suffix, px | star }. */
function columnsOf(set) {
  if (set.kind === 'virtualization') {
    const list = [{ header: 'ID', cell: 'id', suffix: 0, px: 80 }];
    for (let c = 1; c < set.count; c++) list.push({ header: 'Column ' + c, cell: 'suffixed', suffix: c, px: 100 });
    return list;
  }
  if (set.kind === 'first') {
    const list = [];
    for (let c = 0; c < 6; c++) {
      list.push(set.layout === 'Star'
        ? { header: 'Column ' + c, cell: 'suffixed', suffix: c, star: 1 }
        : { header: 'Column ' + c, cell: 'suffixed', suffix: c, px: 124 });
    }
    return list;
  }
  return [{ header: 'ID', cell: 'id', suffix: 0, px: 80 }, { header: 'Title', cell: 'title', suffix: 0, px: 100 }];
}

function cellText(column, row) {
  if (column.cell === 'id') return String(row.id);
  if (column.cell === 'title') return row.title;
  return row.title + '-' + column.suffix;
}

const css = `
.grid { position: absolute; left: 0; top: 0; display: flex; flex-direction: column; overflow: hidden;
  background: #fff; color: #1b1b1b; font: ${Viewport.fontSize}px ${Viewport.fontFamily}; }
/* The header scrolls in a scroller of its own, kept at the rows' offset: a scroll offset is a
   compositor update, where moving the header with a transform made the browser lay out the page's
   layers again every frame (traced: 430 us a frame, 650 with will-change). */
.hv { flex: none; height: ${Viewport.rowHeight}px; overflow-x: auto; overflow-y: hidden; position: relative;
  border-bottom: 1px solid #e3e6ea; box-sizing: border-box; scrollbar-width: none; }
.hv::-webkit-scrollbar { display: none; }
.header { display: flex; height: 100%; align-items: center; }
.hcell { flex: none; position: relative; box-sizing: border-box; padding: 0 8px; display: flex;
  align-items: center; height: 100%; overflow: hidden; white-space: nowrap; font-weight: bold; color: #50607a; }
.hcell .label { flex: 0 1 auto; overflow: hidden; }
.hcell .sort { flex: none; margin-left: 4px; font-size: 9px; }
.hcell .grip { position: absolute; left: 0; top: 6px; bottom: 6px; width: 7px; margin-left: -3px; cursor: col-resize; }
.hcell .grip::after { content: ''; position: absolute; left: 3px; top: 0; bottom: 0; width: 1px; background: #d4d9e0; }
.body { flex: 1 1 0; min-height: 0; overflow: auto; position: relative; scrollbar-width: none; }
.body::-webkit-scrollbar { display: none; }
.canvas { position: relative; }
.row { position: absolute; left: 0; top: 0; height: ${Viewport.rowHeight}px; display: flex; align-items: center; box-sizing: border-box; }
.contain .row { contain: strict; }
.cell { flex: none; box-sizing: border-box; padding: 0 8px; overflow: hidden; white-space: nowrap; }
.line .cell { padding: 0; }
.star .cell, .star .hcell { flex: 1 1 0; min-width: 0; }
`;
function installStyle() {
  if (document.getElementById('grid-style')) return;
  const style = document.createElement('style');
  style.id = 'grid-style';
  style.textContent = css;
  document.head.appendChild(style);
}

function div(className) {
  const d = document.createElement('div');
  d.className = className;
  return d;
}

/**
 * A grid of rows and columns in a viewport of width x height. kind is 'table' or 'list'.
 * Every change (offset, edit, sort) is recorded and applied in flush(), which the frame calls.
 */
class Grid {
  constructor(spec, items, kind, width, height) {
    installStyle();
    this.kind = kind;
    this.items = items;
    this.columns = columnsOf(spec.columns);
    this.fixed = this.columns.every(c => c.px !== undefined);
    this.edges = new Float64Array(this.columns.length + 1);
    for (let i = 0; i < this.columns.length; i++) this.edges[i + 1] = this.edges[i] + (this.fixed ? this.columns[i].px : 0);
    this.rowWidth = this.fixed ? this.edges[this.columns.length] : 0;
    this.width = width;
    this.height = height;
    this.bodyHeight = height - Viewport.rowHeight;
    this.x = 0;
    this.y = 0;
    this.virtualColumns = kind === 'list' && this.fixed;
    [this.first, this.end] = this.virtualColumns ? this.range(0) : [0, this.columns.length];
    this.descending = false;
    this.rows = new Map();   // item -> its row on screen
    this.pool = [];          // rows off screen, hidden
    this.stamp = 0;
    this.fresh = [];
    this.scrolled = true;
    this.dirty = true;

    const root = this.root = div('grid' + (this.fixed ? '' : ' star') + (kind === 'list' ? ' line' : '')
      + (Placement.contain ? ' contain' : ''));
    root.style.width = width + 'px';
    root.style.height = height + 'px';
    const hv = this.hv = div('hv');
    this.header = div('header');
    if (this.rowWidth) this.header.style.width = this.rowWidth + 'px';
    hv.appendChild(this.header);
    this.body = div('body');
    this.canvas = div('canvas');
    this.canvas.style.width = this.rowWidth ? this.rowWidth + 'px' : '100%';
    this.canvas.style.height = this.items.length * Viewport.rowHeight + 'px';
    this.body.appendChild(this.canvas);
    root.appendChild(hv);
    root.appendChild(this.body);
    this.buildHeader();
  }

  /** The columns that reach into the viewport scrolled to x: [first, end). */
  range(x) {
    const n = this.columns.length;
    const upper = v => { let lo = 0, hi = n; while (lo < hi) { const mid = (lo + hi) >>> 1; if (this.edges[mid] <= v) lo = mid + 1; else hi = mid; } return lo; };
    const first = Math.max(0, upper(x) - 1);
    const end = Math.min(n, upper(x + this.width - 0.001));
    return [first, Math.max(first + 1, end)];
  }

  buildHeader() {
    const h = this.header;
    h.textContent = '';
    if (this.kind === 'table') {
      // Every column: its label, its sort mark and its resize grip, as TableView's header has them.
      this.sortMark = null;
      this.columns.forEach((c, i) => {
        const cell = div('hcell');
        if (c.px !== undefined) cell.style.width = c.px + 'px';
        const label = document.createElement('span');
        label.className = 'label';
        label.textContent = c.header;
        const sort = document.createElement('span');
        sort.className = 'sort';
        cell.appendChild(label);
        cell.appendChild(sort);
        if (i > 0) cell.appendChild(div('grip'));
        if (i === 0) this.sortMark = sort;
        h.appendChild(cell);
      });
    } else {
      // The cells of the columns on screen, as plain as the rows' (the list's header is a line).
      h.style.paddingLeft = this.virtualColumns ? this.edges[this.first] + 'px' : '';
      for (let i = this.first; i < this.end; i++) {
        const c = this.columns[i];
        const cell = div('cell');
        if (c.px !== undefined) cell.style.width = c.px + 'px';
        cell.textContent = c.header;
        h.appendChild(cell);
      }
    }
  }

  // ---- what the scenarios do; each takes effect in the next frame's flush() ----

  setOffset(x, y) {
    if (y !== this.y || x !== this.x) {
      this.y = y;
      if (x !== this.x) {
        this.x = x;
        if (this.virtualColumns) {
          const [first, end] = this.range(x);
          if (first !== this.first || end !== this.end) {
            this.first = first;
            this.end = end;
            this.columnsChanged = true;
          }
        }
      }
      this.scrolled = true;
      this.dirty = true;
    }
  }

  /** The DOM has no "measure the rows again"; this dirties the rows' container's layout. */
  invalidateRows() {
    this.flip = !this.flip;
    this.canvas.style.minHeight = this.flip ? '1px' : '0px';
  }

  itemsChanged() {
    this.canvas.style.height = this.items.length * Viewport.rowHeight + 'px';
    this.dirty = true;
  }

  insertRow(index, row) { this.items.splice(index, 0, row); this.itemsChanged(); }
  removeRow(index) { this.items.splice(index, 1); this.itemsChanged(); }
  moveRow(from, to) { const [row] = this.items.splice(from, 1); this.items.splice(to, 0, row); this.dirty = true; }

  sortNext() {
    this.descending = !this.descending;
    if (this.descending) this.items.sort((a, b) => b.id - a.id);
    else this.items.sort((a, b) => a.id - b.id);
    if (this.sortMark) this.sortMark.textContent = this.descending ? '▼' : '▲';
    this.dirty = true;
  }

  /** The rows on screen now. */
  checksum() { return this.rows.size; }

  // ---- the frame's work ----

  flush() {
    if (this.scrolled) {
      this.scrolled = false;
      if (this.columnsChanged) { this.columnsChanged = false; this.buildHeader(); }
      this.hv.scrollLeft = this.x;
      this.body.scrollLeft = this.x;
      this.body.scrollTop = this.y;
    }
    if (this.dirty) { this.dirty = false; this.render(); }
  }

  /**
   * The rows on screen, each kept with its item (React's key): an item still on screen keeps its
   * row and only moves to its new place; a row whose item left is handed to an item that came in.
   * So a scroll by a row fills one row, an insert moves the rows below it and fills one, and a
   * move fills none.
   */
  render() {
    const rh = Viewport.rowHeight, n = this.items.length;
    const top = Math.min(this.y, Math.max(0, n * rh - this.bodyHeight));
    const start = Math.min(n, Math.floor(top / rh));
    const end = Math.min(n, Math.ceil((top + this.bodyHeight) / rh));
    const stamp = ++this.stamp, fresh = this.fresh;
    fresh.length = 0;
    for (let i = start; i < end; i++) {
      const row = this.rows.get(this.items[i]);
      if (row === undefined) { fresh.push(i); continue; }
      row.stamp = stamp;
      if (row.index !== i) { row.index = i; placeRow(row.el, i * rh); }
      if (row.first !== this.first || row.end !== this.end) this.bind(row, row.item);
    }
    for (const [item, row] of this.rows) {
      if (row.stamp !== stamp) { this.rows.delete(item); this.pool.push(row); }
    }
    for (const i of fresh) {
      const item = this.items[i];
      const row = this.pool.pop() || this.makeRow();
      if (row.hidden) { row.hidden = false; row.el.style.display = ''; }
      row.stamp = stamp;
      this.rows.set(item, row);
      if (row.index !== i) { row.index = i; placeRow(row.el, i * rh); }
      this.bind(row, item);
    }
    for (const row of this.pool) {
      if (!row.hidden) { row.hidden = true; row.index = -1; row.el.style.display = 'none'; }
    }
  }

  makeRow() {
    const el = div('row');
    el.style.width = this.rowWidth ? this.rowWidth + 'px' : '100%';
    this.canvas.appendChild(el);
    return { el, cells: [], item: null, index: -1, first: -1, end: -1, hidden: false };
  }

  bind(row, item) {
    const first = this.first, end = this.end, cols = this.columns;
    if (row.first !== first || row.end !== end) {
      const need = end - first;
      while (row.cells.length > need) row.el.removeChild(row.cells.pop());
      while (row.cells.length < need) {
        const cell = div('cell');
        cell.appendChild(document.createTextNode(''));
        row.el.appendChild(cell);
        row.cells.push(cell);
      }
      if (this.virtualColumns) row.el.style.paddingLeft = this.edges[first] + 'px';
      for (let k = 0; k < need; k++) {
        const c = cols[first + k];
        if (c.px !== undefined) row.cells[k].style.width = c.px + 'px';
      }
      row.first = first;
      row.end = end;
    }
    row.item = item;
    for (let k = 0, need = end - first; k < need; k++) {
      const text = cellText(cols[first + k], item);
      const node = row.cells[k].firstChild;
      if (node.data !== text) node.data = text;
    }
  }
}

/**
 * The tree of the comparison (Trees.cs): a root (id 0, "Row 0") whose children are ids 1000 down to
 * 1, an entry its id and title, indented 16 px a level, 24 px high. 'table' expands through a tree
 * model and its flattening (TreeView's counterpart); 'list' adds and removes the children from the
 * entries (the bare list's).
 */
class Tree {
  constructor(kind, width, height) {
    installStyle();
    this.kind = kind;
    this.children = makeRows('descending', 1000);
    this.root = { id: 0, title: 'Row 0', expanded: false, children: this.children };
    this.entries = this.flatten();
    this.height = height;
    this.el = div('grid line' + (Placement.contain ? ' contain' : ''));
    this.el.style.width = width + 'px';
    this.el.style.height = height + 'px';
    this.body = div('body');
    this.canvas = div('canvas');
    this.canvas.style.width = '100%';
    this.body.appendChild(this.canvas);
    this.el.appendChild(this.body);
    this.rows = new Map();
    this.pool = [];
    this.dirty = true;
  }

  flatten() {
    const out = [{ depth: 0, item: this.root }];
    if (this.root.expanded) for (const child of this.root.children) out.push({ depth: 1, item: child });
    return out;
  }

  setExpanded(open) {
    if (this.kind === 'table') {
      if (this.root.expanded === open) return;
      this.root.expanded = open;
      this.entries = this.flatten();
    } else {
      if (open === this.entries.length > 1) return;
      if (open) for (const child of this.children) this.entries.push({ depth: 1, item: child });
      else this.entries.length = 1;
    }
    this.dirty = true;
  }

  get shown() { return this.entries.length; }

  flush() {
    if (!this.dirty) return;
    this.dirty = false;
    const rh = Viewport.rowHeight, n = this.entries.length;
    this.canvas.style.height = n * rh + 'px';
    const end = Math.min(n, Math.ceil(this.height / rh));
    for (const [i, row] of this.rows) if (i >= end) { this.rows.delete(i); this.pool.push(row); }
    for (let i = 0; i < end; i++) {
      let row = this.rows.get(i);
      if (row === undefined) {
        row = this.pool.pop();
        if (row === undefined) {
          const el = div('row');
          el.style.width = '100%';
          const id = div('cell'), title = div('cell');
          id.appendChild(document.createTextNode(''));
          title.appendChild(document.createTextNode(''));
          el.appendChild(id);
          el.appendChild(title);
          this.canvas.appendChild(el);
          row = { el, id: id.firstChild, title: title.firstChild, entry: null };
        } else row.el.style.display = '';
        placeRow(row.el, i * rh);
        this.rows.set(i, row);
      }
      const entry = this.entries[i];
      if (row.entry === entry) continue;
      row.entry = entry;
      row.el.style.paddingLeft = entry.depth * 16 + 'px';
      const id = String(entry.item.id);
      if (row.id.data !== id) row.id.data = id;
      if (row.title.data !== entry.item.title) row.title.data = entry.item.title;
    }
    for (const row of this.pool) row.el.style.display = 'none';
  }
}
