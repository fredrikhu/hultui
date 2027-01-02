using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using HultUI.Headless;
using HultUI.Platform.Accessibility.Linux;

using Text = HultUI.Core.Builders.Text;

// Drives a real HultUI window through the headless pump — no display, no GL —
// with the AT-SPI2 bridge swapped in, so the accessible tree is exported to the
// live a11y bus for inspection with pyatspi / accerciser / orca.

// ATSPI_SCALE lets us verify device-pixel extents (default 1×).
float scale = float.TryParse(Environment.GetEnvironmentVariable("ATSPI_SCALE"), out var s) ? s : 1f;
using var session = HeadlessSession.Create(width: 400, height: 300, scale: scale);
Console.WriteLine($"[harness] display scale = {scale}");

int count = 0;
var counter = Text.New("Count: 0");
var button = Button.New("Increment");
var checkbox = Checkbox.New(false, "Enable feature");
// The framework only infers a Button role for a clickable element, so a real
// click handler is what makes this export as a "push button".
button.OnClick(_ => counter.Content = $"Count: {++count}");

// A named List container so a client can find it by role+name and count its
// children across bulk add/remove cycles (used by ATSPI_BULK verification).
var list = Flex.Column(gap: 2).AccessibleRole(AccessibilityRole.List).AccessibleName("bulk-list");

var column = Flex.Column(gap: 8).Padding(12).Children(
    Text.New("HultUI AT-SPI Verify"),
    button,
    checkbox,
    counter,
    list);
session.Window.SetRoot(column);

// The bridge is active only while org.a11y.Status says assistive technology is on, which Orca
// and accerciser set and a plain pyatspi script, like the ones beside this file, does not: say
// here that one listens (HULTUI_ACCESSIBILITY=0 still turns it off).
AccessibilityClients.Force ??= true;

var actionHost = session.Window.InstallActionRouter();
var bridge = session.Window.InstallAccessibilityBridge(new LinuxAccessibilityBridge(actionHost));
session.PumpFrame();

Console.WriteLine($"[harness] bridge.IsActive = {bridge.IsActive}");
if (!bridge.IsActive)
{
    Console.WriteLine("[harness] AT-SPI bus not reachable / Embed failed — nothing to inspect. Exiting.");
    return;
}

Console.WriteLine("[harness] Exported to the a11y bus. Toolkit name = 'HultUI'.");

// ── Headings mode (ATSPI_HEADINGS=1): a title whose level goes 1 → 3 → none → 1 every 2 s, and a rich text
//    editor with headings, for atspi_headings.py: what a caching client reads of both.
if (Environment.GetEnvironmentVariable("ATSPI_HEADINGS") == "1")
{
    var title = Text.New("Reports").Heading(1);
    column.AddChild(title);
    column.AddChild(RichTextEditor.New(new RichDocument(
    [
        RichBlock.Heading(1, "Meeting"), RichBlock.Paragraph("Body"), RichBlock.Heading(2, "Next"),
    ])).AccessibleName("Notes").Width(300).Height(120));
    bool hstop = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; hstop = true; };
    for (int step = 0; !hstop; step++)
    {
        title.HeadingLevel = (step % 3) switch { 0 => 1, 1 => 3, _ => 0 };
        for (int t = 0; t < 20 && !hstop; t++) { session.PumpFrame(TimeSpan.FromMilliseconds(100)); Thread.Sleep(100); }
    }
    return;
}

// ── Formats mode (ATSPI_FORMATS=1): a rich text editor with bold, coloured and linked text, for
//    atspi_formats.py: the attribute runs Orca reads a text's fonts and colours from.
if (Environment.GetEnvironmentVariable("ATSPI_FORMATS") == "1")
{
    column.AddChild(RichTextEditor.New(new RichDocument(
    [
        RichBlock.Heading(1, "Letter"),
        RichBlock.Paragraph("One bold word", new RichSpan(4, 4, new RichMarks(InlineStyle.Bold | InlineStyle.Italic))),
        RichBlock.Paragraph("red", new RichSpan(0, 3, new RichMarks(InlineStyle.Strike, Color: new Color(200, 16, 32), Highlight: new Color(255, 240, 0)))),
        RichBlock.Of(BlockKind.BulletItem, "item"),
    ])).AccessibleName("Letter text").FontFamily("Inter, sans-serif").FontSize(16).TextColor(new Color(17, 34, 51))
        .Style(new TextInputStyle { Background = Color.White }).Width(300).Height(160));
    bool rstop = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; rstop = true; };
    while (!rstop) { session.PumpFrame(TimeSpan.FromMilliseconds(100)); Thread.Sleep(100); }
    return;
}

