#!/usr/bin/env python3
"""Check tables on the AT-SPI bus as Orca reads them: rows, columns, the cell at a place and the place of a cell, its
column's header, and that a client which keeps a row's cells follows a column that is hidden and shown again. Run the
harness with ATSPI_TABLE=1 first."""
import sys
import time
import gi
gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib

failed = []


def check(what, expected, actual):
    ok = expected == actual
    print(("ok    " if ok else "WRONG ") + f"{what}: {actual!r}" + ("" if ok else f", expected {expected!r}"))
    if not ok:
        failed.append(what)


def tables():
    desktop = Atspi.get_desktop(0)
    for i in range(desktop.get_child_count()):
        app = desktop.get_child_at_index(i)
        if app and app.get_toolkit_name() == "HultUI":
            stack = [app]
            while stack:
                node = stack.pop()
                if node.get_role_name() == "table":
                    yield app, node
                    continue   # its rows may be thousands
                stack += [c for c in (node.get_child_at_index(k) for k in range(node.get_child_count())) if c]


def names(row):
    return [row.get_child_at_index(k).get_name() for k in range(row.get_child_count())]


def wait_for(columns, table):
    """Until the table has just come to show this many columns: there are nearly two seconds then."""
    grid = table.get_table_iface()
    for want in (5 - columns, columns):
        until = time.time() + 6
        while grid.get_n_columns() != want:
            if time.time() > until:
                sys.exit(f"the table never showed {want} columns")
            time.sleep(0.02)
    time.sleep(0.2)


Atspi.init()
found = {node.get_name(): (app, node) for app, node in tables()}
check("the tables", ["Files", "Many files"], sorted(found))
for name, rows in (("Files", 40), ("Many files", 5000)):
    app, table = found[name]
    # Read from the application, not from what the client keeps.
    Atspi.Accessible.set_cache_mask(app, Atspi.Cache.NONE)
    wait_for(3, table)
    grid = table.get_table_iface()
    check(f"{name}: rows and columns", (rows, 3), (grid.get_n_rows(), grid.get_n_columns()))
    row = table.get_child_at_index(rows - 3)
    check(f"{name}: a row", ("table row", 3, rows - 3), (row.get_role_name(), row.get_child_count(), row.get_index_in_parent()))
    check(f"{name}: its cells", [f"file {rows - 3}", f"{rows - 3} KB", "Text"], names(row))
    cell = grid.get_accessible_at(7, 1)
    check(f"{name}: the cell at 7, 1", ("table cell", "7 KB", 1), (cell.get_role_name(), cell.get_name(), cell.get_index_in_parent()))
    check(f"{name}: is in the row", table.get_child_at_index(7).get_name(), cell.get_parent().get_name())
    at = cell.get_table_cell()
    ok, r, c = at.get_position()
    check(f"{name}: says its place", (True, 7, 1), (ok, r, c))
    check(f"{name}: and its table", name, at.get_table().get_name())
    check(f"{name}: spans one", (1, 1), (at.get_row_span(), at.get_column_span()))
    check(f"{name}: its header", ["Size"], [h.get_name() for h in at.get_column_header_cells()])
    check(f"{name}: the first header", ("table column header", True),
          (grid.get_column_header(0).get_role_name(), grid.get_column_header(0).get_name().startswith("Name")))
    index = grid.get_index_at(7, 1)
    check(f"{name}: its index, and back", (7, 1), (grid.get_row_at_index(index), grid.get_column_at_index(index)))
    check(f"{name}: a column's words", ["Name", "Size", "Kind"], [grid.get_column_description(k) for k in range(3)])
    check(f"{name}: the chosen row", ([1], True, False), (list(grid.get_selected_rows()), grid.is_row_selected(1), grid.is_row_selected(2)))
    check(f"{name}: no cell past the end", None, grid.get_accessible_at(rows, 0))
    first = grid.get_accessible_at(0, 0).get_component_iface().get_extents(Atspi.CoordType.SCREEN)
    second = grid.get_accessible_at(0, 1).get_component_iface().get_extents(Atspi.CoordType.SCREEN)
    check(f"{name}: a cell's box", (120, 100, first.x + first.width), (first.width, second.width, second.x))

# What a client keeps of a row, as the column goes and comes.
seen = {name: [] for name in found}
events = []
listener = Atspi.EventListener.new(lambda event, _=None: events.append(event.type), None)
listener.register("object:children-changed")
for app, _ in found.values():
    Atspi.Accessible.set_cache_mask(app, Atspi.Cache.ALL)


def read():
    for name, (_, table) in found.items():
        now = names(table.get_child_at_index(7))
        if not seen[name] or now != seen[name][-1]:
            seen[name].append(now)
    return True


loop = GLib.MainLoop()
GLib.timeout_add(200, read)
GLib.timeout_add_seconds(9, loop.quit)
loop.run()
cycle = [["file 7", "7 KB", "Text"], ["file 7", "Text"]]
for name, rows in seen.items():
    first = cycle.index(rows[0]) if rows and rows[0] in cycle else 0
    check(f"{name}: a row's cells follow the column, from the client's cache",
          [cycle[(first + k) % 2] for k in range(max(4, len(rows)))], rows)
print("       ", len(events), "events", sorted(set(events)))
sys.exit(1 if failed else 0)
