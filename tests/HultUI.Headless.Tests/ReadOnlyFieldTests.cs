using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// <c>.ReadOnly()</c> on every field (<see cref="TextInputElement.ReadOnly"/> and the like): the value can
/// be read, focused, selected and copied, and nothing the user does changes it. Only a text area and the rich
/// text editor had it.
/// </summary>
public class ReadOnlyFieldTests
{
    private static HeadlessSession Mount(Element field, HeadlessOptions? options = null)
    {
        var session = HeadlessSession.Create(500, 300, options: options);
        session.Window.SetRoot(Flex.Column(gap: 8).Padding(8).AlignItems(AlignItems.FlexStart).Children(field, Button.New("Next")));
        session.PumpFrame();
        return session;
    }

    private static AccessibilityNode NodeOf(HeadlessSession session, Element element) =>
        session.Window.Find(n => n.ElementId == element.Id)?.Node ?? throw new InvalidOperationException("no node");

    // ── Text ─────────────────────────────────────────────────────────────

    /// <summary>A text field and an area, the same edits against both.</summary>
    private sealed class Field(Element element)
    {
        public Element Element { get; } = element;
        public string Text => Element is TextAreaElement a ? a.Text : ((TextInputElement)Element).Text;
        public bool ReadOnly { set { if (Element is TextAreaElement a) a.ReadOnly = value; else ((TextInputElement)Element).ReadOnly = value; } }
        public bool CanUndo => Element is TextAreaElement a ? a.CanUndo : ((TextInputElement)Element).CanUndo;
        public void Undo() { if (Element is TextAreaElement a) a.Undo(); else ((TextInputElement)Element).Undo(); }
    }

    private static Field Make(bool area, Action<string> changed) => new(area
        ? TextArea.New("one two").Width(200f).Height(80f).OnTextChanged(changed)
        : TextInput.New("one two").Width(200f).OnTextChanged(changed));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NothingTheUserDoes_ChangesAReadOnlyText(bool area)
    {
        var told = new List<string>();
        var field = Make(area, told.Add);
        using var session = Mount(field.Element);
        var router = (AccessibilityActionRouter)session.Window.InstallActionRouter();
        session.Window.Clipboard.Text = "pasted";
        field.Element.Focus();
        session.Window.TypeText("!");
        Assert.True(field.CanUndo);
        string text = field.Text;
        Assert.NotEqual("one two", text);
        told.Clear();

        field.ReadOnly = true;
        session.PumpFrame();
        void Unchanged(string by)
        {
            session.PumpFrame();
            Assert.True(field.Text == text && told.Count == 0, $"{by}: \"{field.Text}\"");
        }

        session.Window.TypeText("x");
        Unchanged("typing");
        foreach (var key in (KeyCode[])[KeyCode.Backspace, KeyCode.Delete, KeyCode.Enter])
        {
            session.Window.PressKey(key);
            Unchanged($"{key}");
        }
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        foreach (var key in (KeyCode[])[KeyCode.X, KeyCode.V, KeyCode.Z, KeyCode.Y])
        {
            session.Window.PressKey(key, KeyModifiers.Ctrl);
            Unchanged($"Ctrl+{key}");
        }
        session.Window.Compose("にほ");
        session.PumpFrame();
        session.Window.Compose("");
        session.Window.CommitText("日本");
        Unchanged("an input method");
        ((IInputMethodText)field.Element).ApplyInputMethodEdit(0, 3, "no", 2, 2);
        Unchanged("a phone's keyboard");
        if (field.Element is TextInputElement input) input.InsertText("x");
        Unchanged("InsertText");
        field.Undo();
        Unchanged("undo");
        router.SetValue(field.Element.Id, "a reader's");
        Unchanged("a reader");
        Assert.False(field.CanUndo);

        // Copying and moving about still work, and its history is there when it takes edits again.
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.Window.PressKey(KeyCode.C, KeyModifiers.Ctrl);
        Assert.Equal(text, session.Window.Clipboard.Text);
        field.ReadOnly = false;
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("one two", field.Text);
        field.ReadOnly = true;
        if (field.Element is TextAreaElement a) a.Text = "from code"; else ((TextInputElement)field.Element).Text = "from code";
        Assert.Equal("from code", field.Text);
    }

