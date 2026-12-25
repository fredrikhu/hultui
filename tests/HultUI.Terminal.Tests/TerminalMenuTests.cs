using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Headless;
using Xunit;

namespace HultUI.Terminal.Tests;

/// <summary>The way out of the terminal, its context menu from the pointer and the keyboard, and which of
/// those keys stay the program's (docs/plans/25, step 3.5a).</summary>
public class TerminalMenuTests
{
    private const string E = "\x1b";
    private const KeyModifiers CtrlShift = KeyModifiers.Ctrl | KeyModifiers.Shift;

    private static string Link(string url, string text) => $"{E}]8;;{url}{E}\\{text}{E}]8;;{E}\\";

    private static bool MenuOpen(Term t) => t.Window.OverlayContents.Count > 0;

    private static ContextMenuItem Item(Term t, string label) =>
        t.Element!.ContextMenuItems!().Single(i => i.Label == label);

    // ──── The way out ────

    /// <summary>Tab is the program's, so another key takes the focus on, whatever protocol the program
    /// speaks and whether it is there any more.</summary>
    [Theory]
    [InlineData("", TerminalConnectionTraits.None)]
    [InlineData("\x1b[>9u", TerminalConnectionTraits.None)]
    [InlineData("\x1b[?9001h", TerminalConnectionTraits.WantsWin32Input)]
    [InlineData("\x1b[?1049h\x1b[?1003h", TerminalConnectionTraits.None)]
    public void TheShortcut_TakesTheFocusOn_AndTabStaysTheProgrammes(string modes, TerminalConnectionTraits traits)
    {
        ButtonElement? after = null;
        using var t = Term.Shown(around: e => Flex.Column().Children(Button.New("Before"), e, after = Button.New("After")), traits: traits);
        t.Emit(modes);
        t.Settle();

        t.Window.PressKey(KeyCode.Tab);
        Assert.True(t.Element!.IsFocused);
        Assert.NotEqual("", t.Settle());

        t.Window.PressKey(KeyCode.L, CtrlShift);
        Assert.True(after!.IsFocused);
        Assert.Equal("", t.Settle());

        // Back in, and out backwards: Shift+Tab with the selection mode on.
        t.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Assert.True(t.Element.IsFocused);
        t.Window.PressKey(KeyCode.M, CtrlShift);
        t.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Assert.False(t.Element.IsFocused);
        Assert.False(after.IsFocused);
        Assert.Equal("", t.Settle());
    }

    [Fact]
    public void AnApplicationThatHasTheChord_KeepsIt()
    {
        ButtonElement? after = null;
        var heard = new List<KeyCode>();
        using var t = Term.Shown(around: e =>
        {
            var root = Flex.Column().Children(e, after = Button.New("After"));
            root.On<KeyDownEvent>(k => { heard.Add(k.Key); k.Handled = true; });
            return root;
        });
        t.Window.PressKey(KeyCode.L, CtrlShift);
        t.Window.PressKey(KeyCode.M, CtrlShift);
        Assert.Equal([KeyCode.L, KeyCode.M], heard);
        Assert.Equal((true, false), (t.Element!.IsFocused, t.Element.SelectionMode));
    }

    [Fact]
    public void TheShortcuts_CanBeOthers_ButNotTheTerminalsFixedOnes()
    {
        var keys = TerminalElement.Shortcuts;
        try
        {
            Assert.False(keys.Rebind("leave", new KeyChord(KeyCode.C, CtrlShift)));   // copy's
            Assert.True(keys.Rebind("leave", new KeyChord(KeyCode.F6)));

            ButtonElement? after = null;
            using var t = Term.Shown(around: e => Flex.Column().Children(e, after = Button.New("After")));
            AccessibilityClients.Force = true;
            var bridge = t.Window.InstallAccessibilityBridge();
            t.Session.PumpFrame();
            t.Session.PumpFrame(TerminalElement.ReaderArrives);
            Assert.Equal("Leave the terminal: F6, Selection mode: Ctrl+Shift+M", Assert.Single(bridge.Announcements).Text);
            Assert.Equal("F6", Item(t, "Leave the terminal").ShortcutHint);

            t.Window.PressKey(KeyCode.L, CtrlShift);
            Assert.True(t.Element!.IsFocused);
            Assert.Equal("\f", t.Settle());
            t.Window.PressKey(KeyCode.F6);
            Assert.True(after!.IsFocused);
        }
        finally
        {
            AccessibilityClients.Force = null;
            keys.Reset();
        }
    }

    // ──── Opening the menu ────

    [Theory]
    [InlineData(KeyCode.Menu, KeyModifiers.None)]
    [InlineData(KeyCode.F10, KeyModifiers.Shift)]
    public void TheMenuKeys_OpenTheMenu_AtThePrompt_AndSendNothing(KeyCode key, KeyModifiers modifiers)
    {
        using var t = Term.Shown();
        t.Emit("$ ");
        t.Window.PressKey(key, modifiers);
        t.Session.PumpFrame();
        Assert.True(MenuOpen(t));
        Assert.Equal("", t.Settle());
    }

