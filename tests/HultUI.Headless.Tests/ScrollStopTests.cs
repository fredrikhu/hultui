using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using Xunit;

namespace HultUI.Headless.Tests;

// Inside a HultUI.* namespace a bare `Text` binds to the HultUI.Text *namespace*.
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// A scroll view that nothing in it can scroll is a Tab stop, with the keys a browser gives one, and a
/// scroll key that nothing used scrolls what the focus is in (docs/FOCUS.md, "Scrolling with the keys").
/// </summary>
public class ScrollStopTests
{
    private const float Notch = 60f;

    private static TextElement Lines(int count) => Text.New(string.Join('\n', Enumerable.Range(1, count)));

    private static ScrollViewElement View(params Element[] content)
    {
        var view = ScrollView.Vertical().Width(200).Height(200).Children(content);
        view.ScrollSpeed = Notch;
        return view;
    }

    private static HeadlessSession Show(Element root, float width = 400, float height = 500)
    {
        var session = HeadlessSession.Create((int)width, (int)height);
        session.Application.SetRoot(root);
        session.PumpFrames(2);
        return session;
    }

    private static Element? Tab(HeadlessSession session)
    {
        Press(session, KeyCode.Tab);
        return Focused(session);
    }

    private static void Press(HeadlessSession session, KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        session.Window.PressKey(key, modifiers);
        session.PumpFrames(2);
    }

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    /// <summary>It took no focus from code, so a dialog or a popover with a long text above its buttons opened with
    /// the focus nowhere. They open on the first control, as before a text was a stop, and Tab goes to the text.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APopupOpensOnItsFirstControl_NotOnTheTextAboveIt(bool popover)
    {
        var anchor = Button.New("Anchor");
        using var session = Show(anchor);
        var view = View(Lines(100));
        var button = Button.New("OK");
        Open(session, anchor, popover, Flex.Column().Children(view, button));
        Assert.Same(button, Focused(session));
        Assert.Same(view, Tab(session));
        Assert.Same(button, Tab(session));
    }

    /// <summary>With no control, on the dialog or the card, as one with a text that fits: a reader says what opened.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APopupWithNothingButALongText_HasTheFocusItself(bool popover)
    {
        var anchor = Button.New("Anchor");
        using var session = Show(anchor);
        var view = View(Lines(100));
        Open(session, anchor, popover, Flex.Column().Children(view));
        var opened = Focused(session);
        Assert.NotNull(opened);
        Assert.NotSame(anchor, opened);
        Assert.NotSame(view, opened);
        Assert.Same(view, Tab(session));
        Press(session, KeyCode.Down);
        Assert.Equal(Notch, view.ScrollOffsetY);
    }

    [Fact]
    public void ADialogThatIsAScrollView_ScrollsAtOnce()
    {
        var anchor = Button.New("Anchor");
        using var session = Show(anchor);
        var view = View(Lines(100));
        Open(session, anchor, popover: false, view);
        Assert.Same(view, Focused(session));
        Press(session, KeyCode.Down);
        Assert.Equal(Notch, view.ScrollOffsetY);
    }

    private static void Open(HeadlessSession session, Element anchor, bool popover, Element content)
    {
        if (popover) new Popover(() => content).Open(anchor);
        else _ = Dialog.Show<bool>(session.Window.Window, _ => content);
        session.PumpFrames(2);
    }

    [Fact]
    public void APopoversArrowKeys_PassAScrollView()
    {
        var anchor = Button.New("Anchor");
        using var session = Show(anchor);
        var first = Button.New("First");
        var last = Button.New("Last");
        new Popover(() => Flex.Column().Children(first, View(Lines(100)), last)) { ArrowKeys = true }.Open(anchor);
        session.PumpFrames(2);
        Assert.Same(first, Focused(session));
        Press(session, KeyCode.Down);
        Assert.Same(last, Focused(session));
        Press(session, KeyCode.Up);
        Assert.Same(first, Focused(session));
    }

    /// <summary>What had the focus gets it back from code (a menu bar, a toast), also when that is a view.</summary>
    [Fact]
    public void CodeCanFocusAViewThatIsAStop_AndNoOther()
    {
        var text = View(Lines(100));
        var fits = View(Lines(2));
        var holds = View(Button.New("In it"), Lines(100));
        var keptOut = View(Lines(100));
        keptOut.TabIndex = -1;
        using var session = Show(Flex.Column().Children(text, fits, holds, keptOut), height: 900);
        foreach (var view in new[] { fits, holds, keptOut })
        {
            view.Focus();
            Assert.Null(Focused(session));
        }
        text.Focus();
        Assert.Same(text, Focused(session));
    }

