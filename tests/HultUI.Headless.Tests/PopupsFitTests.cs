using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Testing;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// Every popup in a small window: each part of it is in the window, or can be scrolled to by the wheel,
/// by a finger and by the keys (WCAG 1.4.4 and 1.4.10: text at 200 % halves the window). The page
/// menus and script dialogs of a web view are in WebViewPageUiTests.
/// </summary>
public class PopupsFitTests
{
    private const string LongText = "The branch has 14 commits that are on no other branch. They are kept for 30 days, and then nothing can bring them back.";

    private static List<ContextMenuItem> MenuItems(int more = 0)
    {
        List<ContextMenuItem> items =
        [
            new() { Label = "Copy the full path of the selected file", ShortcutHint = "Ctrl+Shift+C" },
            new() { Label = "Open with another application", Children = [new() { Label = "The application that opened it last time", ShortcutHint = "Enter" }, new() { Label = "Choose" }] },
            ContextMenuItem.Separator(),
            new() { Label = "Paste", IsDisabled = true },
        ];
        for (int i = 0; i < more; i++) items.Add(new ContextMenuItem { Label = $"Item {i + 1}", ShortcutHint = $"F{i + 1}" });
        return items;
    }

    /// <param name="Page">The page's control the popup belongs to.</param>
    /// <param name="Open">Opens the popup.</param>
    private sealed record Popup(Func<Element> Page, Action<HeadlessSession, Element> Open);

    private static Popup FromButton(Action<HeadlessSession, Element> open) => new(() => Button.New("Open"), open);

    private static Popup FromKeys(Func<Element> page, params KeyCode[] keys) => new(page, (session, _) =>
    {
        session.Window.PressKey(KeyCode.Tab);
        foreach (var key in keys) { session.Window.PressKey(key); session.PumpFrames(2); }
    });

    private static Popup PopoverOf(Func<Element> content, bool arrows = false) =>
        FromButton((_, button) => new Popover(content) { AccessibleName = "Filter", ArrowKeys = arrows }.Open(button));

    private static Popup DialogOf(Func<Theme, Element> panel) => FromButton((session, page) =>
    {
        _ = Dialog.Show<bool>(session.Window.Window, _ => panel(session.Application.Theme));
    });

    private static BoxElement Panel(Theme theme, params Element[] children) => Flex.Column(gap: 12).Padding(20)
        .Background(theme.Surface).BorderColor(theme.Border).BorderWidth(1).CornerRadius(12).Children(children);

    private static BoxElement Buttons() => Flex.Row(gap: 8).JustifyContent(JustifyContent.FlexEnd).FlexShrink(0)
        .Children(Button.New("Cancel", ButtonVariant.Secondary), Button.New("Save"));

    private static Element[] Lines(int count) => [.. Enumerable.Range(1, count).Select(i => Text.New($"Line {i} of what it says"))];

    private static void Palette(HeadlessSession session, int count)
    {
        var commands = Enumerable.Range(1, count).Select(i => new PaletteCommand($"Command {i}", () => { }) { Detail = "Does it" }).ToList();
        new CommandPalette(() => commands).Open(session.Window.Window);
    }

    private sealed class Form : Component
    {
        private readonly Theme _theme;
        public Form(Theme theme) => _theme = theme;
        public override Element Build() => Panel(_theme, Text.New("Connect"), Text.New("Address"), TextInput.New("example.org").Width(300),
            Text.New("User"), TextInput.New("me").Width(300), Checkbox.New(true, "Remember this address"), Buttons()).Width(360);
    }

