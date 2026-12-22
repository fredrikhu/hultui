using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// The text HultUI shows and says by itself comes from <see cref="HultUIStrings"/> (plan 25, step 1.3a).
/// Every built-in control that has some is shown in a made-up language (<see cref="MarkedStrings"/>) and
/// used, and all that was drawn, named, described and announced must carry its marks.
/// </summary>
public sealed partial class StringsTests
{
    // ── The gallery ──

    /// <summary>A scene on screen: what it drew and told a reader from its first frame on.</summary>
    private sealed class Scene : IDisposable
    {
        public readonly HeadlessSession Session;
        public readonly HeadlessAccessibilityBridge Bridge;
        public readonly HashSet<string> Seen = [];
        public HeadlessWindow Window => Session.Window;

        public Scene()
        {
            Session = HeadlessSession.Create(1200, 900, options: HeadlessOptions.DeterministicRecording());
            Bridge = Window.InstallAccessibilityBridge();
            AccessibilityClients.Force = true;
        }

        public T Show<T>(T root) where T : Element
        {
            Window.SetRoot(root);
            Look();
            return root;
        }

        /// <summary>Two frames, and what is on screen after them.</summary>
        public void Look()
        {
            Window.Window.Root?.MarkPaintDirty();
            Next();
        }

        /// <summary>The same with only what changed drawn again.</summary>
        public void Next()
        {
            Window.RenderLog.Clear();
            Session.PumpFrames(2);
            Seen.UnionWith(OnScreen());
        }

        /// <summary>The lines of text the last frames drew, each with its place and its look.</summary>
        public SortedSet<string> Lines() => new(Window.RenderLog.Ops.Where(op => Quoted().IsMatch(op.Args)).Select(op => op.Name + " " + op.Args),
            StringComparer.Ordinal);

        /// <summary>The text on screen now, drawn or told to the reader's bridge.</summary>
        public SortedSet<string> OnScreen()
        {
            var texts = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var op in Window.RenderLog.Ops)
                if (Quoted().Match(op.Args) is { Success: true } quoted) texts.Add("drawn: " + quoted.Groups[1].Value);
            foreach (var node in Walk(Bridge.CurrentTree!))
                foreach (var text in NodeTexts)
                    if (text.GetValue(node) is string { Length: > 0 } said) texts.Add($"{text.Name}: {said}");
            return texts;
        }

        public void Menu(Element target)
        {
            Window.RightClick(target);
            Look();
            Assert.NotEmpty(Window.OverlayContents.OfType<ContextMenuElement>());
        }

        public void Key(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Look();
        }

        public void Dispose()
        {
            foreach (var said in Bridge.Announcements) Seen.Add("announced: " + said.Text);
            AccessibilityClients.Force = null;
            Session.Dispose();
        }

        private static readonly PropertyInfo[] NodeTexts = [.. typeof(AccessibilityNode).GetProperties()
            .Where(p => p.PropertyType == typeof(string) && p.Name is not nameof(AccessibilityNode.AutomationId))];

