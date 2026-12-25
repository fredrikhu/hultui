using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Terminal.Tests;

/// <summary>
/// Where the keyboard is while no cursor says it (WCAG 2.4.7): the window's focus ring goes round a terminal
/// whose program hid its cursor, or that is scrolled away from it, by the rule of every other ring.
/// </summary>
public class TerminalFocusVisualTests
{
    private static readonly Color Ring = Color.FromHex("#AA1122");

    /// <summary>A button, with the focus by the keyboard, and then a terminal, with more output than it shows.</summary>
    private static Term Beside(string output = "")
    {
        var t = Term.Shown(recording: true, around: e => Flex.Column().Padding(12).Children(Focusable("before"), e));
        t.Session.Application.Theme = Theme.Light.With(new FocusVisualTheme { OuterColor = Ring, InnerColor = Color.White });
        t.Session.Window.GetByText("before").Focus();
        Write(t, string.Concat(Enumerable.Range(0, 60).Select(i => $"line {i}\r\n")) + output);
        t.Window.PressKey(KeyCode.Left);
        Frame(t, 16);
        Assert.False(Ringed(t));   // that is the button's
        return t;
    }

    private static Element Focusable(string name)
    {
        var box = Box.New().Height(24).FlexShrink(0);
        box.IsFocusable = true;
        box.Role = AccessibilityRole.Button;
        box.AccessibleName = name;
        return box;
    }

    /// <summary>The program writes <paramref name="text"/> and the UI thread hears of it, in no virtual time.
    /// <see cref="Term.Emit"/> passes some for as long as the reader thread takes, which a busy machine can make longer
    /// than the ring's wait.</summary>
    private static void Write(Term t, string text)
    {
        long read = t.Controller.BytesRead + text.Length;   // ASCII
        t.Connection.Emit(System.Text.Encoding.ASCII.GetBytes(text));
        Assert.True(SpinWait.SpinUntil(() =>
        {
            t.Session.PumpFrame(TimeSpan.Zero);
            return t.Controller.BytesRead >= read && !t.Controller.WakePending;
        }, TimeSpan.FromSeconds(10)));
    }

    private static void Frame(Term t, int milliseconds)
    {
        t.Window.RenderLog.Clear();
        t.Session.PumpFrame(TimeSpan.FromMilliseconds(milliseconds), forceRender: true);
    }

