using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>A <see cref="TableView{T}"/>'s cells edited in place: what starts, writes, refuses and drops an edit,
/// where the keyboard goes, and what becomes of an edit as the rows around it change.</summary>
public sealed class TableViewEditTests
{
    private sealed class Row(string name, string size, string kind = "file")
    {
        public string Name = name, Size = size;
        public readonly string Kind = kind;
        public override string ToString() => $"{Name}:{Size}";
    }

    private sealed record Fixed(int Id, string Name, string Size);

    private class Page<T> : Component
    {
        public TableView<T> Table = null!;
        public IReadOnlyList<T> Rows = [];
        public Action<VirtualListElement<T>>? SetUp;
        public int Selected = 0, Builds;
        public readonly List<string> Heard = [];
        public readonly Ref<VirtualListElement<T>> List = new();

        public void Refresh() => MarkDirty();

        public override Element Build()
        {
            Builds++;
            var list = Table.List(Rows).SelectedIndex(Selected).Width(500).Height(200);
            list.IsFocusable = true;
            list.WithRef(List);
            list.On<KeyDownEvent>(e => Heard.Add(e.Key.ToString()));
            list.On<TextInputEvent>(e => Heard.Add("text " + e.Text));
            list.On<ClickEvent>(_ => Heard.Add("click"));
            list.On<DoubleClickEvent>(_ => Heard.Add("double"));
            SetUp?.Invoke(list);
            return Flex.Column(gap: 4).AlignItems(AlignItems.FlexStart).Children(list,
                Button.New("Elsewhere").AutomationId("elsewhere"));
        }
    }

    private sealed class Fixture<T> : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(600, 400);
        public readonly Page<T> Page;
        public readonly ComponentHost Host;
        public HeadlessWindow Window => Session.Window;
        public TableView<T> Table => Page.Table;

        public Fixture(IEnumerable<TableColumn<T>> columns, IReadOnlyList<T> rows, Action<Page<T>>? setUp = null)
        {
            Page = new() { Rows = rows };
            Page.Table = new(columns, Page.Refresh);
            setUp?.Invoke(Page);
            Host = Page.Mount();
            Window.SetRoot(Host);
            Session.PumpFrames(2);
        }

        public Element? Focused => Window.Window.FocusedElement;
        public TextInputElement? Field => Focused as TextInputElement;
        public string? Editing => Table.Editing is { } edit ? $"{edit.Column.Id} of {edit.Item}" : null;

        public TableView<T>.RowElement RowAt(int index) => LayoutProbe.Descendants<TableView<T>.RowElement>(Host)
            .Where(r => r is not TableView<T>.HeaderElement).OrderBy(r => r.WindowBorderBox.Y).ElementAt(index);

        public Point Cell(int row, int place)
        {
            var box = RowAt(row).Children[place].WindowBorderBox;
            return new Point(box.X + 20, box.Y + box.Height / 2);
        }

        public void DoubleClick(int row, int place)
        {
            var at = Cell(row, place);
            Window.Click(at.X, at.Y);
            Session.PumpFrame();
            Window.Click(at.X, at.Y);
            Session.PumpFrames(2);
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Session.PumpFrames(2);
        }

        public void Type(string text)
        {
            Window.TypeText(text);
            Session.PumpFrame();
        }

        public void ClickElsewhere()
        {
            var box = Window.FindByAutomationId("elsewhere")!.Element.WindowBorderBox;
            Window.Click(box.X + 5, box.Y + 5);
            Session.PumpFrames(2);
        }

        public IEnumerable<string> Tips => Window.OverlayContents.OfType<TooltipElement>()
            .Select(t => LayoutProbe.Descendants<TextElement>(t).Single().Content);

