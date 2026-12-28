// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.RichText;
using HultUI.Platform.Accessibility.Linux;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The offsets of AT-SPI's text-changed and text-caret-moved count characters (code points), where a field
/// counts UTF-16 units: after each emoji they were one too high for a client. And what they are counted with
/// is kept while the text is, so a caret move in a long document reads none of it.
/// </summary>
public sealed class AtSpiCharacterSignalTests : IDisposable
{
    public AtSpiCharacterSignalTests() => AccessibilityClients.Force = true;

    public void Dispose() => AccessibilityClients.Force = null;

    private sealed class Active(IAccessibilityBridge inner) : IAccessibilityBridge
    {
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => inner.ApplyChanges(diff, root);
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) => inner.ApplyPatchedProperties(patch, root);
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    private sealed class Signals : IAtSpiSignals
    {
        public readonly List<string> Lines = [];
        public void EmitTextChanged(string path, bool insert, int offset, string text) => Lines.Add($"{(insert ? "insert" : "delete")} {offset} {text}");
        public void EmitTextCaretMoved(string path, int offset) => Lines.Add($"caret {offset}");
        public void EmitTextSelectionChanged(string path) => Lines.Add("selection");
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) { }
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) { }
        public void EmitValueChanged(string path, double value) { }
        public void EmitRoleChange(string path, uint role) { }
        public void EmitStateChanged(string path, string state, bool active) { }
        public void EmitAnnouncement(string path, string text, int politeness) { }
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) { }
        public void EmitCacheRemove(string path) { }
    }

    /// <summary>A field with the focus and its caret at the start, behind an AT-SPI bridge.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(600, 400);
        public readonly Signals Signals = new();
        public readonly Element Field;
        private readonly LinuxAccessibilityBridge _bridge;

        public Rig(string which, string text)
        {
            _bridge = new LinuxAccessibilityBridge(Signals);
            Session.Window.InstallAccessibilityBridge(new Active(_bridge));
            Field = which switch
            {
                "input" => TextInput.New(text).Width(400),
                "area" => TextArea.New(text).Width(400).Height(100),
                _ => RichTextEditor.New(RichDocument.FromPlainText(text)).Width(400).Height(100),
            };
            Session.Window.SetRoot(Flex.Column().Padding(8).Children(Field));
            Session.PumpFrames(2);
            Session.Window.Click(Field);
            Session.PumpFrame();
            Press(KeyCode.Home);
            Signals.Lines.Clear();
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Session.Window.PressKey(key, modifiers);
            Session.PumpFrame();
        }

        public void Type(string text)
        {
            Session.Window.TypeText(text);
            Session.PumpFrame();
        }

        /// <summary>The version of the text the tree has: the last one taken.</summary>
        public AccessibleTextVersion Version => ((IVersionedAccessibleTextSource)Field.AccessibleTextSource!).CurrentVersion;

        public void Dispose()
        {
            Session.Dispose();
            _bridge.Dispose();
        }
    }

    [Theory]
    [InlineData("input")]
    [InlineData("area")]
    [InlineData("editor")]
    public void ACaretMoveAndAnEdit_AfterAnEmoji_AreToldInCharacters(string which)
    {
        using var rig = new Rig(which, "a😀b");
        rig.Press(KeyCode.Right);
        rig.Press(KeyCode.Right);
        rig.Press(KeyCode.Right, KeyModifiers.Shift);
        rig.Press(KeyCode.Right);
        rig.Type("x");
        rig.Type("😁");
        rig.Type("y");
        rig.Press(KeyCode.Backspace);
        rig.Press(KeyCode.Backspace);

        Assert.Equal(
        [
            "caret 1", "caret 2", "caret 3", "selection", "selection",
            "insert 3 x", "caret 4",
            "insert 4 😁", "caret 5",
            "insert 5 y", "caret 6",
            "delete 5 y", "caret 5",
            "delete 4 😁", "caret 4",
        ], rig.Signals.Lines);
    }

    /// <summary>":)" made an emoji: the caret is at 2 before and after in the field, and goes from 2 to 1 for
    /// a client.</summary>
    [Fact]
    public void ACaretThatMovesInCharactersOnly_IsTold()
    {
        using var rig = new Rig("area", ":)");
        rig.Press(KeyCode.End);
        rig.Signals.Lines.Clear();
        var area = (TextAreaElement)rig.Field;
        area.Text = "😀";
        area.CursorPosition = 2;
        rig.Session.PumpFrame();
        Assert.Equal(["delete 0 :)", "insert 0 😀", "caret 1"], rig.Signals.Lines);
    }

    /// <summary>A picture reads as its words, whose emoji counts too.</summary>
    [Fact]
    public void ACaretAfterAPicture_IsToldInCharacters()
    {
        using var rig = new Rig("editor", "x");
        var editor = (RichTextEditorElement)rig.Field;
        editor.State.ReplaceDocument(new RichDocument([RichBlock.Picture(new RichImage("a.png", "🐈 cat")), RichBlock.Paragraph("😀b")]));
        editor.State.Select(RichSelection.Caret(1, 0));
        rig.Session.PumpFrame();
        rig.Signals.Lines.Clear();
        rig.Press(KeyCode.Right);
        rig.Press(KeyCode.Right);
        Assert.Equal(["caret 7", "caret 8"], rig.Signals.Lines);
        Assert.Equal([0, 7], rig.Version.SurrogatePairs);
        Assert.Equal(rig.Version.Text.SurrogatePairs, rig.Version.SurrogatePairs);
    }

    [Theory]
    [InlineData("area")]
    [InlineData("editor")]
    public void ACaretMove_KeepsWhatTheOffsetsAreCountedWith_AndAnEditFindsItAgain(string which)
    {
        using var rig = new Rig(which, "a😀b");
        rig.Press(KeyCode.Right);
        var version = rig.Version;
        var pairs = version.SurrogatePairs;
        Assert.Equal([1], pairs);
        rig.Press(KeyCode.Right);
        Assert.NotSame(version, rig.Version);
        Assert.Same(pairs, rig.Version.SurrogatePairs);
        // The text a reader reads keeps its own from one caret move to the next.
        var read = rig.Version.Text;
        var ofText = read.SurrogatePairs;
        rig.Press(KeyCode.Right);
        Assert.NotSame(read, rig.Version.Text);
        Assert.Same(ofText, rig.Version.Text.SurrogatePairs);

        rig.Press(KeyCode.Home);
        rig.Type("x");
        Assert.Equal([2], rig.Version.SurrogatePairs);
        Assert.Equal([2], rig.Version.Text.SurrogatePairs);
    }
}