    private static readonly Dictionary<string, Popup> Popups = new()
    {
        ["context menu"] = FromButton((s, _) => s.Window.Window.OpenContextMenu(MenuItems(), new Point(30, 30))),
        ["long context menu"] = FromButton((s, _) => s.Window.Window.OpenContextMenu(MenuItems(more: 14), new Point(30, 30))),
        ["submenu"] = FromButton((s, _) =>
        {
            s.Window.Window.OpenContextMenu(MenuItems(), new Point(30, 30));
            s.PumpFrame();
            foreach (var key in new[] { KeyCode.Down, KeyCode.Down, KeyCode.Right }) { s.Window.PressKey(key); s.PumpFrame(); }
            Assert.Equal(2, s.Window.OverlayContents.Count);
        }),
        ["menu bar's menu"] = new(() => new MenuBar([new("&File", MenuItems(more: 4)), new("&Edit", MenuItems())]).Mount(),
            (s, bar) => s.Window.Click(bar.WindowBorderBox.X + 14, bar.WindowBorderBox.Y + 10)),
        ["dropdown"] = FromKeys(() => Dropdown.New([.. Enumerable.Range(1, 12).Select(i => $"Choice {i} of the ones there are to choose from")], 0).AccessibleName("Size"), KeyCode.Enter),
        ["multi-select"] = FromKeys(() => MultiSelect.New([.. Enumerable.Range(1, 12).Select(i => $"Choice {i} of the ones there are to choose from")], [0]).AccessibleName("Sizes"), KeyCode.Enter),
        ["combo box"] = FromKeys(() =>
        {
            var combo = ComboBox.New("").AccessibleName("City").Width(160);
            combo.History = [.. Enumerable.Range(1, 12).Select(i => $"City {i}")];
            return combo;
        }, KeyCode.F4),
        ["date picker"] = FromKeys(() => DatePicker.New(new DateOnly(2026, 12, 22)).AccessibleName("From"), KeyCode.Down),
        ["colour picker"] = FromKeys(() => ColorPicker.New(Color.FromHex("#1E90FF")).AllowAlpha().AccessibleName("Accent"), KeyCode.Enter),
        ["popover"] = PopoverOf(() => Flex.Column(gap: 8).Children(Text.New("Show"), Checkbox.New(true, "Hidden files"), Checkbox.New(true, "System files"),
            Checkbox.New(false, "Files that another program has open right now"), Button.New("Reset"))),
        ["popover of text"] = PopoverOf(() => Flex.Column(gap: 8).Children(Lines(14))),
        ["popover with a wide field"] = PopoverOf(() => Flex.Column(gap: 8).Children(Text.New("Address"), TextInput.New("example.org").Width(300), Button.New("Save"))),
        ["popover of a fixed width"] = PopoverOf(() => Flex.Column(gap: 8).Width(300).Children([Text.New(LongText), .. Lines(4), Button.New("Done")])),
        ["popover with fixed rows"] = PopoverOf(() => Flex.Column().Width(300).Children([.. Enumerable.Range(1, 9).Select(i =>
            Box.New().Height(28).Children(Text.New($"Row {i}")).OnClick(_ => { }))])),
        ["popover the arrows walk"] = PopoverOf(() => Flex.Column(gap: 4).Children([.. Enumerable.Range(1, 9).Select(i => Button.New($"Choice {i}"))]), arrows: true),
        ["popover with a list"] = PopoverOf(() => Flex.Column(gap: 8).Children(Text.New("Recent"),
            ScrollView.Vertical().Height(180).Width(240).Children(Flex.Column().Children(Lines(16))), Button.New("Clear"))),
        ["confirm dialog"] = FromButton((s, page) => { _ = Dialog.Confirm(s.Window.Window, "Delete the branch?", LongText); }),
        ["alert dialog"] = FromButton((s, page) => { _ = Dialog.Alert(s.Window.Window, "Deleted", string.Join(' ', Enumerable.Repeat(LongText, 4))); }),
        ["dialog with a form"] = DialogOf(theme => new Form(theme).Mount()),
        ["dialog with a list"] = DialogOf(theme => Panel(theme, Text.New("Changes"),
            ScrollView.Vertical().Height(240).Children(Flex.Column().Children(Lines(20))), Buttons()).Width(420)),
        ["dialog with fixed rows"] = DialogOf(theme => Panel(theme, [.. Enumerable.Range(1, 10).Select(i => Box.New().Height(28).Children(Text.New($"Row {i}"))), Buttons()])),
        ["command palette"] = FromButton((s, _) => Palette(s, 12)),
        ["long command palette"] = FromButton((s, _) => new CommandPalette(() => [.. Enumerable.Range(1, 30).Select(i =>
            new PaletteCommand($"Command {i}", () => { }) { Group = "Repository", Keys = "Ctrl+Shift+P" })]) { MaxRows = 6 }.Open(s.Window.Window)),
    };

