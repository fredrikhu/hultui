#!/usr/bin/env python3
"""Check a rich text editor's fonts and colours on the AT-SPI bus as Orca reads them: the runs of one format,
each attribute's name and value, what the defaults are, and one attribute asked for by name. Run the harness
with ATSPI_FORMATS=1 first."""
import sys
import gi
gi.require_version("Atspi", "2.0")
from gi.repository import Atspi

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
                    return node
    sys.exit(f"no {name!r} in a HultUI application on the bus")


def runs(node, include_defaults):
    found, at, end = [], 0, node.get_character_count()
    while at < end:
        attributes, start, stop = Atspi.Text.get_attribute_run(node, at, include_defaults)
        found.append((Atspi.Text.get_text(node, start, stop), dict(attributes)))
        at = max(stop, at + 1)
    return found


Atspi.init()
text = find("Letter text")

plain = {"family-name": "Inter", "size": "12", "weight": "400", "style": "normal", "underline": "none",
         "strikethrough": "false", "fg-color": "17,34,51", "bg-color": "255,255,255", "justification": "left"}
check("the defaults", plain, dict(Atspi.Text.get_default_attributes(text)))

differing = runs(text, False)
check("the runs", ["Letter\n", "One ", "bold", " word\n", "red\n", "item"], [words for words, _ in differing])
check("the heading's style", "Heading 1", differing[0][1].get("paragraph-style"))
check("what sets the rest apart", [
    {},
    {"weight": "700", "style": "italic"},
    {},
    {"strikethrough": "true", "fg-color": "200,16,32", "bg-color": "255,240,0"},
    {"paragraph-style": "Bulleted list"},
], [attributes for _, attributes in differing[1:]])
check("a run with the defaults", {**plain, "weight": "700", "style": "italic"}, runs(text, True)[2][1])

check("an attribute asked for by name", "700", Atspi.Text.get_text_attribute_value(text, 12, "weight"))
check("a default asked for by name", "400", Atspi.Text.get_text_attribute_value(text, 8, "weight"))
sys.exit(1 if failed else 0)
