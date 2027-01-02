using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Editing code in a <see cref="TextAreaElement"/> (docs/ELEMENTS.md §16, "Editing code"): Tab and Shift+Tab
/// indent, Backspace takes a step of it, Enter keeps it, and the keyboard still gets out of the area.
/// <para>A text in these has its selection marked: <c>[</c> and <c>]</c> where it starts and ends, <c>|</c>
/// for a caret alone.</para>
/// </summary>
public sealed class TextAreaIndentTests
{
    private sealed class Form : Component
    {
        public string Text = "";
        public Func<TextAreaElement, TextAreaElement> With = a => a.TabIndents().KeepsIndent();
        public int Changes;

        // Controlled, as apps use it: each key goes round by a rebuild that hands the text back.
        public override Element Build() => Flex.Column(gap: 8).Padding(8).Children(
            TextInput.New("before"),
            With(TextArea.New(Text).Width(300).Height(120).AccessibleName("Body"))
                .OnTextChanged(text => { Text = text; Changes++; MarkDirty(); }),
            TextInput.New("after"));
    }

    private sealed class Field : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(width: 400, height: 300);
        public readonly Form Form = new();
        private readonly Element _root;

        public Field(string marked, Func<TextAreaElement, TextAreaElement>? with = null)
        {
            var (text, start, end) = Unmark(marked);
            Form.Text = text;
            if (with is not null) Form.With = with;
            Session.Window.SetRoot(_root = Form.Mount());
            Session.PumpFrame();
            Area.Focus();
            Area.Select(start, end);
            Session.PumpFrame();
        }

        // The mounted one: a rebuild's is only what it is patched from.
        public TextAreaElement Area => Of(_root).OfType<TextAreaElement>().Single();
        public TextInputElement After => Of(_root).OfType<TextInputElement>().Last();
        private static IEnumerable<Element> Of(Element element) => element.Children.SelectMany(Of).Prepend(element);
        public Element? Focused => Session.Window.Window.FocusedElement;

