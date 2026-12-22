#!/usr/bin/env python3
"""Check on the AT-SPI bus what Orca does with a field's caret and selection: route the caret, select, read
the selection back at once, clear it. Run the harness with ATSPI_FIELDS=1 first."""
import sys
import time
import gi
gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib

T = Atspi.Text
failed = []


def check(what, expected, actual):
    ok = expected == actual
    print(("ok    " if ok else "WRONG ") + f"{what}: {actual!r}" + ("" if ok else f", expected {expected!r}"))
    if not ok:
        failed.append(what)


def fields():
    desktop = Atspi.get_desktop(0)
    for i in range(desktop.get_child_count()):
        app = desktop.get_child_at_index(i)
        if app and app.get_toolkit_name() == "HultUI":
            found = {}
            stack = [app]
            while stack:
                node = stack.pop()
                found[node.get_name()] = node
                stack += [node.get_child_at_index(i) for i in range(node.get_child_count())]
            return found
    sys.exit("no HultUI application on the bus")


def selection(node):
    """The selections and the caret, as Orca's get_selected_ranges and get_caret_offset read them."""
    ranges = [T.get_selection(node, i) for i in range(T.get_n_selections(node))]
    return [(r.start_offset, r.end_offset) for r in ranges], T.get_caret_offset(node)


events = []
listener = Atspi.EventListener.new(lambda e, _=None: events.append((e.type, e.source.get_name())), None)
for name in ("object:text-caret-moved", "object:text-selection-changed"):
    listener.register(name)

Atspi.init()
found = fields()
for name in ("Input", "Area", "Read-only area", "Editor", "Read-only editor"):
    node = found[name]
    # Each answer is read back straight away, as Orca reads it.
    check(f"{name}: SetCaretOffset(3)", (True, ([], 3)), (T.set_caret_offset(node, 3), selection(node)))
    check(f"{name}: SetSelection with none", (False, ([], 3)), (T.set_selection(node, 0, 1, 2), selection(node)))
    check(f"{name}: AddSelection(0, 5)", (True, ([(0, 5)], 5)), (T.add_selection(node, 0, 5), selection(node)))
    r = T.get_selection(node, 0)
    check(f"{name}: the selected text", "hello", T.get_text(node, r.start_offset, r.end_offset))
    check(f"{name}: a second AddSelection", (False, ([(0, 5)], 5)), (T.add_selection(node, 6, 8), selection(node)))
    check(f"{name}: SetSelection(0, 6, 11)", (True, ([(6, 11)], 11)), (T.set_selection(node, 0, 6, 11), selection(node)))
    check(f"{name}: RemoveSelection(1)", (False, ([(6, 11)], 11)), (T.remove_selection(node, 1), selection(node)))
    check(f"{name}: RemoveSelection(0)", (True, ([], 11)), (T.remove_selection(node, 0), selection(node)))
    check(f"{name}: SetCaretOffset past the end", (True, ([], 11)), (T.set_caret_offset(node, 99), selection(node)))
    check(f"{name}: the text is as it was", "hello world", T.get_text(node, 0, -1))
for name in ("Password", "Disabled", "Screen"):
    node = found[name]
    before = selection(node)
    check(f"{name}: all refused", (False, False, before),
          (T.set_caret_offset(node, 1), T.add_selection(node, 0, 2), selection(node)))

start = time.perf_counter()
for i in range(50):
    T.set_caret_offset(found["Editor"], i % 10)
print(f"        an answer takes {(time.perf_counter() - start) * 1000 / 50:.1f} ms (the harness draws every 10 ms)")

loop = GLib.MainLoop()
GLib.timeout_add(500, loop.quit)
loop.run()
for name in ("Input", "Area", "Editor"):
    told = {kind for kind, source in events if source == name}
    check(f"{name}: told", {"object:text-caret-moved", "object:text-selection-changed"}, told)
check("nothing told of the refused", [], [e for e in events if e[1] in ("Password", "Disabled", "Screen")])
sys.exit(1 if failed else 0)
