using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;
using Dialog = HultUI.Core.Dialogs.Dialog;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// Tab and Shift+Tab scroll what they focus into view on every window, as a browser does, not only
/// on a D-pad (docs/FOCUS.md, "Scrolled into view"). Organizer's own-food editor, a dialog whose body
/// is a scroll view of fields, let Tab walk the focus and the caret below its bottom edge: the reveal
/// ran only with <see cref="Window.ArrowKeysMoveFocus"/> on. A press and a focus from code scroll
/// nothing on their own.
/// </summary>
public sealed class TabRevealTests
{
    private const int Width = 400, Height = 300;

    /// <summary>A column of fields, much taller than the view, starting at the top of its content:
    /// one every 40, so the window's bottom edge, at 300, cuts the eighth (280–310).</summary>
    private static (ScrollViewElement Scroll, TextInputElement[] Fields) Column(int count = 30)
    {
        var fields = Enumerable.Range(0, count)
            .Select(i => TextInput.New($"Field {i}").Height(Dimension.Px(30)).FlexShrink(0)).ToArray();
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 10).Children(fields));
        return (scroll, fields);
    }

    private static HeadlessSession Mount(Element content)
    {
        var session = HeadlessSession.Create(Width, Height);
        Assert.False(session.Window.Window.ArrowKeysMoveFocus);   // the desktop's default
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(content));
        session.PumpFrame();
        return session;
    }

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static void AssertShown(Element element, ScrollViewElement view, string what)
    {
        var box = element.WindowBorderBox;
        var shown = view.WindowContentBox;
        Assert.True(box.Y >= shown.Y - 0.5f && box.Bottom <= shown.Bottom + 0.5f
            && box.X >= shown.X - 0.5f && box.Right <= shown.Right + 0.5f,
            $"{what} at {box.X}–{box.Right} × {box.Y}–{box.Bottom}, the view {shown.X}–{shown.Right} × "
            + $"{shown.Y}–{shown.Bottom}, scrolled {view.ScrollOffsetX}, {view.ScrollOffsetY}");
    }

    /// <summary>A field the view's bottom edge cuts through: part of it shows.</summary>
    private static TextInputElement HalfShown(IEnumerable<TextInputElement> fields, ScrollViewElement view)
    {
        float bottom = view.WindowContentBox.Bottom;
        return fields.First(f => f.WindowBorderBox.Y < bottom - 4 && f.WindowBorderBox.Bottom > bottom + 4);
    }

    private static void TabThrough(HeadlessSession session, TextInputElement[] fields, ScrollViewElement scroll)
    {
        for (int i = 1; i < fields.Length; i++)
        {
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame();
            Assert.Same(fields[i], Focused(session));
            AssertShown(fields[i], scroll, $"field {i}");
        }
    }

    [Fact]
    public void Tab_ScrollsEachFieldItFocuses_IntoView()
    {
        var (scroll, fields) = Column();
        using var session = Mount(scroll);
        Assert.True(fields[^1].WindowBorderBox.Y > scroll.WindowContentBox.Bottom, "the test needs a column taller than the view");
        session.Window.Click(fields[0]);
        session.PumpFrame();

        TabThrough(session, fields, scroll);

        Assert.True(scroll.ScrollOffsetY > 0);
    }

    [Fact]
    public void ShiftTab_BackToTheTop_ScrollsEachFieldIntoView_AndEndsAtTheTop()
    {
        var (scroll, fields) = Column();
        using var session = Mount(scroll);
        session.Window.Click(fields[0]);
        session.PumpFrame();
        TabThrough(session, fields, scroll);

        for (int i = fields.Length - 2; i >= 0; i--)
        {
            session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
            session.PumpFrame();
            Assert.Same(fields[i], Focused(session));
            AssertShown(fields[i], scroll, $"field {i}");
        }
        Assert.Equal(0, scroll.ScrollOffsetY, 0.5f);
    }

    /// <summary>As Organizer's sheets have it: a dialog of fixed height, a title over a scroll view
    /// that holds the fields.</summary>
    [Fact]
    public void InADialog_TabScrollsTheDialogsBody()
    {
        using var session = HeadlessSession.Create(Width, Height);
        session.Window.SetRoot(TextB.New("Screen"));
        session.PumpFrame();
        var (scroll, fields) = Column();
        _ = Dialog.Show<bool>(session.Window.Window, _ => Flex.Column(gap: 8)
            .Width(Dimension.Px(300)).Height(Dimension.Px(220)).Padding(16).Background(Color.White)
            .Children(TextB.New("Own food"), scroll));
        for (int i = 0; i < 12; i++) session.PumpFrame();   // past the fade-in
        Assert.True(fields[^1].WindowBorderBox.Y > scroll.WindowContentBox.Bottom, "the test needs a body taller than the dialog");
        session.Window.Click(fields[0]);
        session.PumpFrame();

        TabThrough(session, fields, scroll);

        Assert.True(scroll.ScrollOffsetY > 0);
    }

    [Fact]
    public void NestedScrollViews_EachScrollsAsFarAsItNeeds()
    {
        var fields = Enumerable.Range(0, 20)
            .Select(i => TextInput.New($"Inner {i}").Height(Dimension.Px(30)).FlexShrink(0)).ToArray();
        var inner = ScrollView.Vertical().Height(Dimension.Px(150)).FlexShrink(0);
        inner.Children(Flex.Column(gap: 4).Children(fields));
        var outer = ScrollView.Vertical().FlexGrow(1);
        outer.Children(Flex.Column(gap: 8).Children(
            Box.New().Height(Dimension.Px(400)).FlexShrink(0),   // the page's top, taller than the window
            inner,
            Box.New().Height(Dimension.Px(400)).FlexShrink(0)));
        using var session = Mount(outer);
        Assert.True(fields[0].WindowBorderBox.Y > outer.WindowContentBox.Bottom, "the test needs the panel below the window");

        // Nothing has the focus: the first Tab goes to the first field, under the window's bottom edge.
        for (int i = 0; i < fields.Length; i++)
        {
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame();
            Assert.Same(fields[i], Focused(session));
            AssertShown(fields[i], inner, $"field {i} in the panel");
            AssertShown(fields[i], outer, $"field {i} in the page");
        }
        Assert.True(outer.ScrollOffsetY > 0);
        Assert.True(inner.ScrollOffsetY > 0);
    }

    [Fact]
    public void ARowWiderThanAHorizontalView_TabScrollsAcross()
    {
        var fields = Enumerable.Range(0, 10)
            .Select(i => TextInput.New($"Column {i}").Width(Dimension.Px(120)).FlexShrink(0)).ToArray();
        var scroll = ScrollView.Horizontal();
        scroll.Children(Flex.Row(gap: 8).Children(fields));
        using var session = Mount(scroll);
        Assert.True(fields[^1].WindowBorderBox.X > scroll.WindowContentBox.Right, "the test needs a row wider than the view");
        session.Window.Click(fields[0]);
        session.PumpFrame();

        TabThrough(session, fields, scroll);

        Assert.True(scroll.ScrollOffsetX > 0);
    }

    [Fact]
    public void FocusEdge_ScrollsTheLastStopIntoView()
    {
        var (scroll, fields) = Column();
        using var session = Mount(scroll);

        Assert.True(session.Window.Window.FocusEdge(first: false));
        session.PumpFrame();

        Assert.Same(fields[^1], Focused(session));
        AssertShown(fields[^1], scroll, "the last field");
    }

    /// <summary>The user pressed what they can see: no jump under the pointer, as a browser's click.</summary>
    [Fact]
    public void APress_OnAFieldHalfInView_ScrollsNothing()
    {
        var (scroll, fields) = Column();
        using var session = Mount(scroll);
        var half = HalfShown(fields, scroll);
        var box = half.WindowBorderBox;

        session.Window.Click(box.X + 20, (box.Y + scroll.WindowContentBox.Bottom) / 2);
        session.PumpFrame();

        Assert.Same(half, Focused(session));
        Assert.Equal(0, scroll.ScrollOffsetY);
    }

    /// <summary>A press after a Tab, before the frame lays out: the press chose the focus, and the
    /// Tab's reveal is not spent on what was pressed.</summary>
    [Fact]
    public void APressAfterATab_InTheSameFrame_ScrollsNothing()
    {
        var (scroll, fields) = Column();
        using var session = Mount(scroll);
        session.Window.Click(fields[0]);
        session.PumpFrame();
        var half = HalfShown(fields, scroll);
        var box = half.WindowBorderBox;

        session.Window.PressKey(KeyCode.Tab);   // field 1, in view
        session.Window.Click(box.X + 20, (box.Y + scroll.WindowContentBox.Bottom) / 2);
        session.PumpFrame();

        Assert.Same(half, Focused(session));
        Assert.Equal(0, scroll.ScrollOffsetY);
    }

    /// <summary>The least scroll: a field already in view moves nothing.</summary>
    [Fact]
    public void TabToAFieldAlreadyInView_KeepsTheOffset()
    {
        var (scroll, fields) = Column();
        using var session = Mount(scroll);
        scroll.ScrollOffsetY = 100;
        session.PumpFrame();
        var view = scroll.WindowContentBox;
        int from = Array.FindIndex(fields, f => f.WindowBorderBox.Y >= view.Y);
        Assert.True(fields[from + 1].WindowBorderBox.Bottom <= view.Bottom, "the test needs the next field in view");
        session.Window.Click(fields[from]);
        session.PumpFrame();

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();

        Assert.Same(fields[from + 1], Focused(session));
        Assert.Equal(100, scroll.ScrollOffsetY);
    }

    /// <summary>With a soft keyboard up over a root laid out under it, Tab's reveal and the keyboard's
    /// come in the same frame: the keyboard's runs last, and each field ends above the keyboard. The
    /// content leaves room under its last field for the keyboard, as an app that lays out under the
    /// keyboard must: without it the last fields cannot rise that far.</summary>
    [Fact]
    public void TabUnderASoftKeyboard_EndsAboveTheKeyboard()
    {
        const float keyboard = 120;
        var fields = Enumerable.Range(0, 30)
            .Select(i => TextInput.New($"Field {i}").Height(Dimension.Px(30)).FlexShrink(0)).ToArray();
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 10).Padding(new Thickness(0, 0, keyboard, 0)).Children(fields));
        using var session = Mount(scroll);
        session.Window.Window.LaysOutAboveKeyboard = false;
        session.Window.SetKeyboardInset(keyboard);
        session.PumpFrame();
        session.Window.Click(fields[0]);
        session.PumpFrame();

        for (int i = 1; i < fields.Length; i++)
        {
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame();
            var box = fields[i].WindowBorderBox;
            Assert.True(box.Y >= -0.5f && box.Bottom <= Height - keyboard + 0.5f,
                $"field {i} at {box.Y}–{box.Bottom}, the keyboard's top at {Height - keyboard}, scrolled {scroll.ScrollOffsetY}");
        }
    }

    /// <summary>A button in a toolbar stuck at the top of a long form shows where it is stuck, not
    /// where it was laid out: Tab wrapping to it from the last field leaves the form where it is.</summary>
    [Fact]
    public void TabToAButtonInAStuckToolbar_ScrollsNothing()
    {
        var save = Button.New("Save");
        var toolbar = Flex.Row().Height(Dimension.Px(40)).FlexShrink(0).Background(Color.White).Sticky().Children(save);
        var (_, fields) = Column();
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 4).Children([toolbar, .. fields]));
        using var session = Mount(scroll);
        session.Window.Click(fields[0]);
        session.PumpFrame();
        TabThrough(session, fields, scroll);
        float before = scroll.ScrollOffsetY;
        Assert.True(before > 0);

        session.Window.PressKey(KeyCode.Tab);   // past the last field: round to the first stop
        session.PumpFrame();

        Assert.Same(save, Focused(session));
        Assert.Equal(before, scroll.ScrollOffsetY);
        AssertShown(save, scroll, "the stuck Save button");
    }
}