    /// <summary>A program with the whole screen, and one that asked for every key (the kitty protocol's flag
    /// 8), gets Shift+F10. The Menu key was never sent to any, so it opens the menu; and so do both in the
    /// selection mode. Lesser kitty flags are a shell's at its prompt.</summary>
    [Theory]
    [InlineData("\x1b[?1049h", true)]
    [InlineData("\x1b[>8u", true)]
    [InlineData("\x1b[>1u", false)]
    public void AProgramThatHasTheScreen_OrAskedForEveryKey_GetsShiftF10(string modes, bool programs)
    {
        using var t = Term.Shown();
        t.Emit(modes);
        t.Window.PressKey(KeyCode.F10, KeyModifiers.Shift);
        t.Session.PumpFrame();
        Assert.Equal(!programs, MenuOpen(t));
        Assert.Equal(programs ? $"{E}[21;2~" : "", t.Settle());
        t.Window.PressKey(KeyCode.Escape);
        t.Settle();

        t.Window.PressKey(KeyCode.Menu);
        t.Session.PumpFrame();
        Assert.True(MenuOpen(t));
        t.Window.PressKey(KeyCode.Escape);
        t.Session.PumpFrame();

        t.Element!.SelectionMode = true;
        t.Window.PressKey(KeyCode.F10, KeyModifiers.Shift);
        t.Session.PumpFrame();
        Assert.True(MenuOpen(t));
        Assert.True(t.Element.SelectionMode);
        Assert.Equal("", t.Settle());
    }

    [Fact]
    public void ARightClick_OpensTheMenu_UnlessTheProgramTakesTheMouse()
    {
        using var t = Term.Shown();
        t.Emit("text");
        var (x, y) = t.CellCentre(1, 0);
        t.Window.Click(x, y, MouseButton.Right);
        t.Session.PumpFrame();
        Assert.True(MenuOpen(t));
        t.Window.PressKey(KeyCode.Escape);

        t.Emit($"{E}[?1000h{E}[?1006h");
        t.Window.Click(x, y, MouseButton.Right);
        t.Session.PumpFrame();
        Assert.False(MenuOpen(t));
        Assert.Equal($"{E}[<2;2;1M{E}[<2;2;1m", t.Settle());

        t.Window.Click(x, y, MouseButton.Right, KeyModifiers.Shift);
        t.Session.PumpFrame();
        Assert.True(MenuOpen(t));
        Assert.Equal("", t.Settle());
    }

    [Fact]
    public void AnAppsOwnMenu_OrNone_IsTheApps()
    {
        using var t = Term.Shown();
        int chosen = 0;
        t.Element!.ContextMenuItems = () => [new ContextMenuItem { Label = "The app's", Action = () => chosen++ }];
        t.Window.PressKey(KeyCode.Menu);
        t.Session.PumpFrame();
        t.Window.PressKey(KeyCode.Down);
        t.Window.PressKey(KeyCode.Enter);
        Assert.Equal(1, chosen);
        Assert.Equal("", t.Settle());

        t.Element.ContextMenuItems = null;
        t.Window.PressKey(KeyCode.F10, KeyModifiers.Shift);
        Assert.Equal($"{E}[21;2~", t.Settle());   // with no menu to open, the key is the program's
    }

    [Fact]
    public void ADisabledTerminal_OpensNoMenu()
    {
        using var t = Term.Shown();
        t.Element!.IsEnabled = false;
        t.Window.PressKey(KeyCode.Menu);
        var (x, y) = t.CellCentre(1, 0);
        t.Window.Click(x, y, MouseButton.Right);
        t.Session.PumpFrame();
        Assert.False(MenuOpen(t));
    }

    // ──── What is in it ────

    [Fact]
    public void TheMenu_DoesWhatTheKeysDo()
    {
        ButtonElement? after = null;
        using var t = Term.Shown(around: e => Flex.Column().Children(e, after = Button.New("After")));
        t.Emit("one two");
        Assert.True(Item(t, "Copy").IsDisabled);
        Assert.True(Item(t, "Paste").IsDisabled);   // nothing on the clipboard
        Assert.DoesNotContain(t.Element!.ContextMenuItems!(), i => i.Label is "Find" or "Open link");
        Assert.Equal(("Ctrl+Shift+C", "Ctrl+Shift+V", "Ctrl+Shift+M", "Ctrl+Shift+L"), (Item(t, "Copy").ShortcutHint,
            Item(t, "Paste").ShortcutHint, Item(t, "Selection mode").ShortcutHint, Item(t, "Leave the terminal").ShortcutHint));

        Item(t, "Select All").Action!();
        Item(t, "Copy").Action!();
        Assert.Equal("one two", t.Window.Window.Clipboard.GetText());
        Item(t, "Paste").Action!();
        Assert.Equal("one two", t.Expect("one two"));

        Item(t, "Selection mode").Action!();
        Assert.True(t.Element.SelectionMode);
        Assert.True(Item(t, "Selection mode").IsChecked);

        int found = 0;
        t.Element.FindRequested += () => found++;
        Item(t, "Find").Action!();
        Assert.Equal(1, found);

        Item(t, "Leave the terminal").Action!();
        Assert.True(after!.IsFocused);
        Assert.False(t.Element.SelectionMode);
    }