    public static TheoryData<string, int, int, By> Everything()
    {
        var data = new TheoryData<string, int, int, By>();
        foreach (string name in Popups.Keys)
            foreach (var (width, height) in PopupReach.Windows)
                foreach (var by in Enum.GetValues<By>()) data.Add(name, width, height, by);
        return data;
    }

    private static HeadlessSession Open(string name, int width, int height)
    {
        var popup = Popups[name];
        var session = HeadlessSession.Create(width, height, options: HeadlessOptions.Golden());
        session.Application.Theme = Theme.Light;
        var page = popup.Page();
        session.Window.SetRoot(Flex.Column().Padding(8).AlignItems(AlignItems.FlexStart).Background(Color.White).Children(page));
        session.PumpFrames(2);
        popup.Open(session, page);
        // Past a dialog's fade.
        for (int i = 0; i < 4; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
        Assert.NotEmpty(session.Window.OverlayContents);
        return session;
    }

    [Theory, MemberData(nameof(Everything))]
    public void EveryPart_IsInTheWindow_OrScrolledTo(string name, int width, int height, By by)
    {
        using var session = Open(name, width, height);
        string missing = PopupReach.Missing(session, by);
        Assert.True(missing.Length == 0, missing);
    }

    public static TheoryData<string> Names() => new(Popups.Keys);

    private static List<string> Boxes(HeadlessSession session)
    {
        var boxes = new List<string>();
        foreach (var root in session.Window.OverlayContents) Add(root);
        return boxes;

        void Add(Element element)
        {
            var box = element.WindowBorderBox;
            boxes.Add($"{element.GetType().Name} {box.X:0.##},{box.Y:0.##} {box.Width:0.##}x{box.Height:0.##}");
            // What is in a list or an area of the popup's own stays where it was scrolled to.
            if (element is not ScrollViewElement or PopupScrollElement)
                foreach (var child in element.Children) Add(child);
        }
    }

    /// <summary>Open while the window is made small, and large again: as if opened at each size.</summary>
    [Theory, MemberData(nameof(Names))]
    public void OpenWhileTheWindowShrinks_ItFitsAgain_AndHasItsSizeBackAfter(string name)
    {
        using var session = Open(name, 800, 600);
        var large = Boxes(session);

        foreach (var (width, height) in PopupReach.Windows)
        {
            session.Window.SetClientSize(width, height);
            session.PumpFrame();
            string missing = PopupReach.Missing(session, By.Wheel);
            Assert.True(missing.Length == 0, $"{width}x{height}: {missing}");
            session.Window.SetClientSize(800, 600);
            session.PumpFrames(2);
            Assert.Equal(large, Boxes(session));
        }
    }

    /// <summary>The focus, or the keyboard's place in a popup that keeps it: a menu's item, a day.</summary>
    [Theory, MemberData(nameof(Everywhere))]
    public void TabGoesThroughADialog_AndWhatHasTheFocusIsInSight(string name, int width, int height)
    {
        using var session = Open(name, width, height);
        var window = new Rect(0, 0, width, height);
        var first = session.Window.Window.FocusedElement;
        for (int i = 0; i < 12; i++)
        {
            Assert.True(InSight(), $"{session.Window.Window.FocusedElement!.GetType().Name} at {session.Window.Window.FocusedElement.WindowBorderBox}, tab {i}");
            session.Window.PressKey(KeyCode.Tab, i < 8 ? KeyModifiers.None : KeyModifiers.Shift);
            session.PumpFrames(2);
        }
        Assert.NotNull(first);

        // And in a window that shrinks on it.
        session.Window.SetClientSize(200, 120);
        session.PumpFrames(2);
        window = new Rect(0, 0, 200, 120);
        Assert.True(InSight(), "after the window shrank");

        bool InSight()
        {
            var element = session.Window.Window.FocusedElement!;
            var seen = window;
            for (var parent = element.Parent; parent is not null; parent = parent.Parent)
                if (parent is ScrollViewElement { ContentClip: { } clip } view)
                    seen = seen.Intersect(new Rect(clip.X - view.Layout.AbsoluteBorderBox.X + view.WindowBorderBox.X,
                        clip.Y - view.Layout.AbsoluteBorderBox.Y + view.WindowBorderBox.Y, clip.Width, clip.Height));
            var box = element.WindowBorderBox;
            return box.Y >= seen.Y - 0.5f && box.X >= seen.X - 0.5f && box.X < seen.Right
                && (box.Bottom <= seen.Bottom + 0.5f || box.Height > seen.Height);
        }
    }

    public static TheoryData<string, int, int> Everywhere()
    {
        var data = new TheoryData<string, int, int>();
        foreach (string name in new[] { "colour picker", "popover", "popover with a wide field", "popover the arrows walk", "confirm dialog", "dialog with a form", "dialog with a list", "long command palette" })
            foreach (var (width, height) in PopupReach.Windows) data.Add(name, width, height);
        return data;
    }

    /// <summary>The field is typed in while its list is open: the list is cut to the room beside it.</summary>
    [Theory]
    [InlineData(320, 256, 8)]
    [InlineData(400, 300, 8)]
    [InlineData(400, 300, 220)]
    public void AComboBoxsList_LeavesTheFieldInSight(int width, int height, int down)
    {
        var combo = ComboBox.New("").AccessibleName("City").Width(160);
        combo.History = [.. Enumerable.Range(1, 12).Select(i => $"City {i}")];
        using var session = Show(width, height, Flex.Column().Padding(new Thickness(down, 8, 0, 8)).AlignItems(AlignItems.FlexStart).Children(combo));
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.F4);
        session.PumpFrames(2);

        var list = Assert.Single(session.Window.OverlayContents).WindowBorderBox;
        var field = combo.WindowBorderBox;
        Assert.True(list.Y >= field.Bottom || list.Bottom <= field.Y, $"the list is at {list}, the field at {field}");
        Assert.True(list.Y >= PopupFit.Margin - 0.01f && list.Bottom <= height - PopupFit.Margin + 0.01f, $"the list is at {list}");
    }