        public Field Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Session.Window.PressKey(key, modifiers);
            Session.PumpFrame();
            return this;
        }

        public Field Type(string text)
        {
            Session.Window.TypeText(text);
            Session.PumpFrame();
            return this;
        }

        public string Marked()
        {
            Assert.Equal(Form.Text, Area.Text);
            int start = Math.Min(Area.SelectionStart, Area.SelectionEnd), end = Math.Max(Area.SelectionStart, Area.SelectionEnd);
            return start == end ? Area.Text.Insert(start, "|") : Area.Text.Insert(end, "]").Insert(start, "[");
        }

        public void Dispose() => Session.Dispose();
    }

    private static IEnumerable<AccessibilityNode> All(AccessibilityNode node) => node.Children.SelectMany(All).Prepend(node);

    private static (string Text, int Start, int End) Unmark(string marked)
    {
        int caret = marked.IndexOf('|');
        if (caret >= 0) return (marked.Remove(caret, 1), caret, caret);
        int start = marked.IndexOf('['), end = marked.IndexOf(']') - 1;
        return (marked.Replace("[", "").Replace("]", ""), start, end);
    }

    // ──── Tab ────

    [Theory]
    // To the next step from the line's start, as a tab goes.
    [InlineData("|abc", "    |abc")]
    [InlineData("ab|c", "ab  |c")]
    [InlineData("    |abc", "        |abc")]
    [InlineData("  |abc", "    |abc")]
    [InlineData("x\n|", "x\n    |")]
    // A part of a line is typed over.
    [InlineData("ab[cd]ef", "ab  |ef")]
    // All of a line's text, and more than one line, are indented.
    [InlineData("    [abc]", "        [abc]")]
    [InlineData("  [abc]\nd", "    [abc]\nd")]
    [InlineData("a[b\nc]d", "    a[b\n    c]d")]
    // A selection from a line's start keeps the indent in it, and one that ends at a line's start leaves that line.
    [InlineData("[abc]", "[    abc]")]
    [InlineData("[a\nb\n]c", "[    a\n    b\n]c")]
    // No white space on a blank line.
    [InlineData("[a\n\nb]", "[    a\n\n    b]")]
    public void Tab_Indents(string before, string after)
    {
        using var field = new Field(before);
        Assert.Equal(after, field.Press(KeyCode.Tab).Marked());
        Assert.Same(field.Area, field.Focused);
        Assert.Equal(1, field.Form.Changes);
    }

    [Theory]
    [InlineData("    ab|c", "ab|c")]
    [InlineData("      |abc", "  |abc")]
    [InlineData("  a|bc", "a|bc")]
    [InlineData("\tab|c", "ab|c")]
    // The caret in the indent stays on its line.
    [InlineData("x\n  |  abc", "x\n|abc")]
    [InlineData("[    a\n  b\nc]", "[  a\nb\nc]")]
    // A line with less than a step loses what it has.
    [InlineData("x\n    y\nz\n    w\n[  a]", "x\n    y\nz\n    w\n[a]")]
    [InlineData("    a[b\n    c]d\n    e", "a[b\nc]d\n    e")]
    [InlineData("    [a\n    ]b", "[a\n]b")]
    [InlineData("    [a\n]    b", "[a\n]    b")]
    public void ShiftTab_TakesAnIndentOut(string before, string after)
    {
        using var field = new Field(before);
        Assert.Equal(after, field.Press(KeyCode.Tab, KeyModifiers.Shift).Marked());
        Assert.Equal(1, field.Form.Changes);
    }

    /// <summary>With no indent to take, it does nothing: it does not leave the field for having been pressed once
    /// more than there were steps.</summary>
    [Fact]
    public void ShiftTab_WithNoIndentLeft_StaysInTheField()
    {
        using var field = new Field("ab|c");
        Assert.Equal("ab|c", field.Press(KeyCode.Tab, KeyModifiers.Shift).Marked());
        Assert.Same(field.Area, field.Focused);
        Assert.Equal(0, field.Form.Changes);
    }

    [Fact]
    public void TheStepIsTheTexts_UntilTheAppSaysOne()
    {
        using (var tabs = new Field("a {\n\tb\n\tc|\n}")) Assert.Equal("a {\n\tb\n\tc\t|\n}", tabs.Press(KeyCode.Tab).Marked());
        using (var two = new Field("a:\n  b:\n    c\n|")) Assert.Equal("a:\n  b:\n    c\n  |", two.Press(KeyCode.Tab).Marked());
        using (var said = new Field("a:\n  b:\n    c\n|", a => a.TabIndents("\t")))
            Assert.Equal("a:\n  b:\n    c\n\t|", said.Press(KeyCode.Tab).Marked());
    }

    [Fact]
    public void AnIndentOfManyLines_IsUndoneInOneStep()
    {
        using var field = new Field("[a\nb\nc]");
        Assert.Equal("[    a\n    b\n    c]", field.Press(KeyCode.Tab).Marked());
        Assert.Equal("[        a\n        b\n        c]", field.Press(KeyCode.Tab).Marked());
        field.Press(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("    a\n    b\n    c", field.Form.Text);
        field.Press(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("a\nb\nc", field.Form.Text);
        field.Press(KeyCode.Y, KeyModifiers.Ctrl);
        Assert.Equal("    a\n    b\n    c", field.Form.Text);
    }

    /// <summary>A limit that would cut the last line's end off for the indents before it stops them.</summary>
    [Fact]
    public void MaxLength_IsNotReachedByCuttingTheText()
    {
        using var field = new Field("[a\nb\nc]", a => a.TabIndents().MaxLength(12));
        Assert.Equal("[a\nb\nc]", field.Press(KeyCode.Tab).Marked());
    }

    [Fact]
    public void ATabHeldWithCtrl_IsNotAnIndent()
    {
        using var field = new Field("|a");
        Assert.Equal("|a", field.Press(KeyCode.Tab, KeyModifiers.Ctrl).Marked());
    }

    // ──── Backspace and Enter ────

    [Theory]
    [InlineData("        |abc", "    |abc")]
    [InlineData("      |abc", "    |abc")]
    [InlineData("    |", "|")]
    // One character where it is not indent, or the indent is a tab.
    [InlineData("    a    |", "    a   |")]
    [InlineData("\t\t|abc", "\t|abc")]
    [InlineData("x\n|abc", "x|abc")]
    public void Backspace_TakesAStepOfTheIndent(string before, string after)
    {
        using var field = new Field(before);
        Assert.Equal(after, field.Press(KeyCode.Backspace).Marked());
    }

    [Theory]
    [InlineData("    abc|", "    abc\n    |")]
    [InlineData("\t  abc|", "\t  abc\n\t  |")]
    [InlineData("abc|", "abc\n|")]
    // What moves down starts at the indent, without the spaces it had before it.
    [InlineData("    a(b, |c)", "    a(b, \n    |c)")]
    [InlineData("    a(b,|  c)", "    a(b,\n    |c)")]
    [InlineData("    a[bc]d", "    a\n    |d")]
    // A line with nothing but its indent is left empty.
    [InlineData("    a\n    |", "    a\n\n    |")]
    // The caret in the indent: the line moves down as it was.
    [InlineData("  |  abc", "\n  |  abc")]
    [InlineData("|    abc", "\n|    abc")]
    public void Enter_KeepsTheIndent(string before, string after)
    {
        using var field = new Field(before);
        Assert.Equal(after, field.Press(KeyCode.Enter).Marked());
    }

    /// <summary>The Enter is undone with its indent, and what was typed after it on its own.</summary>
    [Fact]
    public void AnIndentedLine_IsUndoneWithItsEnter()
    {
        using var field = new Field("    ab|");
        field.Press(KeyCode.Enter).Type("c");
        Assert.Equal("    ab\n    c|", field.Marked());
        while (field.Area.CanUndo) field.Press(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("    ab", field.Form.Text);
    }

    /// <summary>End on an empty last line stays there: it went to the end of the line above, and the Enter after it
    /// opened a line in the middle of the text.</summary>
    [Theory]
    [InlineData("  a\n|", "  a\n|")]
    [InlineData("  a\n|\n", "  a\n|\n")]
    [InlineData("  |a\n", "  a|\n")]
    public void End_StaysOnItsLine(string before, string after)
    {
        using var field = new Field(before);
        Assert.Equal(after, field.Press(KeyCode.End).Marked());
    }

    /// <summary>Each of the two alone, and neither, which is a text area as it was.</summary>
    [Fact]
    public void EachIsAskedForOnItsOwn()
    {
        using (var plain = new Field("    a|b", a => a))
        {
            Assert.Equal("    a\n|b", plain.Press(KeyCode.Enter).Marked());
            Assert.IsType<TextInputElement>(plain.Press(KeyCode.Tab).Focused);
        }
        using (var keeps = new Field("    |", a => a.KeepsIndent()))
        {
            Assert.Equal("   |", keeps.Press(KeyCode.Backspace).Marked());
            Assert.IsType<TextInputElement>(keeps.Press(KeyCode.Tab).Focused);
        }
        using var tabs = new Field("    a|", a => a.TabIndents());
        Assert.Equal("    a\n|", tabs.Press(KeyCode.Enter).Marked());
    }

    // ──── Out of the field ────

    [Fact]
    public void EscapeThenTab_LeavesTheField_EitherWay()
    {
        using var field = new Field("a|");
        Assert.Equal("after", ((TextInputElement)field.Press(KeyCode.Escape).Press(KeyCode.Tab).Focused!).Text);
        field.Area.Focus();
        Assert.Equal("before", ((TextInputElement)field.Press(KeyCode.Escape).Press(KeyCode.Tab, KeyModifiers.Shift).Focused!).Text);
        Assert.Equal("a", field.Form.Text);
    }

    /// <summary>Only the next key: an Escape pressed for something else long ago is not why Tab leaves.</summary>
    [Fact]
    public void AKeyBetweenThem_MakesTabAnIndentAgain()
    {
        using var field = new Field("|a");
        field.Press(KeyCode.Escape).Press(KeyCode.Right);
        Assert.Equal("a   |", field.Press(KeyCode.Tab).Marked());
        field.Press(KeyCode.Escape).Type("b");
        Assert.Equal("a   b   |", field.Press(KeyCode.Tab).Marked());
        field.Press(KeyCode.Escape);
        field.Session.Window.Click(field.Area);
        Assert.Same(field.Area, field.Press(KeyCode.Tab).Focused);
    }

    [Fact]
    public void CtrlM_GivesTabBack_UntilTheFocusHasLeft()
    {
        using var field = new Field("|a");
        var bridge = field.Session.Window.InstallAccessibilityBridge();
        field.Press(KeyCode.M, KeyModifiers.Ctrl);
        Assert.Equal("Tab moves the focus", bridge.Announcements[^1].Text);
        field.Type("b");
        Assert.IsType<TextInputElement>(field.Press(KeyCode.Tab).Focused);
        Assert.Equal("ba", field.Form.Text);

        field.Area.Focus();
        Assert.Equal("b   |a", field.Press(KeyCode.Tab).Marked());

        field.Press(KeyCode.M, KeyModifiers.Ctrl).Press(KeyCode.M, KeyModifiers.Ctrl);
        Assert.Equal("Tab indents", bridge.Announcements[^1].Text);
        Assert.Same(field.Area, field.Press(KeyCode.Tab).Focused);
    }

    [Fact]
    public void TheMenu_HasIt_WithAMark()
    {
        using var field = new Field("|a");
        ContextMenuItem Item() => field.Area.ContextMenuItems!().Single(item => item.Label == "Tab moves the focus");
        Assert.False(Item().IsChecked);
        Assert.Equal("Ctrl+M", Item().Chord!.Value.ToDisplayString());
        Item().Action!();
        Assert.True(Item().IsChecked);
        Assert.IsType<TextInputElement>(field.Press(KeyCode.Tab).Focused);

        using var plain = new Field("|a", a => a);
        Assert.DoesNotContain(plain.Area.ContextMenuItems!(), item => item.Label == "Tab moves the focus");
    }

    /// <summary>A reader says how to get out as the focus arrives, after what the app says of the field.</summary>
    [Fact]
    public void AReader_IsToldTheWayOut()
    {
        string? Said(Func<TextAreaElement, TextAreaElement> with)
        {
            using var field = new Field("a|", with);
            var bridge = field.Session.Window.InstallAccessibilityBridge();
            field.Session.PumpFrame();
            return All(bridge.CurrentTree!).Single(node => node.Name == "Body").Description;
        }

        const string keys = "Tab indents. Ctrl+M, then Tab, leaves the field";
        Assert.Equal(keys, Said(a => a.TabIndents()));
        Assert.Equal("The request's body. " + keys, Said(a => a.TabIndents().AccessibleDescription("The request's body")));
        Assert.Equal("The request's body", Said(a => a.AccessibleDescription("The request's body")));
        Assert.Null(Said(a => a.TabIndents().ReadOnly()));
    }

    /// <summary>A viewer that is not typed in has no use for Tab.</summary>
    [Fact]
    public void AReadOnlyArea_LetsTabGo()
    {
        using var field = new Field("a|", a => a.TabIndents().ReadOnly());
        Assert.IsType<TextInputElement>(field.Press(KeyCode.Tab).Focused);
        Assert.Equal("a", field.Form.Text);
    }

    /// <summary>A host with controls of its own after the last one here (WinForms, Godot) hears that the key was
    /// used, and keeps the focus where it is.</summary>
    [Fact]
    public void AHost_IsToldThatTabWasUsed()
    {
        using var field = new Field("|a", a => a.TabIndents());
        var window = field.Session.Window.Window;
        Assert.True(window.SendInput(new InputEvent.KeyInput(KeyCode.Tab, KeyModifiers.None, true, false)));
        Assert.Equal("    a", field.Area.Text);
        Assert.Same(field.Area, field.Focused);

        field.After.Focus();
        Assert.False(window.SendInput(new InputEvent.KeyInput(KeyCode.Tab, KeyModifiers.None, true, false)));
    }
}