    /// <summary>Whether the last frame drew the ring round the terminal.</summary>
    private static bool Ringed(Term t)
    {
        float top = t.Element!.WindowBorderBox.Y;
        return t.Window.RenderLog.Named("DrawRoundedRect").Any(o => o.Args.Contains("stroke=" + Hex(Ring))
            && float.Parse(o.Args.Split(',')[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) > top - 6);
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static int Limit => (int)TerminalElement.CursorGoneAfter.TotalMilliseconds;

    /// <summary>Tab brings the focus, and then the cursor goes and comes back.</summary>
    [Theory]
    [InlineData("hidden")]
    [InlineData("full screen")]
    [InlineData("scrolled")]
    public void WithNoCursorOnTheScreen_TheRingShowsTheFocus(string how)
    {
        using var t = Beside();
        t.Window.PressKey(KeyCode.Tab);
        Assert.True(t.Element!.IsFocused);
        Frame(t, Limit + 100);
        Assert.False(Ringed(t));   // the solid cursor says it

        if (how == "hidden") Write(t, "\x1b[?25l");
        else if (how == "full screen") Write(t, "\x1b[?1049h\x1b[?25l");
        else t.Window.PressKey(KeyCode.PageUp, KeyModifiers.Shift);
        Frame(t, 16);
        Assert.False(Ringed(t));
        // It asks for its frame itself.
        t.Window.RenderLog.Clear();
        Assert.True(t.Session.PumpFrame(TimeSpan.FromMilliseconds(Limit + 16)));
        Assert.True(Ringed(t));
        Frame(t, 3000);
        Assert.True(Ringed(t));

        // With the next frame that has the cursor it is gone: never both.
        t.Window.RenderLog.Clear();
        if (how == "scrolled") t.Window.PressKey(KeyCode.PageDown, KeyModifiers.Shift);
        else Write(t, "\x1b[?1049l\x1b[?25h");
        t.Session.PumpFrame();
        Frame(t, 16);
        Assert.False(Ringed(t));
    }

    /// <summary>A program that hides its cursor for as long as it draws, over and over: 0.4 seconds of each redraw,
    /// far more than one takes.</summary>
    [Fact]
    public void ACursorHiddenForARedraw_BringsNoRing()
    {
        using var t = Beside();
        t.Window.PressKey(KeyCode.Tab);
        for (int i = 0; i < 20; i++)
        {
            Write(t, "\x1b[?25l\x1b[Hframe " + i);
            Step(250);
            Step(150);
            Write(t, "\x1b[?25h");
            Step(16);
        }

        void Step(int milliseconds)
        {
            Frame(t, milliseconds);
            Assert.False(Ringed(t));
        }
    }

    [Fact]
    public void AProgramThatHidItsCursorLongAgo_HasTheRingAsTheFocusComes()
    {
        using var t = Beside("\x1b[?25l");
        Frame(t, Limit + 16);
        Frame(t, 16);
        Assert.False(Ringed(t));   // the focus is not here

        t.Window.PressKey(KeyCode.Tab);
        Frame(t, 1);
        Assert.True(Ringed(t));

        t.Window.PressKey(KeyCode.L, KeyModifiers.Ctrl | KeyModifiers.Shift);   // the way out
        Frame(t, 1);
        Assert.False(t.Element!.IsFocused);
        Assert.False(Ringed(t));
    }

    /// <summary>The rule of every ring: not for a press, and back with the next key.</summary>
    [Fact]
    public void APress_BringsNoRing_UntilAKeyIsUsed()
    {
        using var t = Beside("\x1b[?25l");
        Frame(t, Limit + 16);
        var (x, y) = t.CellCentre(2, 2);
        t.Window.Click(x, y);
        Frame(t, Limit + 16);
        Assert.True(t.Element!.IsFocused);
        Assert.False(Ringed(t));

        t.Window.PressKey(KeyCode.Down);
        Frame(t, 16);
        Assert.True(Ringed(t));
    }

    /// <summary>The selection mode has a cursor of its own, whatever the program did with its; and the wheel can
    /// take that one off the screen as well.</summary>
    [Fact]
    public void TheSelectionModesBar_ShowsTheFocus_UntilItIsScrolledAway()
    {
        using var t = Beside("\x1b[?25l");
        t.Window.PressKey(KeyCode.Tab);
        Frame(t, Limit + 16);
        Frame(t, 16);
        Assert.True(Ringed(t));

        t.Element!.SelectionMode = true;
        Frame(t, 16);
        Assert.False(Ringed(t));
        Frame(t, Limit + 16);
        Assert.False(Ringed(t));

        t.Controller.ScrollViewport(-30);
        Frame(t, 16);
        Frame(t, Limit + 16);
        Assert.True(t.Element.SelectionMode);
        Assert.True(Ringed(t));

        // To the first line, where the program's own cursor could not be seen: the bar can.
        t.Window.PressKey(KeyCode.Home, KeyModifiers.Ctrl);
        Frame(t, 16);
        Assert.False(Ringed(t));
        Frame(t, Limit + 16);
        Assert.False(Ringed(t));
    }

    [Fact]
    public void AComposition_ShowsTheFocus()
    {
        using var t = Beside("\x1b[?25l");
        t.Window.PressKey(KeyCode.Tab);
        Frame(t, Limit + 16);
        Frame(t, 16);
        Assert.True(Ringed(t));

        EventDispatcher.Dispatch(new TextEditingEvent { Text = "にほ", SegmentStart = 0, SegmentLength = 2 }, t.Element!);
        Frame(t, 16);
        Assert.False(Ringed(t));
        Frame(t, Limit + 16);
        Assert.False(Ringed(t));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheApp_CanTurnItOff_OrOnForGood(bool on)
    {
        using var t = Beside(on ? "" : "\x1b[?25l");
        t.Element!.ShowsFocusVisual = on;
        t.Window.PressKey(KeyCode.Tab);
        Frame(t, Limit + 16);
        Frame(t, 16);
        Assert.Equal(on, Ringed(t));
    }

    [Fact]
    public void ATerminalWithNoControllerYet_HasTheRing()
    {
        using var t = Beside();
        t.Element!.Controller = null;
        t.Window.PressKey(KeyCode.Tab);
        Frame(t, 16);
        Assert.True(Ringed(t));

        t.Element.Controller = t.Controller;
        Frame(t, 16);
        Assert.False(Ringed(t));
    }

    /// <summary>One wait, then nothing: no clock runs on, and a terminal without the focus draws no frame for it.</summary>
    [Fact]
    public void AHiddenCursor_CostsOneFrame_AndNoneWithoutTheFocus()
    {
        using var t = Beside();
        Write(t, "\x1b[?25l");
        for (int i = 0; i < 5; i++) t.Session.PumpFrame();
        int frames = 0;
        for (int i = 0; i < 100; i++) if (t.Session.PumpFrame(TimeSpan.FromMilliseconds(16))) frames++;
        Assert.Equal(0, frames);

        t.Window.PressKey(KeyCode.Tab);
        Write(t, "\x1b[?25h");
        for (int i = 0; i < 5; i++) t.Session.PumpFrame();
        Write(t, "\x1b[?25l");
        for (int i = 0; i < 5; i++) t.Session.PumpFrame();
        for (int i = 0; i < 100; i++) if (t.Session.PumpFrame(TimeSpan.FromMilliseconds(16))) frames++;
        Assert.Equal(1, frames);
    }
}
