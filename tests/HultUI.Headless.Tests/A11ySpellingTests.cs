// The bridges run anywhere with their signals recorded instead of sent: nothing here reaches a bus or COM.
#pragma warning disable CA1416
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.RichText;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The misspelled words of a field as a screen reader is told them (docs/design/SPELL-CHECK.md §3.7): UI
/// Automation's annotation types, AT-SPI's <c>invalid</c> attribute, and the signal that makes Orca say
/// "misspelled" when one was just typed.
/// </summary>
public sealed class A11ySpellingTests : IDisposable
{
    public A11ySpellingTests() => AccessibilityClients.Force = true;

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
        public void EmitTextChanged(string path, bool insert, int offset, string text) => Lines.Add($"{(insert ? "insert" : "delete")} {text}");
        public void EmitTextCaretMoved(string path, int offset) => Lines.Add($"caret {offset}");
        public void EmitTextAttributesChanged(string path) => Lines.Add("attributes");
        public void EmitTextSelectionChanged(string path) { }
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) { }
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) { }
        public void EmitValueChanged(string path, double value) { }
        public void EmitRoleChange(string path, uint role) { }
        public void EmitStateChanged(string path, string state, bool active) { }
        public void EmitAnnouncement(string path, string text, int politeness) { }
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) { }
        public void EmitCacheRemove(string path) { }
    }

    /// <summary>A field with the focus, behind an AT-SPI bridge, with a checker that knows a few words.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(600, 400);
        public readonly Signals Signals = new();
        public readonly Element Field;
        private readonly LinuxAccessibilityBridge _bridge;

        public Rig(string which, string text) : this(which switch
        {
            "input" => TextInput.New(text).SpellCheck().Width(400),
            "area" => TextArea.New(text).SpellCheck().Width(400).Height(100),
            _ => (Element)RichTextEditor.New(RichDocument.FromPlainText(text)).SpellCheck().Width(400).Height(100),
        }) { }

        public Rig(Element field)
        {
            _bridge = new LinuxAccessibilityBridge(Signals);
            Session.Application.SpellChecker = new WordListSpellChecker("en", "the", "text", "of", "word", "and", "here", "line");
            Session.Window.InstallAccessibilityBridge(new Active(_bridge));
            Field = field;
            Session.Window.SetRoot(Flex.Column().Padding(8).Children(Field));
            Session.PumpFrames(2);
            Field.Focus();
            Session.PumpFrames(3);
            Signals.Lines.Clear();
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Session.Window.PressKey(key, modifiers);
            Session.PumpFrames(3);
        }

        public void Type(string text)
        {
            foreach (var c in text)
            {
                Session.Window.TypeText(c.ToString());
                Session.PumpFrames(2);
            }
        }

        /// <summary>The text as the tree took it last, which is what a bridge's thread gets.</summary>
        public AccessibleText Text
        {
            get
            {
                Session.PumpFrames(3);
                return Field.AccessibleTextSource!.AccessibleText!;
            }
        }

        public string Misspelled => Text is var text && text.Misspelled is { } words
            ? string.Join(' ', words.Select(w => text.Text.Substring(w.Start, w.Length))) : "(not checked)";

        public void Dispose()
        {
            Session.Dispose();
            _bridge.Dispose();
        }
    }

    [Theory, InlineData("input"), InlineData("area"), InlineData("editor")]
    public void TheText_SaysWhichWordsAreMisspelled(string which)
    {
        using var rig = new Rig(which, "the wrod of teh text");
        Assert.Equal("wrod teh", rig.Misspelled);
        var text = rig.Text;
        var runs = new List<string>();
        for (int at = 0; at < text.Length;)
        {
            var run = text.RunAt(at);
            Assert.Equal(at, run.Start);
            Assert.Equal(run, text.RunAt(run.End - 1));
            runs.Add((run.Misspelled ? "!" : "") + text.Text[at..run.End]);
            at = run.End;
        }
        Assert.Equal(["the ", "!wrod", " of ", "!teh", " text"], runs);
        Assert.False(text.RunAt(text.Length).Misspelled);
    }

    [Fact]
    public void AFieldThatDoesNotCheck_SaysNothingOfIt()
    {
        using var off = new Rig(TextArea.New("teh text").Width(300).Height(80));
        Assert.Equal("(not checked)", off.Misspelled);
        Assert.False(off.Text.HasRuns);
        using var masked = new Rig(TextInput.New("teh text").SpellCheck().Password().Width(300));
        Assert.Equal("", masked.Misspelled);
        using var viewer = new Rig(RichTextEditor.New(RichDocument.FromPlainText("teh text")).SpellCheck().ReadOnly().Width(300).Height(80));
        Assert.Equal("", viewer.Misspelled);
    }

    [Fact]
    public void InARichText_TheWordsAreWhereTheReaderHasThem_AfterAPictureAndItsWords()
    {
        using var rig = new Rig(RichTextEditor.New(new RichDocument(
        [
            RichBlock.Heading(1, "teh text"),
            RichBlock.Picture(new RichImage("a.png", "A linee of picturs")),
            RichBlock.Of(BlockKind.CodeBlock, "teh code"),
            RichBlock.Paragraph("the wrod", new RichSpan(4, 2, new RichMarks(InlineStyle.Bold))),
        ])).SpellCheck().Width(400).Height(300));
        Assert.Equal("teh wrod", rig.Misspelled);
        var text = rig.Text;
        // A run ends where either changes: the look, or the spelling.
        int wrod = text.Text.IndexOf("wrod", StringComparison.Ordinal);
        Assert.Equal((wrod, wrod + 2), (text.RunAt(wrod).Start, text.RunAt(wrod).End));
        Assert.Equal((wrod + 2, wrod + 4), (text.RunAt(wrod + 2).Start, text.RunAt(wrod + 2).End));
        Assert.True(text.RunAt(wrod).Misspelled && text.RunAt(wrod + 2).Misspelled);
        // A heading is still one of its own, though its first word is misspelled.
        Assert.True(text.RunAt(0).Apart);
        Assert.False(text.RunAt(4).Apart);
    }

    /// <summary>A reader reads ahead of what shows. In a text too long to look through at every key, it is told of
    /// the line it is on.</summary>
    [Theory, InlineData("area"), InlineData("editor")]
    public void AllOfTheText_IsTold_NotOnlyWhatShows(string which)
    {
        var lines = string.Join('\n', Enumerable.Repeat("the text of the word", 100));
        using (var rig = new Rig(which, lines + "\nteh")) Assert.Equal("teh", rig.Misspelled);
        using (var rig = new Rig(which, "wrod\n" + string.Concat(Enumerable.Repeat(lines + "\n", 11)) + "teh"))
        {
            rig.Press(KeyCode.Home, KeyModifiers.Ctrl);
            Assert.Equal("wrod", rig.Misspelled);
            rig.Press(KeyCode.End, KeyModifiers.Ctrl);
            Assert.Equal("teh", rig.Misspelled);
        }
    }

    // ── UI Automation ──

    [Theory, InlineData("input"), InlineData("editor")]
    public void UIA_AMisspelledWord_HasTheSpellingErrorAnnotation(string which)
    {
        using var rig = new Rig(which, "the wrod of teh text");
        var text = rig.Text;
        const int annotations = UiaInterop.UIA_AnnotationTypesAttributeId;
        (object? Value, bool Mixed) Over(int start, int end) => UiaTextFormat.ValueOver(text, start, end, annotations);
        Assert.Equal([UiaInterop.AnnotationType_SpellingError], (int[])Over(4, 8).Value!);
        Assert.Equal([UiaInterop.AnnotationType_SpellingError], (int[])Over(6, 6).Value!);   // the caret's
        Assert.Empty((int[])Over(0, 4).Value!);
        Assert.Equal((null, true), Over(0, 8));

        string? Find(object value, bool backward = false, int start = 0) =>
            UiaTextFormat.Find(text, start, text.Length, annotations, value, backward) is { } f ? text.Text[f.Start..f.End] : null;
        Assert.Equal("wrod", Find(UiaInterop.AnnotationType_SpellingError));
        Assert.Equal("teh", Find(new[] { UiaInterop.AnnotationType_SpellingError }, start: 8));
        Assert.Equal("teh", Find(UiaInterop.AnnotationType_SpellingError, backward: true));
        Assert.Null(Find(60002));
    }

    [Fact]
    public void UIA_TextThatIsNotChecked_DoesNotTellAnnotations()
    {
        using var plain = new Rig(TextArea.New("teh text").Width(300).Height(80));
        Assert.Equal((null, false), UiaTextFormat.ValueOver(plain.Text, 0, 3, UiaInterop.UIA_AnnotationTypesAttributeId));
        using var rich = new Rig(RichTextEditor.New(RichDocument.FromPlainText("teh text")).Width(300).Height(80));
        Assert.Equal((null, false), UiaTextFormat.ValueOver(rich.Text, 0, 3, UiaInterop.UIA_AnnotationTypesAttributeId));
    }

    // ── AT-SPI ──

    [Theory, InlineData("area"), InlineData("editor")]
    public void AtSpi_AMisspelledWord_IsInvalid_ByItsCharacters(string which)
    {
        using var rig = new Rig(which, "😀 wrod text");
        var text = rig.Text;
        var (attributes, start, end) = AtSpiText.GetAttributeRun(text, 3, includeDefaults: false);
        Assert.Equal([("invalid", "spelling")], attributes);
        Assert.Equal((2, 6), (start, end));
        Assert.Equal("spelling", AtSpiText.GetAttributeValue(text, 2, "invalid"));
        Assert.Null(AtSpiText.GetAttributeValue(text, 6, "invalid"));
    }

    [Theory, InlineData("input"), InlineData("area"), InlineData("editor")]
    public void AtSpi_AMisspelledWordJustTyped_IsToldOnce_AfterTheCaretsMove(string which)
    {
        using var rig = new Rig(which, "");
        rig.Type("wrod");
        Assert.DoesNotContain("attributes", rig.Signals.Lines);
        rig.Signals.Lines.Clear();
        rig.Type(" ");
        Assert.Equal(["insert  ", "caret 5", "attributes"], rig.Signals.Lines);
        rig.Signals.Lines.Clear();
        rig.Type("the ");
        Assert.DoesNotContain("attributes", rig.Signals.Lines);
        // Typed before it: it moves, and that is all.
        rig.Press(KeyCode.Home);
        rig.Type(" ");
        rig.Press(KeyCode.Home);
        rig.Type("of");
        Assert.DoesNotContain("attributes", rig.Signals.Lines);
        Assert.Equal("wrod", rig.Misspelled);
    }

    [Theory, InlineData("input"), InlineData("area"), InlineData("editor")]
    public void AtSpi_AWordThatIsIgnored_OrLeft_IsTold(string which)
    {
        using var rig = new Rig(which, "the wrod");
        rig.Session.Application.Spelling.Ignore("wrod");
        rig.Session.PumpFrames(3);
        Assert.Equal(["attributes"], rig.Signals.Lines);
        Assert.Equal("", rig.Misspelled);
        rig.Press(KeyCode.End);
        rig.Type(" teh");
        rig.Signals.Lines.Clear();
        rig.Session.Window.Window.ClearFocus();
        rig.Session.PumpFrames(3);
        Assert.Equal(["attributes"], rig.Signals.Lines);
        Assert.Equal("teh", rig.Misspelled);
    }
}