    [Fact]
    public void AReadOnlyField_ArmsNoKeyboard_KeepsItsCaret_AndLeavesTheEditingKeysToTheApp()
    {
        var field = TextInput.New("abc").Width(200f);
        using var session = Mount(field, HeadlessOptions.DeterministicRecording());
        field.CursorColor = new Color(1, 2, 3);
        var keys = new List<KeyCode>();
        field.Parent!.On<KeyDownEvent>(e => { if (!e.Handled) keys.Add(e.Key); });
        bool Caret()
        {
            session.Window.RenderLog.Clear();
            field.MarkPaintDirty();
            session.PumpFrame();
            return session.Window.RenderLog.ToString().Contains("#010203");
        }
        field.Focus();
        session.PumpFrame();
        Assert.True(session.Window.TextInputHost.IsTextInputActive && Caret());

        field.ReadOnly();
        session.PumpFrame();
        Assert.True(field.IsFocused);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);
        Assert.True(Caret());   // the arrow keys move it, and it shows the focus
        field.Enabled(false);
        Assert.False(Caret());
        field.Enabled();
        session.Window.PressKey(KeyCode.Delete);
        session.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal([KeyCode.Delete, KeyCode.Z], keys);

        field.ReadOnly(false);
        session.PumpFrame();
        Assert.True(session.Window.TextInputHost.IsTextInputActive && Caret());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComposition_EndsAsTheFieldBecomesReadOnly(bool area)
    {
        var field = Make(area, _ => { });
        using var session = Mount(field.Element);
        field.Element.Focus();
        session.Window.TypeText("!");
        session.Window.Compose("にほ");
        session.PumpFrame();
        int cleared = session.Window.TextInputHost.CompositionClearCount;
        field.ReadOnly = true;
        session.PumpFrame();
        Assert.True(session.Window.TextInputHost.CompositionClearCount > cleared);
        field.ReadOnly = false;
        field.Undo();   // refused while a composition is in the field
        Assert.Equal("one two", field.Text);
    }

    [Fact]
    public void TheMenu_OffersOnlyCopyAndSelectAll()
    {
        var field = TextInput.New("abc").Width(200f).ReadOnly();
        using var session = Mount(field);
        session.Window.RightClick(field);
        session.PumpFrames(2);
        static IEnumerable<AccessibilityNode> Walk(AccessibilityNode n) => n.Children.SelectMany(Walk).Prepend(n);
        Assert.Equal(["Copy", "Select All"], Walk(session.Window.AccessibilityTree)
            .Where(n => n.Role == AccessibilityRole.MenuItem).Select(n => n.Name!.Split(", ")[0]));
    }

    [Fact]
    public void APasswordManager_IsNotOfferedAReadOnlyField_AndCannotFillIt()
    {
        var platform = new Autofill();
        Window.AutofillPlatform = platform;
        try
        {
            var user = TextInput.New("ada").Width(200f).ReadOnly();
            var password = TextInput.New("").Width(200f).Password();
            using var session = Mount(Flex.Column().Children(user, password));
            password.Focus();
            session.PumpFrame();
            var offered = Assert.Single(platform.Form);
            password.ReadOnly = true;
            session.Window.Window.ApplyAutofill([(offered.Id, "secret")]);
            Assert.Equal("", password.Text);
        }
        finally { Window.AutofillPlatform = null; }
    }

    private sealed class Autofill : IAutofillPlatform
    {
        public IReadOnlyList<AutofillField> Form = [];
        public void Entered(Window window, IReadOnlyList<AutofillField> form, int focused) => Form = form;
        public void Exited(Window window, int id) { }
        public void ValueChanged(Window window, int id, string value) { }
        public void Moved(Window window, AutofillField field) { }
        public void Gone(Window window) { }
    }

    // ── The other fields ─────────────────────────────────────────────────

    [Fact]
    public void AReadOnlyComboBox_OpensNoList()
    {
        var combo = ComboBox.New("ab").Width(200f).History(["abc", "abd"]);
        using var session = Mount(combo);
        combo.Focus();
        Assert.True(combo.OpenHistory());
        session.PumpFrame();
        Assert.True(combo.IsOpen);

        combo.ReadOnly = true;
        session.PumpFrame();
        Assert.False(combo.IsOpen);
        session.Window.PressKey(KeyCode.Down, KeyModifiers.Alt);
        session.Window.PressKey(KeyCode.F4);
        Assert.False(combo.OpenHistory());
        var box = combo.Layout.AbsoluteBorderBox;
        session.Window.Click(box.Right - 6, box.Y + box.Height / 2);   // its chevron
        session.PumpFrame();
        Assert.False(combo.IsOpen);
        Assert.Equal("ab", combo.Text);
    }

