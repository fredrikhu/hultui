#!/usr/bin/env python3
"""Check tables on the AT-SPI bus as Orca reads them: rows, columns, the cell at a place and the place of a cell, its
column's header, that a client which keeps a row's cells follows a column that is hidden and shown again, and that a cell
which can be edited is edited by its action. Run the harness with ATSPI_TABLE=1 first."""
import sys
import time
import gi
gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib

# Called by the interface: a cell has a table and a position of other kinds too.
Table, Cell = Atspi.Table, Atspi.TableCell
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
    for want in (5 - columns, columns):
        until = time.time() + 6
        while Table.get_n_columns(table) != want:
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
    check(f"{name}: rows and columns", (rows, 3), (Table.get_n_rows(table), Table.get_n_columns(table)))
    row = table.get_child_at_index(rows - 3)
    check(f"{name}: a row", ("table row", 3, rows - 3), (row.get_role_name(), row.get_child_count(), row.get_index_in_parent()))
    check(f"{name}: its cells", [f"file {rows - 3}", f"{rows - 3} KB", "Text"], names(row))
    cell = Table.get_accessible_at(table, 7, 1)
    check(f"{name}: the cell at 7, 1", ("table cell", "7 KB", 1), (cell.get_role_name(), cell.get_name(), cell.get_index_in_parent()))
    check(f"{name}: is in the row", table.get_child_at_index(7).get_name(), cell.get_parent().get_name())
    _, r, c = Cell.get_position(cell)
    check(f"{name}: says its place", (7, 1), (r, c))
    check(f"{name}: and its table", name, Cell.get_table(cell).get_name())
    check(f"{name}: spans one", (1, 1), (Cell.get_row_span(cell), Cell.get_column_span(cell)))
    check(f"{name}: its place and span in one", [7, 1, 1, 1], list(Cell.get_row_column_span(cell))[-4:])
    check(f"{name}: its header", ["Size"], [h.get_name() for h in Cell.get_column_header_cells(cell)])
    check(f"{name}: the first header", ("table column header", True),
          (Table.get_column_header(table, 0).get_role_name(), Table.get_column_header(table, 0).get_name().startswith("Name")))
    index = Table.get_index_at(table, 7, 1)
    check(f"{name}: its index, and back", (7, 1), (Table.get_row_at_index(table, index), Table.get_column_at_index(table, index)))
    check(f"{name}: a column's words", ["Name", "Size", "Kind"], [Table.get_column_description(table, k) for k in range(3)])
    check(f"{name}: the chosen row", ([1], True, False), (list(Table.get_selected_rows(table)), Table.is_row_selected(table, 1), Table.is_row_selected(table, 2)))
    check(f"{name}: no cell past the end", None, Table.get_accessible_at(table, rows, 0))
    first = Table.get_accessible_at(table, 0, 0).get_component_iface().get_extents(Atspi.CoordType.SCREEN)
    second = Table.get_accessible_at(table, 0, 1).get_component_iface().get_extents(Atspi.CoordType.SCREEN)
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

# A name can be edited, but for file 1's. The Size column comes and goes meanwhile, each time with a build of the table.
for name, (app, table) in found.items():
    Atspi.Accessible.set_cache_mask(app, Atspi.Cache.NONE)
    actions = [[Atspi.Action.get_action_name(cell, k) for k in range(Atspi.Action.get_n_actions(cell))] if cell.get_action_iface() else []
               for cell in (Table.get_accessible_at(table, *at) for at in ((3, 0), (1, 0), (3, Table.get_n_columns(table) - 1)))]
    check(f"{name}: what can be done to three cells", [["edit"], [], []], actions)
    check(f"{name}: an edit is begun", True, Atspi.Action.do_action(Table.get_accessible_at(table, 3, 0), 0))
    time.sleep(2.5)
    # Each build of the table makes the row's objects again: one asked for just before it is gone as it is read.
    editor = None
    for _ in range(20):
        try:
            field = Table.get_accessible_at(table, 3, 0).get_child_at_index(0)
            if field:
                editor = (field.get_role_name(), field.get_name(), Atspi.Text.get_text(field, 0, -1),
                          field.get_state_set().contains(Atspi.StateType.FOCUSED))
                break
        except GLib.Error:
            pass
        time.sleep(0.2)
    check(f"{name}: its editor, with the focus", ("entry", "Name", "file 3", True), editor)
sys.exit(1 if failed else 0)
