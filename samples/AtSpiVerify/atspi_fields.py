#!/usr/bin/env python3
"""Check a form's field on the AT-SPI bus as Orca reads it: the label's relation both ways, the `required` and
`invalid-entry` states and the description, which change. Run the harness with ATSPI_FIELDS=1 first."""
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
    found = []
    for i in range(desktop.get_child_count()):
        app = desktop.get_child_at_index(i)
        if app and app.get_toolkit_name() == "HultUI":
            found += [(app, node) for node in walk(app) if node.get_name() == name]
    if len(found) != 2:
        sys.exit(f"{len(found)} nodes named {name!r} in HultUI applications on the bus, expected a label and a field")
    return sorted(found, key=lambda pair: pair[1].get_role_name() != "label")


def relations(node):
    return [(r.get_relation_type().value_nick, [r.get_target(i).get_role_name() for i in range(r.get_n_targets())])
            for r in node.get_relation_set()]


Atspi.init()
(app, label), (_, field) = find("Age")
check("the label's relation", [("label-for", [field.get_role_name()])], relations(label))
check("the field's relation", [("labelled-by", ["label"])], relations(field))
check("the application has none", [], relations(app))
check("the field is required", True, field.get_state_set().contains(Atspi.StateType.REQUIRED))
check("the label is not", False, label.get_state_set().contains(Atspi.StateType.REQUIRED))

# A client may keep a node's states and description; then the change signals are what keep them right.
Atspi.Accessible.set_cache_mask(app, Atspi.Cache.ALL)


def wrong():
    return field.get_state_set().contains(Atspi.StateType.INVALID_ENTRY), field.get_description()


seen = [wrong()]


def read():
    now = wrong()
    if now != seen[-1]:
        seen.append(now)
    return True


events = []
listener = Atspi.EventListener.new(lambda event, _=None: events.append(event.type), None)
for name in ("object:state-changed:invalid-entry", "object:property-change:accessible-description"):
    listener.register(name)
loop = GLib.MainLoop()
GLib.timeout_add(200, read)
GLib.timeout_add_seconds(9, loop.quit)
loop.run()

print("       ", seen)
print("       ", len(events), "events", sorted(set(events)))
cycle = [(False, "In years."), (True, "Enter your age. In years.")]
settled = [s for s in seen if s in cycle]   # a read may fall between the two signals of a change
first = cycle.index(settled[0]) if settled else 0
check("the field turns invalid and valid again, from the client's cache",
      [cycle[(first + i) % 2] for i in range(max(4, len(settled)))], settled)
sys.exit(1 if failed else 0)