    [Fact]
    public void AMenuBarGivesTheFocusBackToAView()
    {
        var bar = new MenuBar([new("File", [new ContextMenuItem { Label = "Open", Action = () => { } }])]);
        var view = View(Lines(100));
        var root = Flex.Column().Children(bar.Mount(), view);
        root.On<KeyDownEvent>(e => { if (bar.HandleKey(e)) e.StopPropagation = true; });
        using var session = Show(root);
        Assert.Same(view, Tab(session));
        Press(session, KeyCode.F10);
        Assert.NotSame(view, Focused(session));
        Press(session, KeyCode.Escape);
        Assert.Same(view, Focused(session));
    }

    [Fact]
    public void TabStopsAtAViewWithNothingToFocusInIt_AndTheKeysScrollIt()
    {
        var before = Button.New("Before");
        var after = Button.New("After");
        var view = View(Lines(100));
        using var session = Show(Flex.Column().Children(before, view, after));
        float page = view.Layout.AbsoluteContentBox.Height - Notch, end = view.ContentHeight - view.Layout.AbsoluteContentBox.Height;

        Assert.Same(before, Tab(session));
        Assert.Same(view, Tab(session));
        foreach (var (key, offset) in new[]
        {
            (KeyCode.Down, Notch), (KeyCode.Down, 2 * Notch), (KeyCode.Up, Notch), (KeyCode.PageDown, Notch + page), (KeyCode.PageUp, Notch),
            (KeyCode.End, end), (KeyCode.Down, end), (KeyCode.Home, 0f), (KeyCode.Up, 0f),
        })
        {
            Press(session, key);
            Assert.Equal(offset, view.ScrollOffsetY, 0.5f);
            Assert.Same(view, Focused(session));
        }
        Assert.Same(after, Tab(session));
        Press(session, KeyCode.Tab, KeyModifiers.Shift);
        Assert.Same(view, Focused(session));
    }

    [Fact]
    public void AViewSideways_GoesAcrossByThePageKeysToo()
    {
        var view = ScrollView.Horizontal().Width(200).Height(60).Children(Box.New().Width(900).Height(40).FlexShrink(0));
        using var session = Show(Flex.Column().Children(view));
        Assert.Same(view, Tab(session));

        Press(session, KeyCode.Right);
        float step = view.ScrollOffsetX;
        Assert.True(step > 0);
        Press(session, KeyCode.Left);
        Assert.Equal(0, view.ScrollOffsetX);
        Press(session, KeyCode.PageDown);
        Assert.True(view.ScrollOffsetX > step);
        Press(session, KeyCode.End);
        Assert.Equal(700, view.ScrollOffsetX, 0.5f);
        Press(session, KeyCode.Home);
        Assert.Equal(0, view.ScrollOffsetX);
    }

    /// <summary>What Tab does not stop at: a view that shows all it has, one with a button in it and one
    /// the app keeps out.</summary>
    [Fact]
    public void OtherViewsAreNoStops()
    {
        var kept = View(Lines(100));
        kept.TabIndex = -1;
        var button = Button.New("Inside");
        var last = Button.New("Last");
        using var session = Show(Flex.Column().Children(View(Lines(2)), kept, View(Lines(100), button), last), height: 1000);

        Assert.Same(button, Tab(session));
        Assert.Same(last, Tab(session));
    }

    /// <summary>Of nested views with nothing to focus in them, the inner is the stop, and at its end the
    /// outer goes on.</summary>
    [Fact]
    public void AtTheEndOfAnInnerView_TheOuterGoesOn()
    {
        var inner = View(Lines(30)).FlexShrink(0);
        var outer = ScrollView.Vertical().Width(300).Height(300).Children(inner, Lines(100));
        using var session = Show(outer);

        Assert.Same(inner, Tab(session));
        Press(session, KeyCode.End);
        Assert.True(inner.ScrollOffsetY > 0);
        Assert.Equal(0, outer.ScrollOffsetY);
        Press(session, KeyCode.PageDown);
        Assert.True(outer.ScrollOffsetY > 0);
    }

