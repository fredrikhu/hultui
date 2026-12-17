using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Elements;

/// <summary>
/// <see cref="TextInputElement.AtomicRuns"/>: stretches of the value drawn as other text, which the
/// caret, the selection and deletion treat as one character. The value stays the truth, so Undo
/// brings a deleted byte back with its escape; Copy carries what is shown, and pasting it back puts
/// the byte back; readers are given the shown text.
/// </summary>
public class TextInputAtomicRunsTests
{
    private static readonly Color EscapeColor = new(204, 51, 26);

    // An undecodable byte held as U+DC80 + byte, shown as \xHH.
    internal static IReadOnlyList<AtomicRun>? Escapes(string value)
    {
        List<AtomicRun>? runs = null;
        for (int i = 0; i < value.Length; i++)
            if (value[i] is >= '\uDC80' and <= '\uDCFF')
                (runs ??= []).Add(new AtomicRun(i, 1, $"\\x{value[i] - 0xDC00:X2}", EscapeColor, TextDecoration.DottedUnderline));
        return runs;
    }

    // A token "{u:42}" (six characters) shown as the chip "@Ann".
    private static IReadOnlyList<AtomicRun>? Chips(string value)
    {
        List<AtomicRun>? runs = null;
        for (int i = value.IndexOf("{u:42}", StringComparison.Ordinal); i >= 0; i = value.IndexOf("{u:42}", i + 6, StringComparison.Ordinal))
            (runs ??= []).Add(new AtomicRun(i, 6, "@Ann"));
        return runs;
    }

    private const string Name = "caf\uDCE9.txt";

    private readonly LayoutEngine _layout = new(new StubMeasureContext());

    private TextInputElement CreateInput(string text, Func<string, IReadOnlyList<AtomicRun>?>? runs = null)
    {
        var input = TextInputElement.New(text);
        input.AtomicRuns = runs ?? Escapes;
        input.Box.Width = 300;
        input.Box.Height = 32;
        var container = BoxElement.New();
        container.Box.Width = 400;
        container.Box.Height = 400;
        container.AddChild(input);
        StyleResolver.Resolve(container, Theme.Light.ToResolvedStyle());
        _layout.PerformLayout(container, 400, 400);
        EventDispatcher.DispatchDirect(new FocusEvent(), input);
        return input;
    }

    private static void Key(TextInputElement input, KeyCode key, KeyModifiers modifiers = KeyModifiers.None) =>
        EventDispatcher.Dispatch(new KeyDownEvent { Key = key, Modifiers = modifiers }, input);

    private static void Ctrl(TextInputElement input, char letter) =>
        EventDispatcher.Dispatch(new KeyDownEvent { Key = (KeyCode)((int)KeyCode.A + (letter - 'a')), Modifiers = KeyModifiers.Ctrl }, input);

    [Fact]
    public void ARun_IsShownAsItsText_AndTheValueIsUnchanged()
    {
        var input = CreateInput(Name);

        Assert.Equal(@"caf\xE9.txt", input.ShownText);
        Assert.Equal(Name, input.Text);
    }

    [Fact]
    public void TheCaret_StepsOverARunWhole()
    {
        var input = CreateInput(Name);
        input.CursorPosition = 3;

        Key(input, KeyCode.Right);
        Assert.Equal(4, input.CursorPosition);
        Key(input, KeyCode.Left);
        Assert.Equal(3, input.CursorPosition);

        Key(input, KeyCode.Right, KeyModifiers.Shift);
        Assert.Equal((3, 4), (input.SelectionStart, input.SelectionEnd));
    }

    [Fact]
    public void Backspace_RemovesARunWhole_AndUndoBringsItBack()
    {
        var input = CreateInput(Name);
        input.CursorPosition = 4;

        Key(input, KeyCode.Backspace);
        Assert.Equal("caf.txt", input.Text);
        Assert.Equal("caf.txt", input.ShownText);

        Assert.True(input.Undo());
        Assert.Equal(Name, input.Text);
        Assert.Equal(@"caf\xE9.txt", input.ShownText);
    }

    [Fact]
    public void TypingABackslashSequence_TypesItsCharacters_ThatNoRunCovers()
    {
        var input = CreateInput("caf");

        EventDispatcher.Dispatch(new TextInputEvent { Text = @"\xE9" }, input);

        Assert.Equal(@"caf\xE9", input.Text);
        Assert.Equal(@"caf\xE9", input.ShownText);
        input.CursorPosition = 4;
        Assert.Equal(4, input.CursorPosition); // no run: the caret may stand inside it
    }

