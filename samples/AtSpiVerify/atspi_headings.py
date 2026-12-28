#!/usr/bin/env python3
"""Check headings on the AT-SPI bus as Orca reads them: a title's `level` attribute, which changes, and the
`paragraph-style` of a rich text editor's paragraphs. Run the harness with ATSPI_HEADINGS=1 first."""
import sys
import gi
gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib

failed = []


def check(what, expected, actual):
    ok = expected == actual
    print(("ok    " if ok else "WRONG ") + f"{what}: {actual!r}" + ("" if ok else f", expected {expected!r}"))
    if not ok:
        failed.append(what)


def walk(node):
    yield node
    for i in range(node.get_child_count()):
        child = node.get_child_at_index(i)
        if child:
            yield from walk(child)


def find(name):
    desktop = Atspi.get_desktop(0)
    for i in range(desktop.get_child_count()):
        app = desktop.get_child_at_index(i)
        if app and app.get_toolkit_name() == "HultUI":
            for node in walk(app):
                if node.get_name() == name:
                    return app, node
    sys.exit(f"no {name!r} in a HultUI application on the bus")


Atspi.init()
(app, title), (_, notes) = find("Reports"), find("Notes")

runs, at, end = [], 0, notes.get_character_count()
while at < end:
    attributes, start, stop = Atspi.Text.get_attribute_run(notes, at, True)
    runs.append((attributes.get("paragraph-style"), start, stop))
    at = max(stop, at + 1)
check("the editor's paragraph-style runs", [("Heading 1", 0, 8), (None, 8, 13), ("Heading 2", 13, 17)], runs)
check("paragraph-style asked for by name", "Heading 2", Atspi.Text.get_text_attribute_value(notes, 14, "paragraph-style"))

# A client may keep a node's role and attributes; then the change signals are what keep them right.
Atspi.Accessible.set_cache_mask(app, Atspi.Cache.ALL)


def heading():
    # A label has no level; a client that caches attributes reads the 0 the change told it.
    level = (title.get_attributes() or {}).get("level")
    return title.get_role_name(), None if level == "0" else level


seen = [heading()]


def read():
    now = heading()
    if now != seen[-1]:
        seen.append(now)
    return True


listener = Atspi.EventListener.new(lambda event, _=None: None, None)
for name in ("object:attributes-changed", "object:property-change:accessible-role"):
    listener.register(name)
loop = GLib.MainLoop()
GLib.timeout_add(200, read)
GLib.timeout_add_seconds(9, loop.quit)
loop.run()

print("       ", seen)
cycle = [("heading", "1"), ("heading", "3"), ("label", None)]
first = cycle.index(seen[0]) if seen[0] in cycle else 0
check("the title's levels in turn, from the client's cache",
      [cycle[(first + i) % 3] for i in range(max(4, len(seen)))], seen)
sys.exit(1 if failed else 0)