// ── Form mode (ATSPI_FORM=1): a labelled, required field that turns invalid and valid again every 2 s, for
//    atspi_form.py: the label's relation both ways, and what a caching client reads of the rest.
if (Environment.GetEnvironmentVariable("ATSPI_FORM") == "1")
{
    var field = Field.New("Age", TextInput.New("")).Required().Hint("In years.");
    column.AddChild(field);
    bool fstop = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; fstop = true; };
    for (int step = 0; !fstop; step++)
    {
        field.Error(step % 2 == 0 ? null : "Enter your age.");
        for (int t = 0; t < 20 && !fstop; t++) { session.PumpFrame(TimeSpan.FromMilliseconds(100)); Thread.Sleep(100); }
    }
    return;
}

// ── Table mode (ATSPI_TABLE=1): a short table whose rows have objects and a long one whose rows are served on
//    demand, whose Size column is hidden and shown again every 2 s, for atspi_table.py.
if (Environment.GetEnvironmentVariable("ATSPI_TABLE") == "1")
{
    var page = new Tables();
    session.Window.SetRoot(page.Mount());
    bool tstop = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; tstop = true; };
    while (!tstop)
    {
        for (int t = 0; t < 20 && !tstop; t++) { session.PumpFrame(TimeSpan.FromMilliseconds(100)); Thread.Sleep(100); }
        page.TurnSize();
    }
    return;
}

// ── Bulk mode (ATSPI_BULK=1): cycle the named List through empty → N children →
//    empty so a *live* pyatspi client (see atspi_bulk_verify.py) can confirm it
//    observes the correct child count after the coalesced children-changed
//    signals. This is the real-client check for the event-coalescing change:
//    per-node cache add/remove + one children-changed nudge per parent must keep
//    a caching client's view of the container correct.
if (Environment.GetEnvironmentVariable("ATSPI_BULK") == "1")
{
    int n = int.TryParse(Environment.GetEnvironmentVariable("ATSPI_BULK_N"), out var pn) ? pn : 200;
    Console.WriteLine($"[harness] BULK mode: cycling '{list.AccessibleName}' 0 ⇄ {n} children every 3s. Ctrl+C to stop.");
    bool bstop = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; bstop = true; };
    int cycle = 0;
    while (!bstop)
    {
        // Fill.
        for (int i = 0; i < n; i++)
            list.AddChild(Box.New().AccessibleRole(AccessibilityRole.ListItem)
                .AccessibleName($"item {i}").Children(Text.New($"item {i}")));
        session.PumpFrame();
        Console.WriteLine($"[harness] cycle {cycle} FILLED  → EXPECT list children={n} (applyChanges={bridge.DebugApplyChangesCalls})");
        for (int t = 0; t < 10 && !bstop; t++) { Thread.Sleep(300); session.PumpFrame(); }

        // Empty.
        while (list.Children.Count > 0) list.RemoveChild(list.Children[^1]);
        session.PumpFrame();
        Console.WriteLine($"[harness] cycle {cycle} EMPTIED → EXPECT list children=0 (applyChanges={bridge.DebugApplyChangesCalls})");
        for (int t = 0; t < 10 && !bstop; t++) { Thread.Sleep(300); session.PumpFrame(); }
        cycle++;
    }
    Console.WriteLine("[harness] Stopped.");
    return;
}