    [Fact]
    public void AChip_SnapsTheCaretToItsStart_IsDeletedWhole_AndWidensASelection()
    {
        var input = CreateInput("ab{u:42}cd", Chips);
        Assert.Equal("ab@Anncd", input.ShownText);

        input.CursorPosition = 5;
        Assert.Equal(2, input.CursorPosition);

        Key(input, KeyCode.Delete);
        Assert.Equal("abcd", input.Text);

        input.Undo();
        input.Select(3, 4);
        Assert.Equal((2, 8), (input.SelectionStart, input.SelectionEnd));
        Assert.Equal(8, input.CursorPosition);
    }

    [Fact]
    public void CtrlBackspace_AfterAChip_RemovesItWhole()
    {
        var input = CreateInput("say {u:42}", Chips);
        input.CursorPosition = input.Text.Length;

        Key(input, KeyCode.Backspace, KeyModifiers.Ctrl);

        Assert.Equal("say ", input.Text);
    }

    [Fact]
    public void Copy_CarriesTheShownText_NeverTheLoneSurrogate()
    {
        var input = CreateInput(Name);
        var clipboard = new FakeClipboard();
        input.Clipboard = clipboard;
        input.Select(3, 4);

        Ctrl(input, 'c');

        Assert.Equal(@"\xE9", clipboard.Text);
    }

    [Fact]
    public void CutAndPasteBack_KeepsTheByte_AndATextFromElsewherePastesAsTyped()
    {
        var input = CreateInput(Name);
        var clipboard = new FakeClipboard();
        input.Clipboard = clipboard;
        input.Select(2, 4);

        Ctrl(input, 'x');
        Assert.Equal("ca.txt", input.Text);
        Assert.Equal(@"f\xE9", clipboard.Text);

        input.CursorPosition = input.Text.Length;
        Ctrl(input, 'v');
        Assert.Equal("ca.txtf\uDCE9", input.Text);

        clipboard.Text = @"\xE9";
        Ctrl(input, 'v');
        Assert.Equal("ca.txtf\uDCE9\\xE9", input.Text);
    }

    [Fact]
    public void AReadersWrite_KeepsTheEscapesItDidNotTouch()
    {
        var input = CreateInput(Name);
        int changes = 0;
        input.TextChanged = _ => changes++;

        input.SetValueFromAssistiveTool(@"caf\xE9-1.txt");

        Assert.Equal("caf\uDCE9-1.txt", input.Text);
        Assert.Equal(1, changes);
        Assert.True(input.Undo());
        Assert.Equal(Name, input.Text);
    }

    /// <summary>Text a reader adds before an escape, starting as the escape does, is an insertion:
    /// the escape keeps its byte.</summary>
    [Fact]
    public void AReadersWrite_BeforeAnEscape_ThatStartsAsItDoes_KeepsTheByte()
    {
        var input = CreateInput("a\uDCE9b");

        input.SetValueFromAssistiveTool(@"a\\xE9b");

        Assert.Equal("a\\\uDCE9b", input.Text);
    }

    [Fact]
    public void Redo_PutsTheCaretWhereTheEditLeftIt_PastAChipItCompleted()
    {
        var input = CreateInput("{:42}", Chips);
        input.CursorPosition = 1;
        EventDispatcher.Dispatch(new TextInputEvent { Text = "u" }, input);
        Assert.Equal(("{u:42}", 6), (input.Text, input.CursorPosition));

        Assert.True(input.Undo());
        Assert.True(input.Redo());

        Assert.Equal(("{u:42}", 6), (input.Text, input.CursorPosition));
    }

    [Fact]
    public void PastingACopiedEscape_IntoAFieldThatNoLongerHasRuns_PastesItsText()
    {
        var input = CreateInput(Name);
        var clipboard = new FakeClipboard();
        input.Clipboard = clipboard;
        input.Select(3, 4);
        Ctrl(input, 'c');

        input.AtomicRuns = null;
        input.CursorPosition = input.Text.Length;
        Ctrl(input, 'v');

        Assert.EndsWith(@".txt\xE9", input.Text);
    }