    /// <summary>A rebuild that puts a button in it does not send Tab back to the start of the window.</summary>
    [Fact]
    public void AViewKeepsTheFocus_WhenSomethingInItBecomesFocusable()
    {
        var content = Flex.Column().Children(Lines(100));
        var view = View(content);
        var after = Button.New("After");
        using var session = Show(Flex.Column().Children(Button.New("Before"), view, after));
        Tab(session);
        Assert.Same(view, Tab(session));

        var button = Button.New("Load more");
        content.AddChild(button);
        session.PumpFrames(2);
        Assert.Same(view, Focused(session));
        Assert.Same(button, Tab(session));
        Assert.Same(after, Tab(session));
        Press(session, KeyCode.Tab, KeyModifiers.Shift);
        Press(session, KeyCode.Tab, KeyModifiers.Shift);
        Assert.NotSame(view, Focused(session));   // the button scrolls it now
    }

    /// <summary>The user put the focus on the view to scroll it: a handler above, which moves the app's
    /// selection by the same keys, is not asked. Keys that do not scroll are not the view's.</summary>
    [Fact]
    public void TheKeysOfAFocusedViewAreItsOwn()
    {
        var heard = new List<KeyCode>();
        var view = View(Lines(100));
        var root = Flex.Column().Children(view);
        root.On<KeyDownEvent>(e => heard.Add(e.Key));
        using var session = Show(root);
        Assert.Same(view, Tab(session));
        heard.Clear();

        foreach (var key in new[] { KeyCode.Down, KeyCode.Up, KeyCode.Up, KeyCode.Enter }) Press(session, key);
        Press(session, KeyCode.Down, KeyModifiers.Ctrl);
        Assert.Equal([KeyCode.Enter, KeyCode.Down], heard);
        Assert.Equal(0, view.ScrollOffsetY);
    }

    // ── A key from inside ────────────────────────────────────────────────

    /// <summary>The wheel scrolls a disabled form, so its text is read with the keys too: nothing in it takes
    /// the focus, which leaves the view.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void ADisabledFormLongerThanItsView_IsAStop_AndTheKeysScrollIt(bool withItsView)
    {
        var name = TextInput.New("Ada");
        var form = Flex.Column(gap: 8).Children(name, Lines(100), Button.New("Save"));
        var view = View(form);
        var after = Button.New("After");
        using var session = Show(Flex.Column().Children(view, after));
        Assert.Same(name, Tab(session));
        session.Window.Window.SetFocus(null);

        (withItsView ? (Element)view : form).Enabled(false);
        Assert.Same(view, Tab(session));
        Press(session, KeyCode.Down);
        Assert.Equal(Notch, view.ScrollOffsetY);
        Press(session, KeyCode.Home);
        Assert.Equal(0f, view.ScrollOffsetY);
        Assert.Same(after, Tab(session));
        Assert.Same(view, Tab(session));
    }

    [Fact]
    public void AButtonDisabledWithTheFocusOnIt_LeavesThePageKeysToItsView()
    {
        var save = Button.New("Save");
        var view = View(save, Lines(100));
        var after = Button.New("After");
        using var session = Show(Flex.Column().Children(view, after));
        Assert.Same(save, Tab(session));
        save.Enabled(false);
        Press(session, KeyCode.PageDown);
        Assert.True(view.ScrollOffsetY > 0);
        Assert.Same(save, Focused(session));
        Assert.Same(after, Tab(session));
    }