        private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode n) => n.Children.SelectMany(Walk).Prepend(n);
    }

    [GeneratedRegex("""^"((?:\\.|[^"\\])*)" """)]
    private static partial Regex Quoted();

    /// <summary>The app's own text carries the marks too, so that only the framework's can lack them.</summary>
    private static string App(string text) => $"«{text}»";

    /// <summary>A culture whose words are the app's, with no words for before and after noon.</summary>
    private static CultureInfo Culture()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        var dates = culture.DateTimeFormat;
        dates.MonthNames = dates.MonthGenitiveNames = dates.AbbreviatedMonthNames = dates.AbbreviatedMonthGenitiveNames =
            [.. Enumerable.Range(1, 12).Select(i => App("m" + i)), ""];
        dates.DayNames = dates.AbbreviatedDayNames = dates.ShortestDayNames = [.. Enumerable.Range(1, 7).Select(i => App("d" + i))];
        dates.AMDesignator = dates.PMDesignator = "";
        return culture;
    }

    /// <summary>A component around what it is told to build.</summary>
    private sealed class Page(Func<Page, Element> build) : Component
    {
        public void Refresh() => MarkDirty();
        public Action? AfterBuild;
        public override Element Build() => build(this);
        protected internal override void OnAfterBuild() => AfterBuild?.Invoke();
    }

    // What stays on screen as it is: these also change language while they are shown.
    private static readonly Dictionary<string, Action<Scene>> Standing = new()
    {
        ["fields"] = scene => scene.Show(Flex.Column(gap: 8).Children(
            DropdownElement.New([App("one")]),
            DatePickerElement.New(),
            TimePickerElement.New(),
            Noon(9), Noon(15),
            Calendar(),
            Spinner.New(),
            new SplitterHandleElement())),
        ["toasts"] = scene => scene.Show(Flex.Column(gap: 8).Children(
            [.. new[] { ToastSeverity.Success, ToastSeverity.Warning, ToastSeverity.Error }.Select(severity =>
            {
                var toast = ToastElement.New(App("saved"), severity);
                toast.ActionLabel = App("undo");
                toast.OnClose = () => { };
                return toast;
            })])),
        ["tabs"] = scene => scene.Show(Box.New().Width(400).Height(200).Children(TabStrip().FlexGrow(1))),
        ["find bar"] = scene =>
        {
            var text = Enumerable.Range(0, 3).Select(i => App("n") + i).ToArray();
            var (find, page) = Find(text);
            scene.Show(page.Mount());
            find.Open();
            find.Search.SetQuery(App("n"));
            scene.Look();
        },
        ["find bar, bad pattern"] = scene =>
        {
            var (find, page) = Find(["(x"]);
            scene.Show(page.Mount());
            find.Open();
            find.Search.ToggleRegex();
            find.Search.SetQuery("(");
            scene.Look();
        },
        ["toolbar"] = scene =>
        {
            var editor = new Ref<RichTextEditorElement>();
            Page page = null!;
            RichTextToolbar bar = new(editor, () => page.Refresh()) { Commands = [.. Enum.GetValues<RichTextCommand>().Cast<RichTextCommand?>()] };
            page = new Page(_ =>
            {
                var built = bar.Build();
                return Flex.Column().Children(built, RichTextEditor.New(Doc(RichBlock.Paragraph(App("text")))).Height(200).WithRef(editor));
            });
            scene.Show(page.Mount());
        },
        ["sorted table"] = scene => scene.Show(Sorted().Mount()),
        ["the command palette, open"] = scene =>
        {
            scene.Show(Box.New());
            Palette(scene);
        },
        ["picture"] = scene =>
        {
            var editor = RichTextEditor.New(Doc(RichBlock.Paragraph(App("text")), Picture())).Width(400).Height(300);
            editor.ImageResolver = _ => new Unloaded();
            scene.Show(editor);
        },
    };

    // What is opened, pressed or said.
    private static readonly Dictionary<string, Action<Scene>> Passing = new()
    {
        ["the date picker's calendar"] = scene =>
        {
            var picker = scene.Show(DatePickerElement.New());
            picker.Culture = Culture();
            picker.OpenPopup();
            scene.Look();
        },
        ["the text controls' menus"] = scene =>
        {
            var (field, area, label) = (TextInput.New(App("text")).Width(200), TextArea.New(App("text")).Width(200).Height(60), TextB.New(App("text")).Selectable());
            scene.Show(Flex.Column(gap: 300).Children(field, area, label));
            foreach (var target in new Element[] { field, area, label })
            {
                scene.Menu(target);
                scene.Key(KeyCode.Escape);
            }
        },
        ["the rich text editor's menus"] = scene =>
        {
            var link = RichBlock.Paragraph(App("text"), new RichSpan(0, 6, RichMarks.None with { Link = "https://a" }));
            var editor = RichTextEditor.New(Doc(link)).Width(400).Height(300);
            editor.LinkActivated = _ => { };
            editor.ImageRequested = () => { };
            scene.Show(editor);
            editor.Focus();
            editor.State.Select(new RichPosition(0, 2), new RichPosition(0, 2));
            scene.Key(KeyCode.Menu);
            scene.Key(KeyCode.Escape);

            editor.Document = Doc(RichBlock.Paragraph(App("text")));
            editor.State.Select(editor.State.Document.End, editor.State.Document.End);
            editor.State.InsertTable();
            scene.Key(KeyCode.Menu);
            var align = ((IReadOnlyList<ContextMenuItem>)editor.ContextMenuItems!()).Single(item => item.HasChildren);
            foreach (var item in align.Children!) scene.Seen.Add("menu: " + item.Label);
            scene.Key(KeyCode.Escape);

            editor.Document = Doc(Picture());
            editor.State.SelectAll();
            scene.Key(KeyCode.Menu);
        },
        ["the bar over a finger's selection"] = scene =>
        {
            var link = RichBlock.Paragraph(App("text"), new RichSpan(0, 6, RichMarks.None with { Link = "https://a" }));
            var editor = RichTextEditor.New(Doc(link)).Width(400).Height(300);
            editor.LinkActivated = _ => { };
            scene.Show(Box.New().Padding(100).Children(editor));
            scene.Window.Clipboard.SetText(App("copied"));
            var caret = editor.CaretBounds(new RichPosition(0, 3));
            scene.Window.TouchDown(1, caret.X, caret.Y + caret.Height / 2);
            scene.Session.PumpFrame(TimeSpan.FromSeconds(HultUI.Window.LongPressSeconds + 0.1));
            scene.Window.TouchUp(1);
            scene.Look();
            var bar = scene.Window.Window.TouchEditBar!;
            Assert.Equal(5, bar.Children.Count);   // cut, copy, paste, select all and more
        },
        ["dialogs"] = scene =>
        {
            scene.Show(Box.New());
            _ = Dialog.Confirm(scene.Window.Window, App("title"), App("question"));
            scene.Look();
            scene.Key(KeyCode.Escape);
            _ = Dialog.Alert(scene.Window.Window, App("title"), App("news"));
            scene.Look();
        },
        ["a spinner, said"] = scene =>
        {
            scene.Show(Spinner.New());
            scene.Session.PumpFrame(TimeSpan.FromSeconds(1.1));
            Assert.NotEmpty(scene.Bridge.Announcements);
        },
        ["a tab moved by the keyboard"] = scene =>
        {
            var names = new List<string> { App("a"), App("b"), App("c") };
            Page page = null!;
            page = new Page(_ => names.Aggregate(Tabs.New().OnTabMoved((from, to) =>
            {
                (names[from], names[to]) = (names[to], names[from]);
                page.Refresh();
            }), (tabs, name) => tabs.Tab(new TabItem { Key = name, Label = name, Content = () => Box.New() })));
            scene.Show(page.Mount());
            scene.Key(KeyCode.Tab);
            scene.Key(KeyCode.PageDown, KeyModifiers.Ctrl | KeyModifiers.Shift);
            Assert.NotEmpty(scene.Bridge.Announcements);
        },
        ["the find bar's counts"] = scene =>
        {
            var (find, page) = Find([new string('«', 40) + "!"]);
            scene.Show(page.Mount());
            find.Open();
            scene.Look();
            find.Search.SetQuery(App("nowhere"));
            scene.Look();
            find.Search.ToggleRegex();
            find.Search.SetQuery("(«+)+$");
            scene.Look();
            Assert.NotNull(find.Search.Error);
        },
        ["the command palette"] = scene =>
        {
            scene.Show(Box.New());
            new CommandPalette(() => []).Open(scene.Window.Window);
            scene.Look();
            scene.Key(KeyCode.Escape);
            var palette = Palette(scene);
            palette.Query = "?!";
            scene.Look();
        },
        ["a table's sort, said"] = scene =>
        {
            var page = Sorted();
            scene.Show(page.Mount());
            foreach (var (column, keys) in new[] { ("size", KeyModifiers.None), ("name", KeyModifiers.Shift), ("name", KeyModifiers.Shift), ("name", KeyModifiers.Shift) })
            {
                var header = scene.Window.FindByAutomationId("column-" + column)!;
                scene.Window.Click(header.Element, modifiers: keys);
                scene.Look();
            }
            page.Unsort();
            scene.Window.Click(scene.Window.FindByAutomationId("column-name")!.Element);
            scene.Look();
            Assert.NotEmpty(scene.Bridge.Announcements);
        },
        ["the toolbar's boxes, and what it says it did"] = scene =>
        {
            var editor = new Ref<RichTextEditorElement>();
            Page page = null!;
            RichTextToolbar bar = new(editor, () => page.Refresh()) { Commands = [.. Enum.GetValues<RichTextCommand>().Cast<RichTextCommand?>()] };
            var text = Doc(RichBlock.Paragraph(App("text")));   // one: another would replace what was edited
            page = new Page(_ => Flex.Column().Children(bar.Build(), RichTextEditor.New(text).Height(400).WithRef(editor)));
            scene.Show(page.Mount());
            page.Refresh();
            scene.Look();
            editor.Current!.State.SelectAll();
            foreach (var command in new[] { "bold", "clearformatting", "rule", "undo", "redo", "bulletlist", "indent", "outdent", "table" })
            {
                scene.Window.FindByAutomationId("richtext-" + command)!.Click();
                scene.Look();
            }
            bar.OpenLinkEditor();
            scene.Look();
            scene.Key(KeyCode.Escape);
            editor.Current!.Document = Doc(RichBlock.Paragraph(App("text")));
            bar.OpenPictureEditor();
            scene.Look();
            scene.Key(KeyCode.Escape);
            editor.Current!.Document = Doc(Picture());
            editor.Current!.State.SelectAll();
            bar.OpenPictureEditor();
            scene.Look();
        },
        ["formatting by the keyboard, said"] = scene =>
        {
            var editor = scene.Show(RichTextEditor.New(Doc(RichBlock.Paragraph(App("text")))).Width(400).Height(300));
            editor.Focus();
            editor.State.SelectAll();
            foreach (var key in new[] { KeyCode.B, KeyCode.B, KeyCode.I, KeyCode.U, KeyCode.E }) scene.Key(key, KeyModifiers.Ctrl);
            scene.Key(KeyCode.X, KeyModifiers.Ctrl | KeyModifiers.Shift);
            foreach (var key in new[] { KeyCode.Digit2, KeyCode.Digit0 }) scene.Key(key, KeyModifiers.Ctrl | KeyModifiers.Alt);
            foreach (var key in new[] { KeyCode.Digit7, KeyCode.Digit8, KeyCode.Digit9 }) scene.Key(key, KeyModifiers.Ctrl | KeyModifiers.Shift);
        },
        ["the system"] = scene =>
        {
            scene.Seen.Add("channel: " + new NotificationSetup { AppId = "a", DisplayName = "b" }.ChannelName);
            scene.Seen.Add("action: " + LinuxNotifier.Actions(new SystemNotification("t", App("title"), App("body")))[1]);
            if (CredentialStore.DefaultName is { } store) scene.Seen.Add("store: " + store);
            DesktopEntry Program(string exec) =>
                DesktopEntry.Parse($"[Desktop Entry]\nType=Application\nName={App("Reel")}\n{exec}", "reel.desktop", "reel.desktop", null)!;
            scene.Seen.Add("start: " + Program("").Launch([]));
            // The reason is the system's own words, so only that the sentence is ours is checked.
            Assert.StartsWith("«Couldn't start «Reel»", Program("Exec=/no/such/program-of-ours\n").Launch([]));
        },
    };

    /// <summary>Strings no scene reaches, each because it needs a system that is another way.</summary>
    private static readonly string[] Elsewhere =
    [
        nameof(HultUIStrings.WindowsCredentialManager), nameof(HultUIStrings.DesktopKeyring), nameof(HultUIStrings.DeviceSecureStorage),
        nameof(HultUIStrings.ProgramNotInstalled), nameof(HultUIStrings.OtherSettingWins), nameof(HultUIStrings.SystemSettingWins),
        nameof(HultUIStrings.DefaultNotSaved), nameof(HultUIStrings.ProgramNeedsTerminal), nameof(HultUIStrings.NothingOpensFiles),
    ];

    /// <summary>The palette open with more commands than it shows.</summary>
    private static CommandPalette Palette(Scene scene)
    {
        var palette = new CommandPalette(() => Enumerable.Range(0, 9).Select(i => new PaletteCommand(App("do") + i, () => { }))) { MaxRows = 3 };
        palette.Open(scene.Window.Window);
        scene.Look();
        return palette;
    }

    private static TimePickerElement Noon(int hour)
    {
        var picker = TimePickerElement.New(new TimeOnly(hour, 0));
        picker.Culture = Culture();
        picker.Use12Hour = true;
        return picker;
    }

    private static CalendarElement Calendar()
    {
        var calendar = CalendarElement.New();
        calendar.Culture = Culture();
        return calendar;
    }

    private static TabsElement TabStrip()
    {
        var tabs = Tabs.New().StripOverflow(TabStripOverflow.Scroll).LabelWidth(40, 120).OnNewTab(() => { });
        for (int i = 0; i < 20; i++)
            tabs.Tab(new TabItem { Key = "t" + i, Label = App("tab") + i, Content = () => TextB.New(App("page")), OnClose = () => { } });
        return tabs;
    }

    private static (FindBar, Page) Find(string[] lines)
    {
        FindBar find = null!;
        var page = new Page(_ => Flex.Column().Children(find.IsOpen ? find.Build() : Box.New(), Box.New()));
        find = new FindBar(page.Refresh) { LetterKeys = true };
        page.AfterBuild = find.Service;
        find.Search.Bind(lines.Length, 1, (line, _) => lines[line]);
        return (find, page);
    }

    private sealed record Entry(string Name, int Size);

    private sealed class SortedPage : Component
    {
        private readonly TableView<Entry> _table;
        public SortedPage()
        {
            _table = new TableView<Entry>(
            [
                new TableColumn<Entry> { Id = "name", Header = App("name"), Fill = 1, CanSort = true, Text = e => e.Name },
                new TableColumn<Entry> { Id = "size", Header = App("size"), Width = 200, CanSort = true, Text = e => $"{e.Size}" },
            ], MarkDirty) { SortMode = TableSortMode.External };
            _table.SortRequested = request => _table.SetSortKeys(request.Suggested);
            _table.SetSortKeys([new TableSortKey("name", SortDirection.Ascending), new TableSortKey("size", SortDirection.Descending)]);
        }
        public void Unsort() => _table.SortRequested = _ => _table.SetSortKeys([]);
        public override Element Build() => Flex.Column(gap: 0).Children(_table.Header(), _table.Body([new(App("a"), 1)]).FlexGrow(1));
    }

    private static SortedPage Sorted() => new();

    private static RichBlock Picture() => RichBlock.Picture(new RichImage("«p.png»"));

    private static RichDocument Doc(params RichBlock[] blocks) => new(blocks);

    private sealed class Unloaded : HultUI.Core.Rendering.IImageSource
    {
        public Size IntrinsicSize => default;
        public bool IsLoaded => false;
        public string? AlternateText => null;
    }

    // ── What must hold ──

    public static TheoryData<string> Scenes => [.. Standing.Keys, .. Passing.Keys];
    public static TheoryData<string> StandingScenes => [.. Standing.Keys];

    private static HashSet<string> Play(string name)
    {
        var scene = new Scene();
        using (scene) (Standing.GetValueOrDefault(name) ?? Passing[name])(scene);
        return scene.Seen;
    }

    [Theory, MemberData(nameof(Scenes))]
    public void EverythingAControlShowsOrSays_IsInTheAppsLanguage(string name)
    {
        using var _ = MarkedStrings.Use();
        Assert.Empty(Play(name).Where(text => MarkedStrings.Unmarked(text[(text.IndexOf(": ", StringComparison.Ordinal) + 2)..]) is not null));
    }

    [Fact]
    public void EveryString_IsShownSomewhere()
    {
        using var _ = MarkedStrings.Use();
        foreach (var name in Standing.Keys.Concat(Passing.Keys)) Play(name);
        Assert.Equal("", string.Join(", ", MarkedStrings.Members.Except(MarkedStrings.Asked).Except(Elsewhere)));
    }

    /// <summary>The language changed while the control was on screen, and back: it then shows and says
    /// what one made in that language does, in the same places.</summary>
    [Theory, MemberData(nameof(StandingScenes))]
    public void AControlOnScreen_ChangesLanguage(string name)
    {
        var english = Made();
        (SortedSet<string> Texts, SortedSet<string> Lines) marked;
        using (MarkedStrings.Use()) marked = Made();
        Assert.NotEqual(english.Texts, marked.Texts);

        using var scene = new Scene();
        Standing[name](scene);
        using (MarkedStrings.Use())
        {
            scene.Next();
            Assert.Equal(marked.Texts, scene.OnScreen());
            Assert.Equal(marked.Lines, scene.Lines());
        }
        scene.Next();
        Assert.Equal(english.Texts, scene.OnScreen());
        Assert.Equal(english.Lines, scene.Lines());

        (SortedSet<string> Texts, SortedSet<string> Lines) Made()
        {
            using var made = new Scene();
            Standing[name](made);
            made.Look();
            return (made.OnScreen(), made.Lines());
        }
    }

    /// <summary>A root that is swapped out while the language changes takes the new words when it is back.</summary>
    [Fact]
    public void ARootAwayWhileTheLanguageChanged_HasItWhenItIsBack()
    {
        using var scene = new Scene();
        var toast = ToastElement.New(App("saved"), ToastSeverity.Success);
        toast.ActionLabel = App("undo");
        toast.OnClose = () => { };
        var root = scene.Show(Box.New().Children(toast));
        Assert.Contains("Name: Close", scene.OnScreen());
        scene.Show(Box.New());

        using (MarkedStrings.Use())
        {
            scene.Show(root);
            Assert.Contains("Name: «Close»", scene.OnScreen());
            Assert.DoesNotContain("Name: Close", scene.OnScreen());
        }
    }

    /// <summary>A control in an open dialog changes with the rest: overlays are outside the root's tree.</summary>
    [Fact]
    public void AControlInAnOpenDialog_ChangesLanguage()
    {
        using var scene = new Scene();
        scene.Show(Box.New());
        var toast = ToastElement.New(App("saved"), ToastSeverity.Success);
        _ = Dialog.Show<bool>(scene.Window.Window, _ => toast);
        scene.Look();
        Assert.Contains("Name: Success", scene.OnScreen());

        using (MarkedStrings.Use())
        {
            scene.Next();
            Assert.Contains("Name: «Success»", scene.OnScreen());
        }
    }

    /// <summary>A reader may hold the text of a document with a picture while the language changes: that
    /// text keeps the word its offsets were counted with, and the next one has the new word.</summary>
    [Fact]
    public void ADocumentsText_KeepsItsWords_AndTheNextHasTheNewOnes()
    {
        using var scene = new Scene();
        var editor = scene.Show(RichTextEditor.New(Doc(Picture(), RichBlock.Paragraph("after"))).Width(400).Height(300));
        var before = editor.AccessibleTextSource!.AccessibleText!;

        using (MarkedStrings.Use())
        {
            scene.Look();
            Assert.Equal("Picture\nafter", before.Text);
            Assert.Equal("«Picture»\nafter", editor.AccessibleTextSource!.AccessibleText!.Text);
        }
    }

    /// <summary>What the app says itself is shown as it is, before and after a change of language.</summary>
    [Fact]
    public void TheAppsOwnText_Wins()
    {
        using var scene = new Scene();
        var dropdown = DropdownElement.New(["one"]);
        dropdown.Placeholder = "Pick a size";
        var find = new FindBar(() => { }) { Placeholder = "Find in log" };
        scene.Show(Flex.Column().Children(dropdown, Spinner.New().AccessibleName("Fetching origin")));

        using (MarkedStrings.Use())
        {
            scene.Look();
            Assert.Superset(new HashSet<string> { "drawn: Pick a size", "Name: Fetching origin" }, scene.OnScreen().ToHashSet());
            Assert.Equal("Find in log", find.Placeholder);

            _ = Dialog.Confirm(scene.Window.Window, "Delete?", "", "Delete it", "Keep it");
            scene.Look();
            Assert.Superset(new HashSet<string> { "drawn: Delete it", "drawn: Keep it" }, scene.OnScreen().ToHashSet());
        }
    }

    /// <summary>The menu's own items say which command they are, so that an app or the edit bar finds one
    /// in any language.</summary>
    [Fact]
    public void AnEditItem_IsFoundByItsCommand_InAnyLanguage()
    {
        using var _ = MarkedStrings.Use();
        using var scene = new Scene();
        var field = scene.Show(TextInput.New("text"));
        var items = field.ContextMenuItems!().Where(item => item.Command is not null).ToList();

        Assert.Equal([EditCommand.Undo, EditCommand.Redo, EditCommand.Cut, EditCommand.Copy, EditCommand.Paste, EditCommand.SelectAll],
            items.Select(item => item.Command!.Value));
        Assert.Equal("«Paste»", items.Single(item => item.Command == EditCommand.Paste).Label);
        Assert.Null(new ContextMenuItem { Label = "Paste" }.Command);
    }

    /// <summary>An app's own table: in use at once, told of with HultUI's.</summary>
    private abstract class ReelStrings : StringTable
    {
        public static ReelStrings Current = new English();
        public abstract string Play { get; }
        protected internal override void Install() => Current = this;
        public sealed class English : ReelStrings { public override string Play => "Play"; }
        public sealed class Swedish : ReelStrings { public override string Play => "Spela"; }
    }

    private sealed class SwedishHultUI : HultUIStrings
    {
        public override string Close => "Stäng";
    }

    [Fact]
    public void AnAppsOwnTable_ChangesWithHultUIs_AndItsPagesBuildAgain()
    {
        using var scene = new Scene();
        scene.Show(new Page(_ => Flex.Row().Children(Button.New(ReelStrings.Current.Play))).Mount());
        var closed = new List<string>();
        void Changed() => closed.Add(ReelStrings.Current.Play + " " + HultUIStrings.Current.Close);
        Strings.Changed += Changed;
        try
        {
            Strings.Use(new SwedishHultUI(), new ReelStrings.Swedish());
            scene.Look();
            Assert.Contains("drawn: Spela", scene.OnScreen());
            Assert.Equal("Cancel", HultUIStrings.Current.Cancel);   // what it leaves out is English

            Strings.Use(new HultUIStrings(), new ReelStrings.English());
            Assert.Equal(["Spela Stäng", "Play Close"], closed);
        }
        finally { Strings.Changed -= Changed; Strings.Use(new HultUIStrings()); }
    }
}