    [Fact]
    public void Paste_IsOff_OnceTheProgramHasEnded()
    {
        using var t = Term.Shown();
        t.Window.Window.Clipboard.SetText("text");
        Assert.False(Item(t, "Paste").IsDisabled);
        t.Connection.End(0);
        t.Session.PumpUntil(() => t.Controller.State == TerminalState.Exited, TimeSpan.FromSeconds(10));
        Assert.True(Item(t, "Paste").IsDisabled);
    }

    [Fact]
    public void ALink_IsOpenedFromTheMenu_UnderThePointer_AndByTheKeyboardFromAList()
    {
        using var t = Term.Shown();
        t.Emit("see " + Link("https://a.test/", "one") + " and " + Link("https://b.test/", "two") + "\r\n$ ");
        Assert.DoesNotContain(t.Element!.ContextMenuItems!(), i => i.Label == "Open link");   // nothing opens them

        var opened = new List<string>();
        t.Controller.LinkActivated += link => opened.Add(link.Url);
        var menu = Item(t, "Open link");
        Assert.Equal(["one", "two"], menu.Children!.Select(i => i.Label));
        menu.Children![1].Action!();

        // Under the pointer: that one, or none.
        RightClick(5, 0);
        Item(t, "Open link").Action!();
        RightClick(1, 0);
        Assert.DoesNotContain(t.Element.ContextMenuItems!(), i => i.Label == "Open link");
        t.Window.PressKey(KeyCode.Escape);   // the menu's

        // The one the selection mode is on.
        t.Window.PressKey(KeyCode.M, CtrlShift);
        t.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Item(t, "Open link").Action!();
        Assert.Equal(["https://b.test/", "https://a.test/", "https://b.test/"], opened);

        // A list of files can be all links: the newest few.
        t.Emit(string.Concat(Enumerable.Range(0, 100).Select(i => Link($"https://{i}.test/", $"{i}") + " ")));
        t.Window.PressKey(KeyCode.Escape);
        var newest = Item(t, "Open link").Children!;
        Assert.Equal((20, "99"), (newest.Count, newest[^1].Label));

        void RightClick(int column, int row)
        {
            var (x, y) = t.CellCentre(column, row);
            t.Window.Click(x, y, MouseButton.Right);
            t.Session.PumpFrame();
        }
    }

    /// <summary>Every word the terminal shows or says of its own is the app's language's.</summary>
    [Fact]
    public void ItsWords_AreInTheStringsTable()
    {
        var before = HultUIStrings.Current;
        try
        {
            Strings.Use(new Marked());
            using var t = Term.Shown(width: 1200, recording: true);
            AccessibilityClients.Force = true;
            var bridge = t.Window.InstallAccessibilityBridge();
            t.Element!.FindRequested += () => { };
            t.Controller.LinkActivated += _ => { };
            t.Emit(Link("https://a.test/", "«link»"));

            Assert.All(t.Element.ContextMenuItems!().Where(i => !i.IsSeparator), i => Assert.StartsWith("«", i.Label));
            Assert.All(TerminalElement.Shortcuts.All, s => Assert.StartsWith("«", s.Title));
            t.Session.PumpFrame(TerminalElement.ReaderArrives);
            Assert.StartsWith("«", bridge.Announcements[^1].Text);   // the keys
            bridge.ClearAnnouncements();
            t.Element.SelectionMode = true;
            t.Window.RenderLog.Clear();
            t.Session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
            Assert.Contains(t.Window.RenderLog.Named("DrawText"), o => o.Args.StartsWith("\"«keys»"));
            t.Element.SelectionMode = false;
            t.Session.PumpFrame();
            Assert.Equal(["«keys»", "«off»"], bridge.Announcements.Select(a => a.Text));
        }
        finally
        {
            Strings.Use(before);
            AccessibilityClients.Force = null;
        }
    }

    private sealed class Marked : HultUIStrings
    {
        public override string OpenLink => "«open»";
        public override string Copy => "«copy»";
        public override string Paste => "«paste»";
        public override string SelectAll => "«all»";
        public override string Find => "«find»";
        public override string SelectionMode => "«mode»";
        public override string SelectionModeKeys => "«keys»";
        public override string SelectionModeOff => "«off»";
        public override string LeaveTerminal => "«leave»";
        public override string Blinking => "«blinking»";
        public override string ScrollPageUp => "«up»";
        public override string ScrollPageDown => "«down»";
    }
}