        public void Dispose() => Session.Dispose();
    }

    private static TableColumn<Row>[] Columns(Func<Row, string, string?>? validate = null) =>
    [
        new() { Id = "kind", Header = "Kind", Width = 80, Text = r => r.Kind },
        new() { Id = "name", Header = "Name", Width = 150, Text = r => r.Name, SetText = (r, t) => r.Name = t, Compare = (a, b) => string.CompareOrdinal(a.Name, b.Name) },
        new()
        {
            Id = "size", Header = "Size", Width = 100, Align = ColumnAlign.End, Text = r => r.Size + " KB", EditText = r => r.Size,
            SetText = (r, t) => r.Size = t, Validate = validate ?? ((_, t) => int.TryParse(t, out var n) && n >= 0 ? null : "Enter a number."),
            CanEdit = r => r.Kind != "folder",
        },
    ];

    private static List<Row> Three() => [new("one", "1"), new("two", "2", "folder"), new("three", "3")];
    private static Fixture<Row> Open(List<Row>? rows = null, Action<Page<Row>>? setUp = null) => new(Columns(), rows ?? Three(), setUp);

    // ── Starting ──

    [Fact]
    public void ADoubleClick_EditsTheCell_WithAllOfItsTextSelected()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        Assert.Equal("name of one:1", f.Editing);
        Assert.Equal(("one", "one"), (f.Field!.Text, f.Field.SelectedText));
        // The row heard the clicks that selected it, and not the double click, which opens it in many an app.
        Assert.DoesNotContain("double", f.Page.Heard);
    }

    [Fact]
    public void AFingersDoubleTap_EditsTheCell()
    {
        using var f = Open();
        var at = f.Cell(0, 1);
        f.Window.Tap(at.X, at.Y);
        f.Session.PumpFrame();
        f.Window.Tap(at.X, at.Y);
        f.Session.PumpFrames(2);
        Assert.Equal(("name of one:1", "one"), (f.Editing, f.Field?.Text));
    }

    [Fact]
    public void ACellThatCannotBeEdited_LeavesTheDoubleClickToTheRow()
    {
        using var f = Open();
        f.DoubleClick(0, 0);   // a column without SetText
        f.DoubleClick(1, 2);   // a row its column leaves out
        Assert.Null(f.Table.Editing);
        Assert.Equal(2, f.Page.Heard.Count(h => h == "double"));
        Assert.False(f.Table.BeginEdit(f.Page.Rows[1], "size"));
        Assert.False(f.Table.BeginEdit(f.Page.Rows[0], "kind"));
        Assert.False(f.Table.BeginEdit(f.Page.Rows[0], "nothing"));
    }

    [Fact]
    public void F2_EditsTheSelectedRow_InTheColumnEditedLast()
    {
        using var f = Open(setUp: p => p.Selected = 2);
        f.Page.List.Current!.Focus();
        f.Press(KeyCode.F2);
        Assert.Equal("name of three:3", f.Editing);
        f.Press(KeyCode.Escape);
        f.DoubleClick(0, 2);
        f.Press(KeyCode.Escape);
        f.Press(KeyCode.F2);
        Assert.Equal("size of three:3", f.Editing);
        f.Press(KeyCode.Escape);
        f.Page.Selected = 1;   // the folder has no size to edit
        f.Page.Refresh();
        f.Session.PumpFrame();
        f.Press(KeyCode.F2);
        Assert.Equal("name of two:2", f.Editing);
    }

    [Fact]
    public void AClick_StartsIt_WhereTheTableSaysSo_AndTheRowHearsIt()
    {
        using var f = Open(setUp: p => p.Table.EditTrigger = TableEditTrigger.Click);
        var at = f.Cell(2, 2);
        f.Window.Click(at.X, at.Y);
        f.Session.PumpFrames(2);
        Assert.Equal("size of three:3", f.Editing);
        Assert.Contains("click", f.Page.Heard);
    }

    [Fact]
    public void WithNoTrigger_OnlyTheAppStartsIt()
    {
        using var f = Open(setUp: p => p.Table.EditTrigger = TableEditTrigger.None);
        f.DoubleClick(0, 1);
        f.Press(KeyCode.F2);
        Assert.Null(f.Table.Editing);
        Assert.Contains("F2", f.Page.Heard);
        Assert.True(f.Table.BeginEdit(f.Page.Rows[0], "name"));
        f.Session.PumpFrames(2);
        Assert.Equal("one", f.Field!.Text);
    }

    [Fact]
    public void TheEditor_StartsWithEditText()
    {
        using var f = Open();
        f.DoubleClick(0, 2);
        Assert.Equal("1", f.Field!.Text);
    }

    /// <summary>An app that has its page built again by what it writes.</summary>
    [Fact]
    public void WhatIsWritten_MayBuildTheTable()
    {
        Page<Row> page = null!;
        TableColumn<Row>[] columns =
        [
            new() { Id = "name", Header = "Name", Width = 150, Text = r => r.Name, SetText = (r, t) => { r.Name = t; page.Refresh(); } },
            new() { Id = "size", Header = "Size", Width = 100, Text = r => r.Size, SetText = (r, t) => { r.Size = t; page.Refresh(); } },
        ];
        using var f = new Fixture<Row>(columns, Three(), p => page = p);
        f.DoubleClick(0, 0);
        f.Type("first");
        f.Press(KeyCode.Tab);
        Assert.Equal(("first", "size of first:1"), (f.Page.Rows[0].Name, f.Editing));
        f.Type("10");
        f.Press(KeyCode.Enter);
        Assert.Equal(("10", null), (f.Page.Rows[0].Size, f.Editing));
        Assert.Same(f.Page.List.Current, f.Focused);
    }

    private readonly record struct Point3(int Id, string Name, int Z);

    /// <summary>Rows that are structs, which the app puts back into its list changed.</summary>
    [Fact]
    public void ARowMayBeAStruct()
    {
        List<Point3> rows = [new(1, "a", 1), new(2, "b", 2), new(3, "c", 3)];
        int At(Point3 p) => rows.FindIndex(r => r.Id == p.Id);
        TableColumn<Point3>[] columns =
        [
            new() { Id = "name", Header = "Name", Width = 150, Text = p => p.Name, SetText = (p, t) => rows[At(p)] = p with { Name = t } },
            new() { Id = "z", Header = "Z", Width = 100, Text = p => $"{p.Z}", SetText = (p, t) => rows[At(p)] = rows[At(p)] with { Z = int.Parse(t) } },
        ];
        using var f = new Fixture<Point3>(columns, rows);
        f.DoubleClick(1, 0);
        f.Type("bee");
        f.Press(KeyCode.Tab);
        f.Type("20");
        f.Press(KeyCode.Tab);
        Assert.Equal(new Point3(2, "bee", 20), rows[1]);
        Assert.Equal(("name", 3), (f.Table.Editing!.Column.Id, f.Table.Editing.Item.Id));
    }

    /// <summary>A row the app adds and has the user name.</summary>
    [Fact]
    public void ARowAddedJustNow_IsBroughtIntoView_AndEdited()
    {
        var rows = Enumerable.Range(0, 100).Select(i => new Row("r" + i, "1")).ToList();
        using var f = Open(rows);
        rows.Add(new("new", "1"));
        f.Page.Refresh();
        Assert.True(f.Table.BeginEdit(rows[^1]));
        f.Session.PumpFrames(3);
        Assert.Equal("new", f.Field!.Text);
        Assert.InRange(f.Field.WindowBorderBox.Bottom, 30, 201);
    }

    /// <summary>Numbers stay at the cell's end, and words in its middle, as they are edited: where the cell
    /// drew them.</summary>
    [Fact]
    public void TheText_StaysWhereTheCellHadIt()
    {
        (float Before, float After) Room(ColumnAlign align)
        {
            TableColumn<Row>[] columns =
                [new() { Id = "name", Header = "Name", Width = 200, Align = align, Text = r => r.Name, SetText = (r, t) => r.Name = t }];
            using var f = new Fixture<Row>(columns, Three());
            f.DoubleClick(0, 0);
            var cell = f.RowAt(0).Children[0].WindowBorderBox;
            return (f.Field!.CaretBoxAt(0).X - cell.X, cell.Right - f.Field.CaretBoxAt(3).Right);
        }
        var start = Room(ColumnAlign.Start);
        var center = Room(ColumnAlign.Center);
        var end = Room(ColumnAlign.End);
        Assert.InRange(start.Before, 4f, 12f);
        Assert.True(start.After > 100f);
        Assert.Equal(center.Before, center.After, 1f);
        Assert.Equal((start.After, start.Before), (end.Before, end.After));
    }

    /// <summary>Round the editor, which would paint over it: a field with a fill of its own for the focus did.</summary>
    [Fact]
    public void TheRing_IsClearOfTheEditor()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        var cell = f.RowAt(0).Children[1].WindowBorderBox;
        var field = f.Field!.WindowBorderBox;
        const float ring = TableView<Row>.EditCellElement.RingWidth;
        Assert.Equal(new Rect(cell.X + ring, cell.Y + ring, cell.Width - 2 * ring, cell.Height - 2 * ring), field);
    }

    // ── A screen reader ──

    /// <summary>A reader at a cell hears that it can be edited, by an action on it, and begins it with that.</summary>
    [Fact]
    public void AReader_BeginsIt_AtACell_AndIsInANamedField()
    {
        using var f = Open();
        var reader = f.Window.InstallActionRouter();
        IAccessibleItemSource rows = f.Page.List.Current!;
        bool[] Editable(int row) => [.. Enumerable.Range(0, 3).Select(c => rows.CellIsEditable(row, c))];
        Assert.Equal([false, true, true], Editable(0));
        Assert.Equal([false, true, false], Editable(1));   // a folder has no size to set
        Assert.Equal([false, false, false], Editable(3));
        Assert.False(rows.CellIsEditable(0, 3));

        reader.EditCell(f.Page.List.Current!.Id, 1, 2);
        f.Session.PumpFrames(2);
        Assert.Null(f.Table.Editing);
        reader.EditCell(f.Page.List.Current!.Id, 2, 1);
        f.Session.PumpFrames(2);
        Assert.Equal("name of three:3", f.Editing);

        static IEnumerable<AccessibilityNode> All(AccessibilityNode node) => node.Children.SelectMany(All).Prepend(node);
        var field = All(f.Window.Window.BuildAccessibilityTree()!).Single(n => n.Role == AccessibilityRole.TextInput);
        Assert.Equal(("Name", "three", true), (field.Name, field.Value, field.IsFocused));
        Assert.Equal((AccessibilityRole.Cell, 1), (field.Parent!.Role, field.Parent.Column));
        f.Type("3rd");
        f.Press(KeyCode.Enter);
        Assert.Equal("3rd", f.Page.Rows[2].Name);
    }

    private sealed class Listening : IAccessibilityBridge
    {
        public AccessibilityNode Root = null!;
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => Root = root;
        public void NotifyFocusChanged(AccessibilityNode? focused) { }
    }

    /// <summary>The table made again with other words in the row, before the rows are drawn: the tree a reader has
    /// kept the row without its cells, and the field the keyboard was in was not there.</summary>
    [Fact]
    public void AReader_StillHasTheEditor_WhenTheTableIsBuiltAgain()
    {
        using var f = Open();
        var reader = f.Window.InstallAccessibilityBridge(new Listening());
        f.Session.PumpFrame();
        static IEnumerable<AccessibilityNode> All(AccessibilityNode node) => node.Children.SelectMany(All).Prepend(node);
        string[] Row() => [.. All(reader.Root).Where(n => n.Role is AccessibilityRole.Cell or AccessibilityRole.TextInput)
            .Select(n => $"{n.Role} {n.Name}{(n.IsFocused ? ", focused" : "")}")];

        f.Table.BeginEdit(f.Page.Rows[2], "name");
        f.Session.PumpFrames(2);
        Assert.Equal(["Cell file", "Cell three", "TextInput Name, focused", "Cell 3 KB"], Row());
        f.Table.SetVisible("size", false);
        f.Session.PumpFrame();
        Assert.Equal(["Cell file", "Cell three", "TextInput Name, focused"], Row());
        f.Page.Rows[2].Size = "4";
        f.Table.SetVisible("size", true);
        f.Session.PumpFrame();
        Assert.Equal(["Cell file", "Cell three", "TextInput Name, focused", "Cell 4 KB"], Row());
        f.Press(KeyCode.Escape);
        f.Session.PumpFrame();
        Assert.Empty(Row());
    }

    /// <summary>By the column's own number, which it keeps where it is moved to.</summary>
    [Fact]
    public void AReader_BeginsIt_InTheColumnItWasAt_ThoughThatIsMoved()
    {
        using var f = Open();
        var reader = f.Window.InstallActionRouter();
        reader.EditCell(f.Page.List.Current!.Id, 0, 2);
        f.Table.MoveColumn("size", 0);
        f.Session.PumpFrames(2);
        Assert.Equal("size of one:1", f.Editing);
    }

    [Fact]
    public void WhereOnlyTheAppStartsIt_AReaderIsToldOfNoEdit()
    {
        using var f = Open(setUp: p => p.Table.EditTrigger = TableEditTrigger.None);
        IAccessibleItemSource rows = f.Page.List.Current!;
        Assert.False(rows.CellIsEditable(0, 1));
        f.Window.InstallActionRouter().EditCell(f.Page.List.Current!.Id, 0, 1);
        f.Session.PumpFrames(2);
        Assert.Null(f.Table.Editing);
    }

    // ── Ending ──

    [Fact]
    public void Enter_WritesIt_AndTheListHasTheKeyboardAgain()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Press(KeyCode.Enter);
        Assert.Equal("first", f.Page.Rows[0].Name);
        Assert.Null(f.Table.Editing);
        Assert.Same(f.Page.List.Current, f.Focused);
        Assert.Equal("first", LayoutProbe.Descendants<TextElement>(f.RowAt(0).Children[1]).Single().Content);
        // None of it was the list's.
        Assert.DoesNotContain(f.Page.Heard, h => h is "Enter" or "text first");
    }

    [Fact]
    public void Escape_LeavesItAsItWas()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Press(KeyCode.Escape);
        Assert.Equal("one", f.Page.Rows[0].Name);
        Assert.Null(f.Table.Editing);
        Assert.Same(f.Page.List.Current, f.Focused);
        Assert.DoesNotContain("Escape", f.Page.Heard);
    }

    [Fact]
    public void AClickElsewhere_WritesIt_AndKeepsTheKeyboardThere()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        f.ClickElsewhere();
        Assert.Equal("first", f.Page.Rows[0].Name);
        Assert.Null(f.Table.Editing);
        Assert.Equal("elsewhere", f.Focused!.AutomationId);
    }

    [Fact]
    public void AnUnchangedText_IsNotWritten_NorLookedAt()
    {
        int written = 0;
        var columns = new TableColumn<Row>[]
        {
            new() { Id = "name", Header = "Name", Text = r => r.Name, SetText = (_, _) => written++, Validate = (_, _) => "Never." },
        };
        using var f = new Fixture<Row>(columns, Three());
        f.DoubleClick(0, 0);
        f.Press(KeyCode.Enter);
        Assert.Null(f.Table.Editing);
        Assert.Equal(0, written);
    }

    [Fact]
    public void TheApp_WritesWhatIsInTheEditor_BeforeItSaves()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        Assert.True(f.Table.CommitEdit());
        Assert.Equal("first", f.Page.Rows[0].Name);
        Assert.True(f.Table.CommitEdit());
        f.Session.PumpFrames(2);
        f.Table.CancelEdit();
        Assert.Same(f.Page.List.Current, f.Focused);
    }

    [Fact]
    public void WhenWritingThrows_TheCellStaysOpen_WithItsText()
    {
        var columns = new TableColumn<Row>[]
        {
            new() { Id = "name", Header = "Name", Text = r => r.Name, SetText = (_, _) => throw new InvalidOperationException("disk") },
        };
        using var f = new Fixture<Row>(columns, Three());
        f.DoubleClick(0, 0);
        f.Type("first");
        Assert.Throws<InvalidOperationException>(() => f.Table.CommitEdit());
        f.Session.PumpFrames(2);
        Assert.Equal("first", f.Field!.Text);
        Assert.NotNull(f.Table.Editing);
    }

    // ── From cell to cell ──

    [Fact]
    public void Tab_GoesToTheNextCellThatCanBeEdited_OverTheRows()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Press(KeyCode.Tab);
        Assert.Equal("size of first:1", f.Editing);
        Assert.Equal("1", f.Field!.SelectedText);
        f.Press(KeyCode.Tab);
        Assert.Equal("name of two:2", f.Editing);
        f.Press(KeyCode.Tab);   // a folder's size cannot be
        Assert.Equal("name of three:3", f.Editing);
        f.Press(KeyCode.Tab, KeyModifiers.Shift);
        f.Press(KeyCode.Tab, KeyModifiers.Shift);
        Assert.Equal("size of first:1", f.Editing);
        f.Press(KeyCode.Escape);
        Assert.Same(f.Page.List.Current, f.Focused);
    }

    [Fact]
    public void PastTheLastCell_TabLeavesTheTable()
    {
        using var f = Open();
        f.DoubleClick(2, 2);
        f.Type("33");
        f.Press(KeyCode.Tab);
        Assert.Equal("33", f.Page.Rows[2].Size);
        Assert.Null(f.Table.Editing);
        Assert.Equal("elsewhere", f.Focused!.AutomationId);
    }

    /// <summary>A frame of a heavy app takes longer than a hand from Tab to the next key.</summary>
    [Fact]
    public void TypedAheadOfTheFrame_ItIsTheNextCells()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Window.TypeText("first");
        f.Window.PressKey(KeyCode.Tab);
        f.Window.TypeText("7");
        f.Window.TypeText("8");
        f.Session.PumpFrames(2);
        Assert.Equal(("size of first:1", "78", ""), (f.Editing, f.Field!.Text, f.Field.SelectedText));
        f.Window.PressKey(KeyCode.Tab);
        f.Window.TypeText("second");
        f.Window.PressKey(KeyCode.Enter);
        f.Session.PumpFrames(2);
        Assert.Equal(("first:78", "second:2", null), (f.Page.Rows[0].ToString(), f.Page.Rows[1].ToString(), f.Editing));
        Assert.Same(f.Page.List.Current, f.Focused);
    }

    // ── A text that will not do ──

    [Fact]
    public void ARefusedText_StaysOpen_AndSaysWhatIsWrong_UntilItIsPutRight()
    {
        using var f = Open();
        f.DoubleClick(0, 2);
        f.Type("lots");
        Assert.Empty(f.Tips);   // not before the user is done with it
        f.Press(KeyCode.Enter);
        Assert.Equal(["Enter a number."], f.Tips);
        Assert.Equal(("Enter a number.", "1"), (f.Field!.AccessibleError, f.Page.Rows[0].Size));
        f.Press(KeyCode.Tab);
        Assert.Equal("size of one:1", f.Editing);
        Assert.False(f.Table.BeginEdit(f.Page.Rows[2], "name"));
        f.Session.PumpFrame();
        Assert.Equal("lots", f.Field!.Text);
        f.Field.SelectAll();
        f.Type("12");
        Assert.Empty(f.Tips);
        Assert.Null(f.Field.AccessibleError);
        f.Press(KeyCode.Enter);
        Assert.Equal("12", f.Page.Rows[0].Size);
        Assert.Empty(f.Tips);
    }

    [Fact]
    public void LeftWithARefusedText_ItIsKept_AndAReaderIsTold()
    {
        using var f = Open();
        var bridge = f.Window.InstallAccessibilityBridge();
        f.DoubleClick(0, 2);
        f.Type("lots");
        f.ClickElsewhere();
        Assert.Equal("elsewhere", f.Focused!.AutomationId);
        Assert.Equal(["Enter a number."], f.Tips);
        Assert.Contains(bridge.Announcements, a => a.Text == HultUIStrings.Current.FieldError("Size", "Enter a number."));
        f.Press(KeyCode.Escape);   // of a button's, it closes the tip
        Assert.Equal(("size of one:1", 0), (f.Editing, f.Tips.Count()));
        var at = f.Cell(0, 2);
        f.Window.Click(at.X, at.Y);
        f.Session.PumpFrames(2);
        Assert.Equal("lots", f.Field!.Text);
        f.Press(KeyCode.Enter);
        Assert.Equal(["Enter a number."], f.Tips);
        f.Press(KeyCode.Escape);   // of the cell's, it ends the edit
        Assert.Equal((null, "1"), (f.Editing, f.Page.Rows[0].Size));
        Assert.Empty(f.Tips);
    }

    // ── What the rows do meanwhile ──

    [Fact]
    public void ARebuild_LeavesTheEditorAsItIs()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        var field = f.Field!;
        f.Type("first");
        f.Press(KeyCode.Left, KeyModifiers.Shift);
        for (int i = 0; i < 3; i++)
        {
            f.Page.Refresh();
            f.Session.PumpFrame();
        }
        Assert.Same(field, f.Field);
        Assert.Equal(("first", "t"), (field.Text, field.SelectedText));
    }

    [Fact]
    public void RowsAddedAbove_AndASort_TakeTheEditAlong()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Page.Rows = [new("zero", "0"), .. f.Page.Rows];
        f.Page.Refresh();
        f.Session.PumpFrames(2);
        Assert.Equal("first", f.Field!.Text);
        Assert.Same(f.Field, LayoutProbe.Descendants<TextInputElement>(f.RowAt(1)).Single());
        f.Table.SortBy("name");
        f.Session.PumpFrames(2);
        Assert.Equal("first", f.Field!.Text);
        f.Press(KeyCode.Enter);
        // Written, it goes where the sort has it now.
        Assert.Equal("first", LayoutProbe.Descendants<TextElement>(f.RowAt(0).Children[1]).Single().Content);
        Assert.Equal("first:1", f.Page.Rows[1].ToString());
    }

    [Fact]
    public void WhenTheRowGoes_SoDoesTheEdit_AndTheListHasTheKeyboard()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Page.Rows = [.. f.Page.Rows.Skip(1)];
        f.Page.Refresh();
        f.Session.PumpFrames(3);
        Assert.Null(f.Table.Editing);
        Assert.Same(f.Page.List.Current, f.Focused);
        Assert.DoesNotContain(f.Page.Rows, r => r.Name == "first");
    }

    [Fact]
    public void ScrolledOutOfView_ItIsWritten()
    {
        var rows = Enumerable.Range(0, 100).Select(i => new Row("r" + i, "1")).ToList();
        using var f = Open(rows);
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Page.List.Current!.ScrollOffsetY = 1000;
        f.Session.PumpFrames(3);
        Assert.Equal(("first", null), (rows[0].Name, f.Editing));
        Assert.Same(f.Page.List.Current, f.Focused);
    }

    [Fact]
    public void ScrolledOutOfView_WithARefusedText_ItIsThereOnTheWayBack()
    {
        var rows = Enumerable.Range(0, 100).Select(i => new Row("r" + i, "1")).ToList();
        using var f = Open(rows);
        f.DoubleClick(0, 2);
        f.Type("lots");
        f.Page.List.Current!.ScrollOffsetY = 1000;
        f.Session.PumpFrames(3);
        Assert.Equal("size of r0:1", f.Editing);
        Assert.Empty(f.Tips);
        // F2 on another row: the one that is not done comes first.
        f.Press(KeyCode.F2);
        f.Session.PumpFrames(2);
        Assert.Equal("lots", f.Field!.Text);
        Assert.Equal(["Enter a number."], f.Tips);
        Assert.InRange(f.Field.WindowBorderBox.Y, 20, 180);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherColumnHiddenAndShown_LeavesTheEditorAsItIs(bool frozen)
    {
        var columns = Columns();
        columns[1] = new()
        {
            Id = "name", Header = "Name", Width = 150, Frozen = frozen, Text = r => r.Name, SetText = (r, t) => r.Name = t,
        };
        using var f = new Fixture<Row>(columns[1..], Three());
        f.Table.BeginEdit(f.Page.Rows[1], "name");
        f.Session.PumpFrames(3);
        var field = f.Field;
        Assert.NotNull(field);
        for (int i = 0; i < 4; i++)
        {
            f.Table.SetVisible("size", i % 2 == 1);
            f.Session.PumpFrames(3);
            Assert.Equal("name of two:2", f.Editing);
            Assert.Same(field, f.Focused);
        }
    }

    [Fact]
    public void AColumnHiddenOrMoved_EndsTheEditOrTakesItAlong()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Table.MoveColumn("name", 0);
        f.Session.PumpFrames(2);
        Assert.Equal("first", f.Field!.Text);
        Assert.Same(f.Field, LayoutProbe.Descendants<TextInputElement>(f.RowAt(0).Children[0]).Single());
        f.Table.SetVisible("name", false);
        f.Session.PumpFrames(3);
        Assert.Null(f.Table.Editing);
        Assert.Same(f.Page.List.Current, f.Focused);
    }

    // ── Rows that are replaced ──

    private static Fixture<Fixed> Records(bool inPlace, bool sorted, Func<Fixed, object>? key = null)
    {
        Fixture<Fixed> f = null!;
        void Set(Fixed was, Fixed now)
        {
            var rows = inPlace ? (List<Fixed>)f.Page.Rows : [.. f.Page.Rows];
            rows[rows.FindIndex(r => r.Id == was.Id)] = now;
            f.Page.Rows = rows;
        }
        TableColumn<Fixed>[] columns =
        [
            new() { Id = "name", Header = "Name", Width = 150, Text = r => r.Name, SetText = (r, t) => Set(r, r with { Name = t }), Compare = (a, b) => string.CompareOrdinal(a.Name, b.Name) },
            new() { Id = "size", Header = "Size", Width = 150, Text = r => r.Size, SetText = (r, t) => Set(r, r with { Size = t }) },
        ];
        f = new(columns, new List<Fixed> { new(1, "b", "1"), new(2, "c", "2"), new(3, "d", "3") });
        f.Table.RowKey = key;
        if (sorted) f.Table.SortBy("name");
        f.Session.PumpFrames(2);
        return f;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AcrossARowOfRecords_TabGoesOnInTheNewOne(bool inPlace, bool sorted)
    {
        using var f = Records(inPlace, sorted);
        f.DoubleClick(0, 0);
        f.Type("z");
        f.Press(KeyCode.Tab);
        Assert.Equal("size", f.Table.Editing?.Column.Id);
        f.Type("9");
        f.Press(KeyCode.Enter);
        Assert.Contains(new Fixed(1, "z", "9"), f.Page.Rows);
        Assert.Equal(3, f.Page.Rows.Count);
        Assert.Equal("z", LayoutProbe.Descendants<TextElement>(f.RowAt(sorted ? 2 : 0).Children[0]).Single().Content);
    }

    [Fact]
    public void ARowReadAgain_KeepsTheEdit_ByItsKey()
    {
        using var f = Records(inPlace: false, sorted: false, key: r => r.Id);
        f.DoubleClick(1, 0);
        f.Type("z");
        f.Page.Rows = [new(9, "a", "9"), new(1, "b", "1"), new(2, "c", "22"), new(3, "d", "3")];
        f.Page.Refresh();
        f.Session.PumpFrames(2);
        Assert.Equal("z", f.Field!.Text);
        f.Press(KeyCode.Enter);
        Assert.Contains(new Fixed(2, "z", "22"), f.Page.Rows);
    }

    /// <summary>Without a key another row could be any row: the text must not land in it.</summary>
    [Fact]
    public void ARowReadAgain_WithoutAKey_EndsTheEdit_UnlessItIsTheSame()
    {
        using var f = Records(inPlace: false, sorted: false);
        f.DoubleClick(1, 0);
        f.Type("z");
        f.Page.Rows = [new(1, "b", "1"), new(2, "c", "2"), new(3, "d", "3")];
        f.Page.Refresh();
        f.Session.PumpFrames(2);
        Assert.Equal("z", f.Field!.Text);
        f.Page.Rows = [new(1, "b", "1"), new(4, "x", "4"), new(3, "d", "3")];
        f.Page.Refresh();
        f.Session.PumpFrames(3);
        Assert.Null(f.Table.Editing);
        Assert.DoesNotContain(f.Page.Rows, r => r.Name == "z");
    }

    // ── Rows the list keeps ──

    /// <summary>A list whose rows are made again only when their item or state changes
    /// (<see cref="VirtualListElement{T}.ItemRowTemplate"/>).</summary>
    [Fact]
    public void KeptRows_AreMadeAgainForTheEdit()
    {
        using var f = Open(setUp: p => p.SetUp = list => list.RenderWith((item, _) => p.Table.Row(item)));
        f.DoubleClick(0, 1);
        f.Type("first");
        f.Press(KeyCode.Tab);
        Assert.Equal("size of first:1", f.Editing);
        Assert.Equal("first", LayoutProbe.Descendants<TextElement>(f.RowAt(0).Children[1]).Single().Content);
        f.Press(KeyCode.Enter);
        Assert.Empty(LayoutProbe.Descendants<TextInputElement>(f.Host));
    }

    /// <summary>The table's row inside one of the app's own, without a key.</summary>
    [Fact]
    public void ARowInsideTheAppsOwn_KeepsTheEditor()
    {
        using var f = Open(setUp: p => p.SetUp = list => list.RenderWith(item => Flex.Row().Children(p.Table.Row(item).FlexGrow(1))));
        f.DoubleClick(0, 1);
        var field = f.Field!;
        f.Type("fir");
        f.Page.Refresh();
        f.Session.PumpFrame();
        f.Type("st");
        Assert.Same(field, f.Field);
        f.Press(KeyCode.Enter);
        Assert.Equal("first", f.Page.Rows[0].Name);
    }

    // ── What the app hears ──

    [Fact]
    public void TheAppsShortcuts_StillReachIt_AndTheListsKeysDoNot()
    {
        using var f = Open();
        f.DoubleClick(0, 1);
        f.Page.Heard.Clear();
        foreach (var key in new[] { KeyCode.Delete, KeyCode.Down, KeyCode.A, KeyCode.Space, KeyCode.Home, KeyCode.F2 }) f.Press(key);
        f.Press(KeyCode.C, KeyModifiers.Ctrl);   // the field's
        f.Press(KeyCode.S, KeyModifiers.Ctrl);
        f.Press(KeyCode.F5);
        Assert.Equal(["S", "F5"], f.Page.Heard);
        var at = f.Cell(0, 1);
        f.Window.Click(at.X, at.Y);
        Assert.DoesNotContain("click", f.Page.Heard);
        Assert.NotNull(f.Table.Editing);
    }

    // ── An editor of the app's ──

    private static Element Choice(string[] kinds, TableCellEdit<Row> edit)
    {
        var dropdown = Dropdown.New(kinds, Array.IndexOf(kinds, edit.Text));
        dropdown.OnSelectionChanged = i =>
        {
            edit.Text = kinds[i];
            edit.Commit();
        };
        return dropdown;
    }

    [Fact]
    public void ADropdown_WritesItsChoice_AndStaysOpenWhileItsListIs()
    {
        string[] kinds = ["red", "green", "blue"];
        TableColumn<Row>[] columns =
        [
            new()
            {
                Id = "name", Header = "Colour", Width = 200, Text = r => r.Name, SetText = (r, t) => r.Name = t,
                Editor = edit => Choice(kinds, edit),
            },
        ];
        using var f = new Fixture<Row>(columns, [new("red", "1"), new("blue", "2")]);
        f.DoubleClick(0, 0);
        Assert.IsType<DropdownElement>(f.Focused);
        Assert.Equal("Colour", f.Focused!.AccessibleName);
        f.Press(KeyCode.Enter);   // opens its list
        Assert.NotEmpty(f.Window.OverlayContents);
        Assert.NotNull(f.Table.Editing);
        f.Press(KeyCode.Down);
        f.Press(KeyCode.Enter);
        Assert.Equal(("green", null), (f.Page.Rows[0].Name, f.Editing));
        Assert.Same(f.Page.List.Current, f.Focused);
    }

    [Fact]
    public void TheField_MayBeSetUpByTheApp()
    {
        TableColumn<Row>[] columns =
        [
            new()
            {
                Id = "name", Header = "Name", Width = 200, Text = r => r.Name, SetText = (r, t) => r.Name = t,
                Editor = edit => edit.TextField().MaxLength(4).OnTextChanged(_ => { }),
            },
        ];
        using var f = new Fixture<Row>(columns, Three());
        f.DoubleClick(0, 0);
        f.Type("abcdefgh");
        f.Press(KeyCode.Enter);
        Assert.Equal("abcd", f.Page.Rows[0].Name);
    }
}