    /// <summary>A label too long for the window ends before the shortcut or the arrow, with an ellipsis.</summary>
    [Theory]
    [InlineData(200, 120)]
    [InlineData(320, 256)]
    public void AMenusLabels_EndBeforeItsShortcuts(int width, int height)
    {
        using var session = HeadlessSession.Create(width, height, options: HeadlessOptions.DeterministicRecording());
        session.Window.SetRoot(Box.New());
        session.PumpFrame();
        session.Window.Window.OpenContextMenu(MenuItems(), new Point(30, 30));
        session.PumpFrame();
        session.Window.RenderLog.Clear();
        session.Window.OverlayContents[0].MarkPaintDirty();
        session.PumpFrame();

        foreach (var (label, after) in new[] { ("Copy the full path of the selected file", "Ctrl+Shift+C"), ("Open with another application", "▸") })
        {
            var (labelAt, labelOp) = Drawn(label);
            var (afterAt, _) = Drawn(after);
            Assert.True(labelAt.Right <= afterAt.X, $"{label} ends at {labelAt.Right}, and {after} starts at {afterAt.X}");
            Assert.True(labelAt.Width > 20f, $"{labelAt.Width} left for {label}");
            Assert.Contains("Ellipsis", labelOp);
            Assert.True(afterAt.Right <= width - PopupFit.Margin, $"{after} ends at {afterAt.Right}");
        }

        (Rect At, string Op) Drawn(string text)
        {
            string op = session.Window.RenderLog.Named("DrawText").Last(o => o.Args.StartsWith($"\"{text}\"", StringComparison.Ordinal)).Args;
            var n = System.Text.RegularExpressions.Regex.Matches(op[(text.Length + 2)..], @"-?\d+(\.\d+)?").Take(4).Select(m => float.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            return (new Rect(n[0], n[1], n[2], n[3]), op);
        }
    }

    public static TheoryData<int, int> Windows()
    {
        var data = new TheoryData<int, int>();
        foreach (var (width, height) in PopupReach.Windows) data.Add(width, height);
        return data;
    }

    /// <summary>A dialog whose list would be squeezed flat, so it scrolls as a whole: that takes two
    /// passes, and in the first of them there is nothing to scroll.</summary>
    [Fact]
    public void AnUpdateInAPopupThatScrolls_LeavesItWhereItWasScrolledTo()
    {
        using var session = Show(200, 120, Box.New());
        var status = Text.New("Saving");
        _ = Dialog.Show<bool>(session.Window.Window, _ => Panel(Theme.Light, Text.New("Log"), ScrollView.Vertical().Height(300).Children(status, Box.New().Height(280)), Buttons()));
        session.PumpFrames(2);
        var scrim = Assert.IsType<DialogScrimElement>(Assert.Single(session.Window.OverlayContents));
        scrim.ScrollOffsetY = 120f;
        session.PumpFrame();
        float at = scrim.ScrollOffsetY;
        Assert.Equal(120f, at, 0.01f);

        status.Content = LongText;   // laid out again
        session.PumpFrames(2);

        Assert.Equal(at, scrim.ScrollOffsetY, 0.01f);
    }

    /// <summary>The keyboard's place is the link, not the text around it (<see cref="LinkNodes"/>): Tab
    /// scrolls the popup to it, and a window that shrinks keeps it in view.</summary>
    [Fact]
    public void ALinkInAPopupThatScrolls_IsInSight_AsTabGetsToIt_AndInAWindowThatShrinks()
    {
        const string first = "first link", last = "last link";
        string text = string.Join('\n', Enumerable.Range(1, 40).Select(i => i is 2 ? first : i is 40 ? last : $"Line {i}"));
        var label = Text.New(text).Links(
            [new TextLink(text.IndexOf(first), first.Length, first), new TextLink(text.IndexOf(last), last.Length, last)], _ => { });
        var button = Button.New("Open");
        using var session = Show(400, 300, Flex.Column().AlignItems(AlignItems.FlexStart).Children(button));
        new Popover(() => label).Open(button);
        session.PumpFrames(2);
        Assert.Equal(first, LinkNodes.Of(label)!.CurrentTarget);
        Assert.True(InSight(300), "the first link, as it opens");

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        Assert.Equal(last, LinkNodes.Of(label)!.CurrentTarget);
        Assert.True(InSight(300), "the last link, after Tab");

        session.Window.SetClientSize(200, 120);
        session.PumpFrames(2);
        Assert.Equal(last, LinkNodes.Of(label)!.CurrentTarget);
        Assert.True(InSight(120), "the last link, after the window shrank");

        bool InSight(float height)
        {
            var links = LinkNodes.Of(label)!;
            var link = links.BoxOf(links.Current)!.Value;
            // Where the popup's scrolling put it; the popup ends 8 from the edge of the window.
            float top = link.Y - label.Layout.AbsoluteBorderBox.Y + label.WindowBorderBox.Y;
            return top >= 8f && top + link.Height <= height - 8f;
        }
    }

    // ── What does not scroll ──

    private static HeadlessSession Show(int width, int height, Element page)
    {
        var session = HeadlessSession.Create(width, height, options: HeadlessOptions.Golden());
        session.Application.Theme = Theme.Light;
        session.Window.SetRoot(page);
        session.PumpFrames(2);
        return session;
    }

    [Theory, MemberData(nameof(Windows))]
    public void ATooltip_IsInTheWindow_ItsTextWrapped_AndCutWhereThereIsNoRoom(int width, int height)
    {
        foreach (int times in new[] { 1, 12 })
        {
            using var session = Show(width, height, Flex.Column().Padding(8).AlignItems(AlignItems.FlexStart)
                .Children(Button.New("Delete").Tooltip(string.Join(' ', Enumerable.Repeat(LongText, times)))));
            session.Window.MoveMouse(30, 20);
            session.PumpFrame(TimeSpan.FromSeconds(1));
            session.PumpFrame();

            Assert.Equal("", PopupReach.Outside(session));
            var tip = Assert.Single(session.Window.OverlayContents).WindowBorderBox;
            Assert.True(tip.Width <= width - 2 * PopupFit.Margin + 0.01f && tip.Height <= height - 2 * PopupFit.Margin + 0.01f, $"the tooltip is at {tip}");
        }
    }

    [Theory, MemberData(nameof(Windows))]
    [InlineData(120, 160)]   // narrower than its items: on two rows
    public void TheBarOverAFingersSelection_IsInTheWindow_WhereverTheFieldIs(int width, int height)
    {
        foreach (float down in new[] { 0f, height / 2f - 20f, height - 50f })
        {
            var field = TextInput.New("alpha bravo").AccessibleName("Name").Width(100);
            using var session = Show(width, height, Flex.Column().Padding(new Thickness(8 + down, 8, 0, 8)).AlignItems(AlignItems.FlexStart).Children(field));
            session.Window.Clipboard.SetText("charlie");
            var box = field.WindowBorderBox;
            session.Window.TouchDown(1, box.X + 14, box.Y + box.Height / 2);
            session.PumpFrame(TimeSpan.FromSeconds(HultUI.Window.LongPressSeconds + 0.1));
            session.Window.TouchUp(1);
            session.PumpFrame();

            Assert.NotNull(session.Window.Window.TouchEditBar);
            Assert.Equal("", PopupReach.Outside(session));
        }
    }

    [Theory, MemberData(nameof(Windows))]
    public void AToast_IsInTheWindow(int width, int height)
    {
        ToastHost toasts = null!;
        var page = new Page(() => Box.New().Width(Dimension.Percent(100)).Height(Dimension.Percent(100)).Children(toasts.Build() is { } toast ? [toast] : []));
        toasts = new ToastHost(page.Refresh);
        using var session = Show(width, height, page.Mount());
        toasts.Flash("The file could not be saved, because another program has it open", ToastSeverity.Error, ("Try again", () => { }));
        for (int i = 0; i < 4; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));

        Assert.Equal("", PopupReach.Outside(session, () => [session.Window.Window.Root!]));
    }