    [Fact]
    public void AReadersWrite_WithoutRuns_ReplacesTheValue_AsOneStep()
    {
        var input = TextInputElement.New("abc");
        int changes = 0;
        input.TextChanged = _ => changes++;

        input.SetValueFromAssistiveTool("x");

        Assert.Equal("x", input.Text);
        Assert.Equal(1, changes);
        Assert.True(input.Undo());
        Assert.Equal("abc", input.Text);
    }

    [Fact]
    public void AReader_IsGivenTheShownText_WithTheCaretInIt_AndItsSelectionIsMappedBack()
    {
        var input = CreateInput(Name);
        input.CursorPosition = 4; // after the escape: 7 in what is shown

        var node = AccessibilityTreeBuilder.Build(input);
        Assert.Equal(@"caf\xE9.txt", node.Value);
        Assert.Equal(@"caf\xE9.txt", node.CurrentText!.Text);
        Assert.Equal(7, node.CurrentText.Caret);

        // A reader's selection inside the escape's shown text widens to the whole run.
        input.SetSelectionFromAssistiveTool(5, 7);
        Assert.Equal((3, 4), (input.SelectionStart, input.SelectionEnd));
        input.SetSelectionFromAssistiveTool(8, 8);
        Assert.Equal(5, input.CursorPosition);
    }

    [Fact]
    public void TheFunction_IsCalledOncePerEdit_NeverPerRender_NorForANewSpansList()
    {
        int calls = 0;
        var input = CreateInput(Name, v => { calls++; return Escapes(v); });
        calls = 0;

        EventDispatcher.Dispatch(new TextInputEvent { Text = "x" }, input);
        Assert.Equal(1, calls);

        var rebuilt = TextInputElement.New(input.Text);
        rebuilt.AtomicRuns = input.AtomicRuns;
        rebuilt.Spans = [new TextSpan(0, 1, Color.Black)];
        input.PatchFrom(rebuilt);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void WhileMasked_TheValueIsBullets_AndTheFunctionIsNotCalled()
    {
        int calls = 0;
        var input = CreateInput(Name);
        input.Masked = true;
        input.AtomicRuns = v => { calls++; return Escapes(v); };

        Assert.Equal(new string(TextInputElement.MaskGlyph, Name.Length), input.ShownText);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void OverlappingRuns_Throw_NamingTheRun()
    {
        var input = TextInputElement.New("abcdef");

        input.AtomicRuns = _ => [new AtomicRun(0, 3, "x"), new AtomicRun(2, 2, "y")];

        var e = Assert.Throws<InvalidOperationException>(() => input.ShownText);

        Assert.Contains("run 1 at [2, 4)", e.Message);
    }

    [Fact]
    public void AnUnpairedSurrogate_ThatNoRunCovers_Throws()
    {
        var input = TextInputElement.New("a\uDCE9b\uDC80");

        input.AtomicRuns = v => [new AtomicRun(1, 1, @"\xE9")];

        var e = Assert.Throws<InvalidOperationException>(() => input.ShownText);

        Assert.Contains("U+DC80 at 3", e.Message);
    }

    [Fact]
    public void AFunctionThatThrows_LeavesTheFieldAsItWas()
    {
        var input = CreateInput("ab", v => v.Contains('!') ? throw new InvalidOperationException("no") : null);
        input.CursorPosition = 2;
        bool couldUndo = input.CanUndo;

        Assert.Throws<InvalidOperationException>(() => EventDispatcher.Dispatch(new TextInputEvent { Text = "!" }, input));

        Assert.Equal("ab", input.Text);
        Assert.Equal("ab", input.ShownText);
        Assert.Equal(couldUndo, input.CanUndo);
        Assert.Equal(2, input.CursorPosition);
    }

    [Fact]
    public void SettingText_SnapsACaretThatWouldFallInsideAChip()
    {
        var input = CreateInput("ab{u:42}", Chips);
        input.CursorPosition = 8;

        input.Text = "abcd{u:42}";

        Assert.Equal(4, input.CursorPosition);
    }

    private sealed class FakeClipboard : IClipboard
    {
        public string? Text;
        public string? GetText() => Text;
        public void SetText(string text) => Text = text;
        public bool HasFormat(string mimeType) => false;
        public byte[]? GetData(string mimeType) => null;
        public void SetData(IReadOnlyDictionary<string, byte[]> data) { }
        public void Clear() => Text = null;
    }
}
