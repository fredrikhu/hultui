#!/usr/bin/env python3
"""Check on the AT-SPI bus what Orca does with the caret and selection of a field and of a selectable label: route the caret, select, read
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


def wait(ms):
    loop = GLib.MainLoop()
    GLib.timeout_add(ms, loop.quit)
    loop.run()


events = []
told = []    # what the emoji area's events said: the kind, detail1, detail2 and the text


def heard(e, _=None):
    events.append((e.type, e.source.get_name()))
    if e.source.get_name() == "Emoji area":
        told.append((e.type, e.detail1, e.detail2, e.any_data if "changed:" in e.type else None))


listener = Atspi.EventListener.new(heard, None)
for name in ("object:text-caret-moved", "object:text-selection-changed", "object:text-changed"):
    listener.register(name)

Atspi.init()
found = fields()
for name in ("Input", "Area", "Read-only area", "Editor", "Read-only editor", "Label"):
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

# A label whose text can be selected is a text, and says so; one whose text cannot is its name alone.
check("Plain label: no text", None, found["Plain label"].get_text_iface())
check("Label, plain label and input: selectable-text", [True, False, False],
      [found[n].get_state_set().contains(Atspi.StateType.SELECTABLE_TEXT) for n in ("Label", "Plain label", "Input")])
wrapped, lines, at = found["Wrapped label"], [], 0
while at < T.get_character_count(wrapped):
    r = T.get_string_at_offset(wrapped, at, Atspi.TextGranularity.LINE)
    lines.append(r.content)
    at = max(r.end_offset, at + 1)
check("Wrapped label: its lines are its text", T.get_text(wrapped, 0, -1), "".join(lines))
check("Wrapped label: more than one", True, len(lines) > 1)
r = T.get_string_at_offset(wrapped, 5, Atspi.TextGranularity.WORD)
check("Wrapped label: the word at 5", "two", r.content.strip())
T.get_character_extents(wrapped, 0, Atspi.CoordType.WINDOW)
wait(100)
first, last = (T.get_character_extents(wrapped, i, Atspi.CoordType.WINDOW) for i in (0, T.get_character_count(wrapped) - 1))
check("Wrapped label: its last character is lower than its first", True, last.y >= first.y + first.height)

# Offsets are in characters, as this script's strings are: an emoji is one, and two UTF-16 units in the field.
text = "a😀b 👍🏽c"
end = len(text)
for name in ("Emoji input", "Emoji area", "Emoji editor", "Emoji label"):
    node = found[name]
    check(f"{name}: the text and its count", (text, end), (T.get_text(node, 0, -1), T.get_character_count(node)))
    check(f"{name}: each character", list(text), [chr(T.get_character_at_offset(node, i)) for i in range(end)])
    check(f"{name}: each range of one", list(text), [T.get_text(node, i, i + 1) for i in range(end)])
    r = T.get_string_at_offset(node, 2, Atspi.TextGranularity.CHAR)
    check(f"{name}: the character at 2", ("b", 2, 3), (r.content, r.start_offset, r.end_offset))
    r = T.get_string_at_offset(node, 2, Atspi.TextGranularity.LINE)
    check(f"{name}: the line at 2", (text, 0, end), (r.content, r.start_offset, r.end_offset))
    _, start_offset, end_offset = T.get_attribute_run(node, 2, True)
    check(f"{name}: the run of attributes at 2", (0, end), (start_offset, end_offset))
    carets = []
    for i in range(end + 1):
        T.set_caret_offset(node, i)
        carets.append(T.get_caret_offset(node))
    check(f"{name}: the caret put at each", list(range(end + 1)), carets)
    check(f"{name}: AddSelection(1, 4)", (True, ([(1, 4)], 4)), (T.add_selection(node, 1, 4), selection(node)))
    r = T.get_selection(node, 0)
    check(f"{name}: the selected text", "😀b ", T.get_text(node, r.start_offset, r.end_offset))
    check(f"{name}: SetSelection(0, 4, -1)", (True, ([(4, end)], end)), (T.set_selection(node, 0, 4, -1), selection(node)))
    T.remove_selection(node, 0)
    T.get_character_extents(node, 0, Atspi.CoordType.WINDOW)   # an input's boxes are made once asked for
    wait(100)
    boxes = [T.get_character_extents(node, i, Atspi.CoordType.WINDOW) for i in (0, 1, 2, 3, 6)]
    check(f"{name}: characters side by side", True, all(a.x + a.width <= b.x + 1 for a, b in zip(boxes, boxes[1:])) and boxes[0].width > 0)
    # The editor answers the nearest place between two characters, so: near a character's left edge, and none
    # after two emoji drawn as one.
    points = boxes[:4] if name == "Emoji editor" else boxes
    check(f"{name}: the character at each box", [0, 1, 2, 3, 6][:len(points)],
          [T.get_offset_at_point(node, b.x + b.width // 4, b.y + b.height // 2, Atspi.CoordType.WINDOW) for b in points])

T.set_caret_offset(found["Emoji area"], 3)
wait(300)
told.clear()
T.set_caret_offset(found["Emoji area"], 2)
wait(300)
check("Emoji area: the caret's event", [("object:text-caret-moved", 2, 0, None)], told)
told.clear()
Atspi.Action.do_action(found["Change"], 0)
wait(300)
check("Emoji area: an insertion's event", ("object:text-changed:insert", 2, 2, "😁x"), told[0] if told else None)
check("Emoji area: the text after it", ("a😀😁xb 👍🏽c", 9), (T.get_text(found["Emoji area"], 0, -1), T.get_character_count(found["Emoji area"])))

start = time.perf_counter()
for i in range(50):
    T.set_caret_offset(found["Editor"], i % 10)
print(f"        an answer takes {(time.perf_counter() - start) * 1000 / 50:.1f} ms (the harness draws every 10 ms)")

wait(500)
for name in ("Input", "Area", "Editor", "Label"):
    kinds = {kind for kind, source in events if source == name}
    check(f"{name}: told", {"object:text-caret-moved", "object:text-selection-changed"}, kinds)
check("nothing told of the refused", [], [e for e in events if e[1] in ("Password", "Disabled", "Screen")])
sys.exit(1 if failed else 0)