// ── Fields mode (ATSPI_FIELDS=1): fields that take a client's caret and selection, and texts that do not,
//    for atspi_selection.py.
if (Environment.GetEnvironmentVariable("ATSPI_FIELDS") == "1")
{
    const string words = "hello world";
    var disabled = TextInput.New(words).AccessibleName("Disabled").Width(300);
    disabled.AccessibleEnabled = false;
    var screen = Canvas.New().AccessibleRole(AccessibilityRole.Document).AccessibleName("Screen").Width(300).Height(20);
    screen.TextSource = new Words();   // a text that is only read, as a terminal's
    const string emoji = "a😀b 👍🏽c";   // 7 characters, 10 UTF-16 units: a client counts the first
    var typed = TextArea.New(emoji).AccessibleName("Emoji area").Width(300).Height(40);
    column.Children(
        TextInput.New(emoji).AccessibleName("Emoji input").Width(300),
        typed,
        RichTextEditor.New(RichDocument.FromPlainText(emoji)).AccessibleName("Emoji editor").Width(300).Height(40),
        Button.New("Change").OnClick(_ => typed.Text = "a😀😁xb 👍🏽c"),
        TextInput.New(words).AccessibleName("Input").Width(300),
        TextArea.New(words).AccessibleName("Area").Width(300).Height(40),
        TextArea.New(words).ReadOnly().AccessibleName("Read-only area").Width(300).Height(40),
        RichTextEditor.New(RichDocument.FromPlainText(words)).AccessibleName("Editor").Width(300).Height(40),
        RichTextEditor.New(RichDocument.FromPlainText(words)).ReadOnly().AccessibleName("Read-only editor").Width(300).Height(40),
        Text.New(words).Selectable().AccessibleName("Label"),
        Text.New(emoji).Selectable().AccessibleName("Emoji label"),
        Text.New("one two three four five six seven eight nine ten").Selectable().AccessibleName("Wrapped label").Width(120),
        Text.New(words).AccessibleName("Plain label"),
        TextInput.New(words).Password().AccessibleName("Password").Width(300),
        disabled,
        screen);
    bool fstop = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; fstop = true; };
    while (!fstop) { session.PumpFrame(TimeSpan.FromMilliseconds(10)); Thread.Sleep(10); }
    return;
}

Console.WriteLine("[harness] Running. Ctrl+C to stop. Emitting a state change every 2s.");

// Keep the process alive and generate periodic change signals so an AT client
// can observe children-changed / state-changed / property-change traffic.
// Everything stays on this (main) thread: PumpFrame dispatches to the thread it
// was first pumped on, so a synchronous loop avoids a cross-thread deadlock.
bool toggled = false;
bool stop = false;
int tick = 0;
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop = true; };

while (!stop)
{
    Thread.Sleep(300);
    if (stop) break;

    // Pump each iteration so an AT-triggered DoAction the client queued gets
    // drained (and its click dispatched) promptly. The counter is driven ONLY
    // by button clicks, so its value == how many times an AT invoked the button.
    session.PumpFrame();

    if (++tick % 10 == 0)
    {
        toggled = !toggled;
        checkbox.IsChecked = toggled; // periodic state-change for signal testing

        // Reorder: move the button to the end, then back — a same-set, new-order
        // change that produces a TreeDiff.Reordered.
        column.RemoveChild(button);
        if (toggled) column.AddChild(button); else column.InsertChild(1, button);
        session.PumpFrame();
        Console.WriteLine($"[harness] button-invokes={count} checkbox={toggled} " +
            $"button-at={(toggled ? "end" : "index1")} applyChanges={bridge.DebugApplyChangesCalls}");
    }
}

Console.WriteLine("[harness] Stopped.");

sealed class Words : IAccessibleTextSource
{
    public AccessibleText? AccessibleText { get; } = new("hello world", caret: 0);
}

sealed class Tables : Component
{
    private readonly TableView<int> _short, _long;
    private readonly Dictionary<int, string> _named = [];

    public Tables()
    {
        (_short, _long) = (Make(), Make());
        _short.SetSort("name", SortDirection.Ascending);
    }

    private TableView<int> Make() => new(
    [
        new() { Id = "name", Header = "Name", Width = 120, Frozen = true, Text = i => _named.GetValueOrDefault(i, $"file {i}"),
            SetText = (i, text) => _named[i] = text, CanEdit = i => i != 1, Compare = (a, b) => a - b },
        new() { Id = "size", Header = "Size", Width = 100, Text = i => $"{i} KB" },
        new() { Id = "kind", Header = "Kind", Width = 300, Text = _ => "Text" },
    ], MarkDirty);

    public void TurnSize()
    {
        foreach (var table in (TableView<int>[])[_short, _long]) table.SetVisible("size", !table.VisibleColumns.Any(c => c.Id == "size"));
    }

    public override Element Build() => Flex.Column(gap: 8).Children(
        _short.List([.. Enumerable.Range(0, 40)]).SelectedIndex(1).AccessibleName("Files").Height(100),
        _long.List([.. Enumerable.Range(0, 5_000)]).SelectedIndex(1).AccessibleName("Many files").Height(100));
}
