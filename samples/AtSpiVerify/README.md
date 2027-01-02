# AtSpiVerify

A desktop verification harness for the Linux AT-SPI2 accessibility bridge
(`HultUI.Platform.Accessibility.Linux`). It drives a real HultUI window through
the **headless** pump — no display, no GL — with the AT-SPI bridge swapped in,
so the accessible tree is exported to the live a11y bus and can be inspected
with the same client stack Orca uses.

Not part of the solution or CI: it needs a running AT-SPI daemon
(`at-spi2-registryd`), which a headless CI runner doesn't have. Run it by hand
when validating the bridge on a real desktop.

## Usage

```sh
# 1. Start the harness (keeps running, emits a change signal every 2s):
dotnet run --project samples/AtSpiVerify

# 2. In another terminal, dump the exported tree (names, roles, states, extents):
python3 samples/AtSpiVerify/atspi_inspect.py

# 3. Or watch live change signals for a few seconds:
python3 samples/AtSpiVerify/atspi_events.py
```

The Python scripts use `gi.repository.Atspi` (pyatspi) — the client library
Orca is built on — so a clean run here is strong evidence the bridge is correct.

The bridge works only while `org.a11y.Status` says assistive technology is on
(`IsEnabled` or `ScreenReaderEnabled`), which Orca and accerciser set and these scripts do
not. The harness therefore says itself that a reader listens
(`AccessibilityClients.Force`), as `HULTUI_ACCESSIBILITY=1` does for any HultUI app; an app
inspected with a plain pyatspi script needs that variable (docs/ENVIRONMENT.md).

With `ATSPI_HEADINGS=1` the harness shows a title whose heading level changes every two seconds and a rich
text editor with headings; `atspi_headings.py` then checks the `level` attribute, that a client which keeps it follows a change, and the
editor's `paragraph-style` runs, and exits with 1 if one is wrong.

With `ATSPI_FORMATS=1` it shows a rich text editor with bold, coloured and struck text, for `atspi_formats.py`:
the attribute runs Orca reads a text's fonts and colours from, with and without the defaults.

With `ATSPI_FORM=1` it shows a labelled, required field that turns invalid and valid again every two seconds;
`atspi_form.py` then checks the label's relation both ways, the `required` and `invalid-entry` states and the
description, from the cache of a client that keeps them, and exits with 1 if one is wrong.

With `ATSPI_TABLE=1` it shows a short table and one of 5,000 rows, whose Size column is hidden and shown again
every two seconds; `atspi_table.py` then checks their rows, columns, cells and headers, both ways round, and that a
client which keeps a row's cells follows the column, and that a name is edited by its cell's action, and exits with 1 if one is wrong.

## What "good" looks like

`atspi_inspect.py` should print the app with toolkit `HultUI`, a root
`application` node, and children with the right roles (`push button`,
`check box`, `label`), non-zero extents, and `Action`/`Component` interfaces.
`atspi_events.py` should show `state-changed:checked` and
`property-change:accessible-name` events as the harness mutates state.

With `ATSPI_FIELDS=1` the harness shows text fields and selectable labels, and `atspi_selection.py` places the caret
and selects in them as Orca does, reads each back at once, reads a wrapped label by its lines, and checks that a
password, a disabled field and a canvas refuse, and that a label that is not selectable is no text.
In fields with emoji it checks that every offset, in answers, setters and events, counts characters as Python's
strings do. It exits with 1 if one is wrong.