    [Fact]
    public void AKeyNothingUsed_ScrollsTheViewTheFocusIsIn()
    {
        var button = Button.New("Top");
        var view = View(button, Lines(100));
        using var session = Show(view);
        Assert.Same(button, Tab(session));

        Press(session, KeyCode.Down);
        Assert.Equal(Notch, view.ScrollOffsetY);
        Press(session, KeyCode.End);
        Assert.Equal(view.ContentHeight - view.Layout.AbsoluteContentBox.Height, view.ScrollOffsetY, 0.5f);
        Assert.Same(button, Focused(session));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AKeyTheAppUsed_ScrollsNothing(bool handled, bool stopped)
    {
        var button = Button.New("Top");
        button.On<KeyDownEvent>(e => { e.Handled = handled; e.StopPropagation = stopped; });
        var view = View(button, Lines(100));
        using var session = Show(view);
        Tab(session);
        Press(session, KeyCode.PageDown);
        Assert.Equal(0, view.ScrollOffsetY);
    }

    /// <summary>A field's arrows are the caret's, also at the end of the text; the page keys do nothing in
    /// one line, and scroll.</summary>
    [Fact]
    public void InAField_OnlyThePageKeysScroll()
    {
        var field = TextInput.New("a");
        var view = View(field, Lines(100));
        using var session = Show(view);
        Assert.Same(field, Tab(session));
        foreach (var key in new[] { KeyCode.Down, KeyCode.End, KeyCode.Right }) Press(session, key);
        Assert.Equal(0, view.ScrollOffsetY);
        Press(session, KeyCode.PageDown);
        Assert.True(view.ScrollOffsetY > 0);
    }

    // ── Lists ────────────────────────────────────────────────────────────

    private static VirtualListElement<int> List() => VirtualListElement<int>.New().ItemHeight(20).Items(Enumerable.Range(0, 100).ToArray())
        .RenderWith(i => Text.New($"Row {i}")).Width(200).Height(100);

    [Fact]
    public void AListThatTakesNoFocus_IsAStop_AndScrollsByRows()
    {
        var list = List();
        using var session = Show(Flex.Column().Children(list));
        Assert.Same(list, Tab(session));
        Press(session, KeyCode.Down);
        Assert.Equal(20, list.ScrollOffsetY);
        Press(session, KeyCode.PageDown);
        Assert.Equal(100, list.ScrollOffsetY);
        Press(session, KeyCode.End);
        Assert.Equal(1900, list.ScrollOffsetY);
    }

    /// <summary>A palette's rows: its field has the keyboard, and the arrows there move the list's cursor.
    /// Also when the handler is above both.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListWithACursorTheAppMoves_IsNoStop(bool handler)
    {
        var field = TextInput.New("");
        var list = List().SelectedIndex(2);
        var root = Flex.Column().Children(field, list);
        if (handler) root.On<KeyDownEvent>(_ => { });
        using var session = Show(root);
        Assert.Same(field, Tab(session));
        Assert.Same(handler ? field : list, Tab(session));
        Press(session, KeyCode.PageDown);
        Assert.Equal(handler ? 0 : 80, list.ScrollOffsetY);
    }

    // ── A D-pad and a screen reader ──────────────────────────────────────

    /// <summary>The arrows are the only way out there: they scroll, and at the end move on.</summary>
    [Fact]
    public void OnADPad_AnArrowAtTheEndLeavesTheView()
    {
        var after = Button.New("After");
        var view = View(Lines(20));
        using var session = Show(Flex.Column().Children(view, after));
        session.Window.Window.ArrowKeysMoveFocus = true;
        view.Focus();
        session.PumpFrames(2);

        int presses = 0;
        for (; Focused(session) == view && presses < 20; presses++) Press(session, KeyCode.Down);
        Assert.Same(after, Focused(session));
        Assert.Equal(view.ContentHeight - view.Layout.AbsoluteContentBox.Height, view.ScrollOffsetY, 0.5f);
        Assert.True(presses > 1);
    }

    private sealed class Reader : IAccessibilityBridge
    {
        public AccessibilityNode? Focused;
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) { }
        public void NotifyFocusChanged(AccessibilityNode? focused) => Focused = focused;
    }

    /// <summary>A focusable node, or a reader does not follow the focus there. And the tree is not built
    /// again each time the view scrolls, as it is for an element that became focusable.</summary>
    [Fact]
    public void AScreenReaderIsToldOfTheFocus_AndNoTreeIsBuiltToScroll()
    {
        var view = View(Lines(100)).AccessibleName("Notes");
        using var session = HeadlessSession.Create(400, 500);
        var reader = session.Window.InstallAccessibilityBridge(new Reader());
        session.Application.SetRoot(Flex.Column().Children(Button.New("Before"), view));
        Settle();
        Tab(session);
        Assert.Same(view, Tab(session));
        Settle();
        Assert.Equal("Notes", reader.Focused?.Name);
        Assert.True(reader.Focused!.IsFocusable);

        var window = session.Window.Window;
        int built = window.AccessibilityTreesBuilt, inPlace = window.AccessibilityLayoutRefreshesInPlace;
        Press(session, KeyCode.PageDown);
        Settle();
        Assert.Equal(built, window.AccessibilityTreesBuilt);
        Assert.True(window.AccessibilityLayoutRefreshesInPlace > inPlace);

        void Settle() { for (int i = 0; i < 5; i++) session.PumpFrame(TimeSpan.FromMilliseconds(120)); }
    }
}
