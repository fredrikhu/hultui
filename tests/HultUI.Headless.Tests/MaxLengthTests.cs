using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary><c>.MaxLength(n)</c> on a text field and an area (<see cref="TextInputElement.MaxLength"/>):
/// what the user puts in is cut to fit, however it comes, a character never split.</summary>
public class MaxLengthTests
{
    private static (HeadlessSession, TextInputElement, List<string> Told) Mount(string text, int? max)
    {
        var told = new List<string>();
        var field = TextInput.New(text).Width(200f).MaxLength(max).OnTextChanged(told.Add);
        var session = HeadlessSession.Create(400, 200);
        session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(field));
        session.PumpFrame();
        field.Focus();
        field.CursorPosition = text.Length;
        session.PumpFrame();
        return (session, field, told);
    }

    [Fact]
    public void Typing_StopsAtTheLimit_AndTellsNothingPastIt()
    {
        var (session, field, told) = Mount("ab", 4);
        using var _ = session;
        session.Window.TypeText("c");
        session.Window.TypeText("d");
        session.Window.TypeText("e");
        Assert.Equal("abcd", field.Text);
        Assert.Equal(["abc", "abcd"], told);
        // The refused character is no edit: one undo takes back the typing.
        session.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("ab", field.Text);
        // Over a selection, what is replaced makes room.
        session.Window.TypeText("cd");
        session.Window.PressKey(KeyCode.Left, KeyModifiers.Shift);
        session.Window.TypeText("x");
        Assert.Equal("abcx", field.Text);
    }

    [Fact]
    public void APaste_IsCutToFit()
    {
        var (session, field, told) = Mount("ab", 5);
        using var _ = session;
        session.Window.Clipboard.Text = "cdefgh";
        session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
        Assert.Equal(("abcde", 5), (field.Text, field.CursorPosition));
        session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
        Assert.Equal(["abcde"], told);
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
        Assert.Equal("cdefg", field.Text);
    }

    [Theory]
    [InlineData("a😀b", 2, "a")]                 // two units: whole or not at all
    [InlineData("a😀b", 3, "a😀")]
    [InlineData("👩‍👩‍👧x", 5, "")]                 // a family, one character of eight units
    [InlineData("👩‍👩‍👧x", 8, "👩‍👩‍👧")]
    [InlineData("e\u0301e\u0301", 3, "e\u0301")]  // an accent stays with its letter
    [InlineData("a\r\nb", 2, "a")]
    public void ACharacter_IsNeverSplit(string pasted, int max, string kept)
    {
        var (session, field, _) = Mount("", max);
        using var _1 = session;
        field.InsertText(pasted);
        Assert.Equal(kept, field.Text);
    }

    [Fact]
    public void AnInputMethodsWord_IsCutAsItIsCommitted_NotAsItIsComposed()
    {
        var (session, field, _) = Mount("ab", 4);
        using var _1 = session;
        session.Window.Compose("nihongo");
        session.PumpFrame();
        Assert.Equal("ab", field.Text);
        session.Window.CommitText("日本語");
        Assert.Equal("ab日本", field.Text);
    }

    [Fact]
    public void APhonesKeyboard_IsToldWhatTheFieldTook()
    {
        var (session, field, told) = Mount("ab", 4);
        using var _ = session;
        var host = session.Window.TextInputHost;
        session.Window.InputMethodEdit(2, 2, "cdef", 6, 6);
        session.PumpFrame();
        Assert.Equal(("abcd", 4), (field.Text, field.CursorPosition));
        Assert.Equal(new TextInputSync("abcd", 4, 4), host.LastSync);

        told.Clear();
        session.Window.InputMethodEdit(4, 4, "x", 5, 5);
        session.PumpFrame();
        Assert.Equal("abcd", field.Text);
        Assert.Empty(told);
        Assert.Equal("abcd", host.CopyText);
        // A word corrected to one that fits.
        session.Window.InputMethodEdit(0, 4, "wxyz", 4, 4);
        session.PumpFrame();
        Assert.Equal("wxyz", field.Text);
        // Cut before the end of the text, the caret is after what went in, not where the keyboard has it.
        session.Window.InputMethodEdit(2, 4, "", 2, 2);
        session.Window.InputMethodEdit(0, 0, "cdef", 4, 4);
        session.PumpFrame();
        Assert.Equal(("cdwx", 2), (field.Text, field.CursorPosition));
        Assert.Equal(new TextInputSync("cdwx", 2, 2), host.LastSync);
    }

    [Fact]
    public void AReadersValue_IsCut_AndTextFromCodeIsNot()
    {
        var (session, field, told) = Mount("ab", 3);
        using var _ = session;
        var router = (AccessibilityActionRouter)session.Window.InstallActionRouter();
        router.SetValue(field.Id, "wxyz");
        session.PumpFrame();
        Assert.Equal("wxy", field.Text);

        field.Text = "longer than that";
        field.CursorPosition = field.Text.Length;
        told.Clear();
        session.Window.TypeText("x");
        Assert.Equal("longer than that", field.Text);
        Assert.Empty(told);
        session.Window.PressKey(KeyCode.Backspace);   // it can get shorter
        Assert.Equal("longer than tha", field.Text);
        session.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl);
        Assert.Equal("longer than that", field.Text);
    }

    [Fact]
    public void AnArea_CountsALineBreakAsOne()
    {
        var told = new List<string>();
        var area = TextArea.New("ab").Width(200f).Height(80f).MaxLength(4).OnTextChanged(told.Add);
        using var session = HeadlessSession.Create(400, 200);
        session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(area));
        session.PumpFrame();
        area.Focus();
        session.Window.PressKey(KeyCode.End);
        session.Window.PressKey(KeyCode.Enter);
        session.Window.TypeText("c");
        session.Window.PressKey(KeyCode.Enter);
        session.Window.TypeText("d");
        session.Window.Clipboard.Text = "x";
        session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
        Assert.Equal("ab\nc", area.Text);
        Assert.Equal(["ab\n", "ab\nc"], told);
    }

    [Fact]
    public void ALimit_IsKeptByARebuild_AndANegativeOneThrows()
    {
        var field = TextInput.New("ab").MaxLength(3);
        field.PatchFrom(TextInput.New("ab").MaxLength(7));
        Assert.Equal(7, field.MaxLength);
        field.PatchFrom(TextInput.New("ab"));
        Assert.Null(field.MaxLength);
        Assert.Throws<ArgumentOutOfRangeException>(() => field.MaxLength = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => TextArea.New("").MaxLength(-1));
        field.MaxLength = 0;
        field.InsertText("x");
        Assert.Equal("ab", field.Text);
    }
}