    [Fact]
    public void AReadOnlyNumber_IsSteppedByNothing_AndLeavesTheWheelToThePage()
    {
        var told = new List<double>();
        var count = NumericUpDown.New(5).OnValueChanged(told.Add);
        var page = ScrollView.New().Width(300f).Height(100f)
            .Children(Flex.Column().AlignItems(AlignItems.FlexStart).Children(count, Box.New().Height(600f).FlexShrink(0)));
        using var session = Mount(page);
        var router = (AccessibilityActionRouter)session.Window.InstallActionRouter();
        count.ReadOnly();
        count.Focus();
        session.PumpFrame();
        Assert.True(count.IsFocused);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);

        foreach (var key in (KeyCode[])[KeyCode.Up, KeyCode.Down, KeyCode.PageUp, KeyCode.Home, KeyCode.End])
            session.Window.PressKey(key);
        session.Window.TypeText("7");
        session.Window.PressKey(KeyCode.Enter);
        router.SetRangeValue(count.Id, 9);
        session.PumpFrame();
        Assert.True(page.ScrollOffsetY > 0, "End was kept from the page");
        page.ScrollOffsetY = 0;
        session.PumpFrame();
        var box = count.Layout.AbsoluteBorderBox;
        session.Window.Click(box.Right - 5, box.Y + 5);
        session.Window.Click(box.Right - 5, box.Bottom - 5);
        session.PumpFrame();
        page.ScrollOffsetY = 0;
        session.PumpFrame();
        session.Window.Wheel(box.X + 5, box.Y + 5, 0, -1);
        session.PumpFrame();
        Assert.Equal(5, count.Value);
        Assert.Empty(told);
        Assert.True(page.ScrollOffsetY > 0, "the wheel was kept from the page");
        Assert.True(NodeOf(session, count).Range!.Value.IsReadOnly);