    /// <summary>The same window, with everything in it twice as large.</summary>
    [Theory, MemberData(nameof(Names))]
    public void OpenWhileTheTextGrowsTo200Percent_ItFitsAgain(string name)
    {
        using var session = Open(name, 800, 600);
        session.Window.Window.UserScale = 2f;
        session.PumpFrames(2);
        Assert.Equal((400f, 300f), (session.Window.Window.PlatformWindow.LayoutWidth, session.Window.Window.PlatformWindow.LayoutHeight));
        Assert.Equal("", PopupReach.Missing(session, By.Wheel));
    }

    [Fact]
    public void AToastsOwnWidth_IsBackWhenTheWindowIsWideAgain()
    {
        var toast = new ToastElement { Message = "Saved", ActionLabel = "Undo" };
        toast.Box.Width = Dimension.Px(300);
        using var session = Show(640, 300, Flex.Column().AlignItems(AlignItems.Center).Children(toast));
        Assert.Equal(300f, toast.Layout.Width);

        session.Window.SetClientSize(200, 300);
        session.PumpFrames(3);
        Assert.True(toast.Layout.Width <= 200f, $"{toast.Layout.Width} wide");

        session.Window.SetClientSize(640, 300);
        session.PumpFrames(3);
        Assert.Equal(300f, toast.Layout.Width);
    }

    [Theory, MemberData(nameof(Windows))]
    public void TheFindBar_IsInTheWindow(int width, int height)
    {
        FindBar find = null!;
        var page = new Page(() => Flex.Column().Children(find.IsOpen ? [find.Build()] : []));
        find = new FindBar(page.Refresh);
        page.AfterBuild = find.Service;
        find.Search.Bind(1, 1, (_, _) => "text");
        using var session = Show(width, height, page.Mount());
        find.Open();
        find.Search.SetQuery("t");
        session.PumpFrames(3);
        Assert.Equal("", PopupReach.Outside(session, () => [session.Window.Window.Root!]));

        // What is wrong with a pattern is longer than the count, and the bar goes on as it did after.
        find.Search.SetRegex(true);
        find.Search.SetQuery("(");
        session.PumpFrames(3);
        Assert.True(FindBar.Status(find.Search).Length > 10);
        Assert.Equal("", PopupReach.Outside(session, () => [session.Window.Window.Root!]));
    }

    private sealed class Page(Func<Element> build) : Component
    {
        public Action? AfterBuild;
        public void Refresh() => MarkDirty();
        public override Element Build() => build();
        protected internal override void OnAfterBuild() => AfterBuild?.Invoke();
    }
}