        page.ScrollOffsetY = 0;
        count.ReadOnly(false);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Up);
        Assert.Equal(6, count.Value);
    }

    [Fact]
    public void WhatWasBeingTypedInANumber_IsDroppedAsItBecomesReadOnly()
    {
        var count = NumericUpDown.New(5);
        using var session = Mount(count);
        count.Focus();
        session.Window.TypeText("42");
        Assert.Equal((true, "42"), (count.IsEditing, count.DisplayText));
        count.ReadOnly = true;
        session.PumpFrame();
        Assert.Equal((false, "5"), (count.IsEditing, count.DisplayText));
        session.Window.PressKey(KeyCode.Tab);
        Assert.Equal(5, count.Value);
    }

    [Theory]
    [InlineData("number")]
    [InlineData("date")]
    [InlineData("typed date")]
    [InlineData("time")]
    public void TheEditingKeys_OfAReadOnlyField_GoOnToTheApp(string kind)
    {
        var field = kind == "typed date" ? DatePicker.New(new DateOnly(2026, 12, 23)) : Make(kind);
        if (field is DatePickerElement date) date.AllowTyping = kind == "typed date";
        var heard = new List<KeyCode>();
        var page = Box.New().Children(field);
        page.On<KeyDownEvent>(e => heard.Add(e.Key));
        using var session = Mount(page);
        field.Focus();
        session.Window.PressKey(KeyCode.Backspace);
        Assert.Empty(heard);

        SetReadOnly(field, true);
        KeyCode[] keys = [KeyCode.Backspace, KeyCode.Up, KeyCode.Down];
        foreach (var key in keys) session.Window.PressKey(key);
        Assert.Equal(keys, heard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadOnlyDate_CannotBePickedTypedOrCleared(bool typed)
    {
        var day = new DateOnly(2026, 12, 23);
        var told = new List<DateOnly?>();
        var due = DatePicker.New(day);
        due.OnValueChanged = told.Add;
        due.AllowTyping = typed;
        due.AllowClear = true;
        using var session = Mount(due);
        due.Focus();
        due.OpenPopup();
        session.PumpFrame();
        Assert.True(due.IsOpen);

        due.ReadOnly = true;
        session.PumpFrame();
        Assert.False(due.IsOpen);
        Assert.Empty(session.Window.OverlayContents);
        due.OpenPopup();
        Assert.False(due.IsOpen);
        due.Step(1);
        due.TypeDigit(4);
        session.Window.Click(due);
        Assert.False(due.IsOpen);
        var box = due.Layout.AbsoluteBorderBox;
        session.Window.Click(box.Right - 6, box.Y + box.Height / 2);
        foreach (var key in (KeyCode[])[KeyCode.Down, KeyCode.Up, KeyCode.Space, KeyCode.Enter, KeyCode.Delete, KeyCode.Backspace])
            session.Window.PressKey(key);
        session.Window.TypeText("12");
        session.PumpFrame();
        Assert.False(due.IsOpen);
        Assert.Equal(day, due.Value);
        Assert.Empty(told);
        Assert.True(due.IsFocused);
    }

    [Fact]
    public void AReadOnlyTime_CannotBeStepped_TypedOrCleared()
    {
        var at = new TimeOnly(9, 30);
        var told = new List<TimeOnly?>();
        var start = TimePicker.New(at);
        start.OnValueChanged = told.Add;
        start.AllowClear = true;
        using var session = Mount(start);
        start.ReadOnly();
        start.Focus();
        session.PumpFrame();
        Assert.True(start.IsFocused);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);
        foreach (var key in (KeyCode[])[KeyCode.Down, KeyCode.Up, KeyCode.Delete, KeyCode.Backspace])
            session.Window.PressKey(key);
        session.Window.TypeText("12");
        var box = start.Layout.AbsoluteBorderBox;
        session.Window.Wheel(box.X + 5, box.Y + 5, 0, 1);
        start.Step(1);
        start.TypeDigit(4);
        start.Clear();
        session.PumpFrame();
        Assert.Equal(at, start.Value);
        Assert.Empty(told);
    }

    // ── Readers ──────────────────────────────────────────────────────────

    public static TheoryData<string> Fields => ["text", "password", "combo", "area", "number", "date", "time", "colour"];

    private static Element Make(string kind) => kind switch
    {
        "text" => TextInput.New("a").Width(120f),
        "password" => TextInput.New("a").Width(120f).Password(),
        "combo" => ComboBox.New("a").Width(120f),
        "area" => TextArea.New("a").Width(120f).Height(60f),
        "number" => NumericUpDown.New(1),
        "date" => DatePicker.New(new DateOnly(2026, 12, 23)),
        "colour" => ColorPicker.New(Color.Red),
        _ => TimePicker.New(new TimeOnly(9, 30)),
    };

    private static void SetReadOnly(Element field, bool value)
    {
        switch (field)
        {
            case TextInputElement f: f.ReadOnly = value; break;
            case TextAreaElement f: f.ReadOnly = value; break;
            case NumericUpDownElement f: f.ReadOnly = value; break;
            case DatePickerElement f: f.ReadOnly = value; break;
            case TimePickerElement f: f.ReadOnly = value; break;
            case ColorPickerElement f: f.ReadOnly = value; break;
        }
    }

    [Theory]
    [MemberData(nameof(Fields))]
    public void AReader_IsToldAFieldIsReadOnly_AndThatItIsNotAnyMore_WithoutATreeBuild(string kind)
    {
        var field = Make(kind);
        using var session = Mount(field);
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        Assert.False(NodeOf(session, field).IsReadOnly);
        int trees = session.Window.AccessibilityTreesBuilt;
        bridge.ClearDiffs();

        foreach (bool value in (bool[])[true, false])
        {
            SetReadOnly(field, value);
            session.PumpFrame();
            var change = Assert.Single(bridge.Diffs.SelectMany(d => d.PropertyChanged), c => c.PropertyName == AccessibilityProperties.IsReadOnly);
            Assert.Equal((field.Id, value), (change.Node.ElementId, change.Node.IsReadOnly));
            Assert.True(NodeOf(session, field).IsEnabled);
            if (NodeOf(session, field).Text is { } text) Assert.Equal(value, text.IsReadOnly);
            bridge.ClearDiffs();
        }
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
    }
}
