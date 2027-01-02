using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using HultUI.Testing;
using HultUI.Themes;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests;

using Scrollbar = HultUI.Core.Builders.Scrollbar;
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// Every built-in control in every state, looked at by <see cref="HeadlessWindow.AuditAccessibility"/> in every
/// theme. What it finds today and a later step takes away is in <see cref="Known"/>: a finding that is not
/// there fails the test, and so does one that is there and no longer found. That each rule finds what it is for
/// is in <see cref="AuditAccessibilityTests"/>.
/// </summary>
public class AccessibilityGalleryTests
{
    /// <summary>A finding that is known, in every state of a scene and in every theme.</summary>
    /// <param name="Step">The step of docs/plans/25-feature-gaps-and-wcag-aa.md that removes it.</param>
    private sealed record KnownFinding(string Scene, AccessibilityRule Rule, string Element, string Step);

    private static readonly KnownFinding[] Known =
    [
    ];

    /// <summary>What shows nothing round it, or in it, when Tab gets to it.</summary>
    private static readonly (string Scene, string Element, string Step)[] KnownUnseenFocus =
    [
    ];

    /// <summary>Public elements that are not a control of their own.</summary>
    private static readonly Dictionary<Type, string> NotControls = new()
    {
        [typeof(ComponentHost)] = "Holds a component, and draws nothing.",
    };

    /// <summary>What is on the page, and what opens or selects something in it before it is looked at. With
    /// <paramref name="States"/> it is looked at at rest, hovered, pressed and focused; without, as it is then.</summary>
    private sealed record Scene(Func<Element> Make, Action<HeadlessSession, Element>? Then = null, bool States = true);

    private sealed class Page(Func<Page, Element> build) : Component
    {
        public void Refresh() => MarkDirty();
        public Action? AfterBuild;
        public override Element Build() => build(this);
        protected internal override void OnAfterBuild() => AfterBuild?.Invoke();
    }

    private static List<ContextMenuItem> MenuItems() =>
        [new() { Label = "Cut", ShortcutHint = "Ctrl+X" }, new() { Label = "Copy" }, ContextMenuItem.Separator(), new() { Label = "Paste", IsDisabled = true }];

    private static Scene Of(Func<Element> make) => new(make);

    /// <summary>A scene as it is after Tab and then these keys.</summary>
    private static Scene Open(Func<Element> make, params KeyCode[] keys) => new(make, (session, _) =>
    {
        session.Window.PressKey(KeyCode.Tab);
        foreach (var key in keys) { session.Window.PressKey(key); session.PumpFrames(2); }
    }, States: false);

    private static readonly Dictionary<string, Scene> Scenes = new()
    {
        ["text"] = Of(() => Text.New("The page's own text")),
        ["selectable text"] = Of(() => Text.New("Text to select").Selectable()),
        ["link"] = Of(() => { var t = Text.New("Read the terms first"); t.Links = [new TextLink(9, 5, "https://a")]; return t; }),
        ["primary button"] = Of(() => Button.New("Save")),
        ["secondary button"] = Of(() => Button.New("Save", ButtonVariant.Secondary)),
        ["ghost button"] = Of(() => Button.New("Save", ButtonVariant.Ghost)),
        ["danger button"] = Of(() => Button.New("Save", ButtonVariant.Danger)),
        ["disabled button"] = Of(() => Button.New("Save").Enabled(false)),
        ["icon button"] = Of(() => Button.New(ButtonVariant.Ghost).Children(Text.New("×")).AccessibleName("Close")),
        ["focusable box"] = Of(() => { var b = Box.New().Padding(8).OnClick(_ => { }).Children(Text.New("Open")); b.IsFocusable = true; return b; }),
        ["text field"] = Of(() => TextInput.New("abc").AccessibleName("Name").Width(160)),
        ["empty text field"] = Of(() => { var t = TextInput.New().Width(160); t.Placeholder = "Search"; return t; }),
        ["text field, selected"] = new(() => TextInput.New("abc").AccessibleName("Name").Width(160), (session, _) =>
        {
            session.Window.PressKey(KeyCode.Tab);
            session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        }, States: false),
        ["text field, selected by touch"] = new(() => TextInput.New("abc").AccessibleName("Name").Width(160), (session, field) =>
        {
            var box = field.WindowBorderBox;
            session.Window.TouchDown(1, box.X + 14, box.Y + box.Height / 2);
            session.PumpFrame(TimeSpan.FromSeconds(HultUI.Window.LongPressSeconds + 0.1));
            session.Window.TouchUp(1);
            session.PumpFrame();
            Assert.NotNull(session.Window.Window.TouchEditBar);
        }, States: false),
        ["read-only text field"] = Of(() => TextInput.New("abc").AccessibleName("Name").Width(160).ReadOnly()),
        ["read-only text area"] = Of(() => TextArea.New("abc").AccessibleName("Notes").Width(160).Height(60).ReadOnly()),
        ["password field"] = Of(() => TextInput.New("abc").Password().AccessibleName("Password").Width(160)),
        ["text area"] = Of(() => TextArea.New("abc").AccessibleName("Notes").Width(160).Height(60)),
        ["combo box"] = Of(() => Combo()),
        ["combo box, open"] = Open(() => Combo(), KeyCode.F4),
        ["dropdown"] = Of(() => Dropdown.New(["One", "Two"], 0).AccessibleName("Size")),
        ["dropdown, nothing chosen"] = Of(() => Dropdown.New(["One", "Two"]).AccessibleName("Size")),
        ["dropdown, open"] = Open(() => Dropdown.New(["One", "Two"], 0).AccessibleName("Size"), KeyCode.Enter),
        ["multi-select"] = Of(() => MultiSelect.New(["One", "Two", "Three"], [0, 2]).AccessibleName("Sizes")),
        ["multi-select, nothing chosen"] = Of(() => MultiSelect.New(["One", "Two"]).AccessibleName("Sizes")),
        ["multi-select, open"] = Open(() => MultiSelect.New(["One", "Two", "Three"], [0, 2]).AccessibleName("Sizes"), KeyCode.Enter, KeyCode.Down),
        ["number field"] = Of(() => NumericUpDown.New(5).AccessibleName("Copies")),
        ["read-only number field"] = Of(() => NumericUpDown.New(5).AccessibleName("Copies").ReadOnly()),
        ["read-only date picker"] = Of(() => DatePicker.New(new DateOnly(2026, 12, 22)).AccessibleName("From").ReadOnly()),
        ["read-only time picker"] = Of(() => TimePicker.New(new TimeOnly(9, 30)).AccessibleName("At").ReadOnly()),
        ["form field"] = Of(() => Field.New("Name", TextInput.New("abc")).Required().Hint("As in your passport").Width(200)),
        ["form fields with errors"] = Of(() => Flex.Column(gap: 12).Width(200).Children(
            Field.New("Name", TextInput.New("abc")).Required().Hint("As in your passport").Error("Enter your last name too."),
            Field.New("Notes", TextArea.New("abc").Height(40)).Error("Write more."),
            Field.New("Size", Dropdown.New(["One", "Two"])).Error("Choose a size."))),
        ["form fields of choices with errors"] = Of(() => Flex.Column(gap: 12).Width(240).Children(
            Field.New("Labels", MultiSelect.New(["One", "Two"])).Error("Choose a label."),
            Field.New("Diff view", Segmented.New(["Unified", "Split"])).Error("Choose a view."),
            Field.New("Price", RangeSlider.New(20, 60)).Hint("In euros").Error("Choose a wider range."))),
        ["more form fields with errors"] = Of(() => Flex.Column(gap: 12).Width(200).Children(
            Field.New("Copies", NumericUpDown.New(5)).Error("At most three."),
            Field.New("From", DatePicker.New(new DateOnly(2026, 12, 22))).Error("Choose a later day."),
            Field.New("Accent", ColorPicker.New(Color.FromHex("#1E90FF"))).Error("Choose a darker colour."),
            Field.New("Colour", Flex.Column(gap: 8).Children(RadioButton.New("c", false, "Red"), RadioButton.New("c", false, "Blue"))).Error("Choose a colour."),
            Field.New(Checkbox.New(false, "I accept the terms")).Required().Error("Accept the terms."))),
        ["disabled form"] = Of(() => Flex.Column(gap: 8).Width(200).Enabled(false).Children(
            TextInput.New("abc").AccessibleName("Name"), TextArea.New("abc").AccessibleName("Notes").Height(40), Combo(),
            Dropdown.New(["One", "Two"], 0).AccessibleName("Size"), MultiSelect.New(["One", "Two"], [0]).AccessibleName("Sizes"),
            Segmented.New(["Unified", "Split"], 0).AccessibleName("Diff view"), ToggleButton.New("Bold", true), RangeSlider.New(20, 60).AccessibleName("Price"),
            NumericUpDown.New(5).AccessibleName("Copies"),
            DatePicker.New(new DateOnly(2026, 12, 22)).AccessibleName("From"), ColorPicker.New(Color.FromHex("#1E90FF")).AccessibleName("Accent"),
            Checkbox.New(true, "Remember me"),
            RadioButton.New("g", true, "Small"), Slider.New(20).AccessibleName("Volume"), Button.New("Save"))),
        ["date picker"] = Of(() => DatePicker.New(new DateOnly(2026, 12, 22)).AccessibleName("From")),
        ["date picker, open"] = Open(() => DatePicker.New(new DateOnly(2026, 12, 22)).AccessibleName("From"), KeyCode.Down),
        ["colour picker"] = Of(() => ColorPicker.New(Color.FromHex("#1E90FF")).AccessibleName("Accent")),
        ["colour picker, white"] = Of(() => ColorPicker.New(Color.White).AccessibleName("Accent")),
        ["colour picker, open"] = Open(() => ColorPicker.New(Color.FromHex("#1E90FF")).AllowAlpha().AccessibleName("Accent"), KeyCode.Enter),
        ["read-only colour picker"] = Of(() => ColorPicker.New(Color.FromHex("#1E90FF")).AccessibleName("Accent").ReadOnly()),
        ["colour panel"] = Of(() => ColorPanel.New(Color.FromHex("#1E90FF")).AccessibleName("Accent")),
        ["colour panel, see-through"] = Of(() => ColorPanel.New(Color.FromHex("#1E90FF40")).AllowAlpha().AccessibleName("Accent")),
        ["calendar"] = Of(() => MonthCalendar.New(new DateOnly(2026, 12, 22)).AccessibleName("From")),
        ["time picker"] = Of(() => TimePicker.New(new TimeOnly(9, 30)).AccessibleName("At")),
        ["checkbox"] = Of(() => Checkbox.New(false, "Remember me")),
        ["checked checkbox"] = Of(() => Checkbox.New(true, "Remember me")),
        ["radio button"] = Of(() => RadioButton.New("g", false, "Small")),
        ["chosen radio button"] = Of(() => RadioButton.New("g", true, "Small")),
        ["switch"] = Of(() => ToggleSwitch.New(false, "Wrap lines")),
        ["switch, on"] = Of(() => ToggleSwitch.New(true, "Wrap lines")),
        ["disabled switch"] = Of(() => ToggleSwitch.New(true, "Wrap lines").Enabled(false)),
        ["toggle button"] = Of(() => ToggleButton.New("Bold")),
        ["toggle button, on"] = Of(() => ToggleButton.New("Bold", true)),
        ["ghost toggle button"] = Of(() => ToggleButton.New("Bold", variant: ButtonVariant.Ghost)),
        ["ghost toggle button, on"] = Of(() => ToggleButton.New("Bold", true, ButtonVariant.Ghost)),
        ["segmented switch"] = Of(() => Segmented.New(["Unified", "Split"], 0).AccessibleName("Diff view")),
        ["segmented switch, nothing chosen"] = Of(() => Segmented.New(["Unified", "Split"]).AccessibleName("Diff view")),
        ["segmented switch, one disabled"] = Of(() => Segmented.New([new() { Label = "Unified" }, new() { Label = "Split", IsDisabled = true }], 0).AccessibleName("Diff view")),
        ["slider with two handles"] = Of(() => RangeSlider.New(20, 60).AccessibleName("Price").Width(160)),
        ["slider"] = Of(() => Slider.New(20).AccessibleName("Volume").Width(160)),
        ["progress bar"] = Of(() => ProgressBar.New(0.4).AccessibleName("Copying").Width(160)),
        ["spinner"] = Of(() => Spinner.New()),
        ["scrollbar"] = Of(() => Scrollbar.Vertical(0, 1000, 100).AccessibleName("Rows").Height(100)),
        ["scroll view"] = Of(() => ScrollView.Vertical().Width(200).Height(60).AccessibleName("Notes").Children(Text.New(string.Join('\n', Enumerable.Range(0, 20))))),
        ["list"] = Of(() => List()),
        ["list with the keyboard"] = Of(() => KeyboardList()),
        ["list, a row chosen"] = Open(() => KeyboardList(), KeyCode.Down),
        ["table"] = Of(() => new Table().Mount()),
        ["table, a column's edge picked up"] = new(() => new Table().Mount(), (session, _) =>
        {
            session.Window.Click(LayoutProbe.Descendants<TableView<Entry>.GripElement>(session.Window.Window.Root!).Single());
            session.PumpFrames(2);
            Assert.True(LayoutProbe.Descendants<TableView<Entry>.GripElement>(session.Window.Window.Root!).Single().PickedUp);
        }, States: false),
        ["table, a header's menu"] = Open(() => new Table().Mount(), KeyCode.Tab, KeyCode.Menu, KeyCode.Down),
        ["tabs"] = Of(() => TabStrip()),
        ["expander"] = Of(() => Expander.New("Advanced", Text.New("More")).Width(200)),
        ["error boundary"] = Of(() => ErrorBoundary.New(() => Button.New("Save"), (error, _) => Text.New(error.Message))),
        ["menu bar"] = Of(() => new MenuBar([new("&File", MenuItems()), new("&Edit", MenuItems())]).Mount()),
        ["context menu"] = Open(() => { var b = Button.New("Edit"); b.ContextMenu(MenuItems()); return b; }, KeyCode.Menu, KeyCode.Down),
        ["splitter"] = Of(() => Flex.Row().Height(80).Width(200).Children(Box.New().Width(90), new SplitterHandleElement(), Box.New().FlexGrow(1))),
        ["splitter, picked up"] = new(() => SplitPage(), (session, _) =>
        {
            session.Window.Click(LayoutProbe.Descendants<SplitterHandleElement>(session.Window.Window.Root!).Single());
            session.PumpFrames(2);
            Assert.True(LayoutProbe.Descendants<SplitterHandleElement>(session.Window.Window.Root!).Single().IsPickedUp);
        }, States: false),
        ["key cap"] = Of(() => Kbd.New("Ctrl+K")),
        ["tooltip"] = Open(() => Button.New("Save").Tooltip("Save the file")) with { Then = (session, element) => { session.Window.MoveMouse(40, 40); session.PumpFrame(TimeSpan.FromSeconds(1)); Assert.NotEmpty(session.Window.OverlayContents); } },
        ["popover"] = Open(() => { var b = Button.New("Filter"); var p = new Popover(() => Flex.Column(gap: 8).Children(Text.New("Show"), Checkbox.New(true, "Hidden files"))); b.OnClick(_ => p.Open(b)); return b; }, KeyCode.Enter),
        ["confirm dialog"] = new(() => Button.New("Page"), (session, page) => { _ = Dialog.Confirm(session.Window.Window, "Delete?", "It cannot be undone."); }, States: false),
        ["alert dialog"] = new(() => Button.New("Page"), (session, page) => { _ = Dialog.Alert(session.Window.Window, "Done", "It is saved."); }, States: false),
        ["command palette"] = new(() => Button.New("Page"), (session, page) => new CommandPalette(() => [new PaletteCommand("Open file", () => { }) { Detail = "From disk" }, new PaletteCommand("Close", () => { })]).Open(session.Window.Window), States: false),
        ["error toast"] = Of(() => Toast(ToastSeverity.Error)),
        ["warning toast"] = Of(() => Toast(ToastSeverity.Warning)),
        ["success toast"] = Of(() => Toast(ToastSeverity.Success)),
        ["plain toast"] = Of(() => Toast(ToastSeverity.None)),
        ["find bar"] = Of(() => FindPage()),
        ["rich text editor"] = Of(() => RichTextEditor.New(Doc()).AccessibleName("Message").Width(300).Height(100)),
        ["rich text toolbar"] = Of(() => ToolbarPage()),
        ["image"] = Of(() => Image.New().AccessibleName("A cat").Width(40).Height(40)),
        ["canvas"] = Of(() => Canvas.New(c => c.DrawText("Drawn", new Point(4, 4), Application.Current!.Theme.TextColor, 14)).Width(80).Height(30)),
    };

    private static ComboBoxElement Combo()
    {
        var combo = ComboBox.New("").AccessibleName("City");
        combo.History = ["Lund", "Umeå"];
        combo.Width(160);
        return combo;
    }

    private static VirtualListElement<int> List() => VirtualListElement<int>.New().ItemHeight(24).Items([.. Enumerable.Range(0, 40)])
        .RenderWith(i => Text.New($"Row {i}")).AccessibleName("Rows").Width(200).Height(90);

    private static Element KeyboardList()
    {
        var list = List();
        list.IsFocusable = true;
        list.SelectedIndex(2);
        list.On<KeyDownEvent>(e => list.SelectedIndex = e.Key == KeyCode.Down ? list.SelectedIndex + 1 : list.SelectedIndex);
        return list;
    }

    private static Element TabStrip() => Tabs.New().OnNewTab(() => { })
        .Tab(new TabItem { Key = "a", Label = "First", Content = () => Text.New("The first page"), OnClose = () => { } })
        .Tab(new TabItem { Key = "b", Label = "Second", Content = () => Text.New("The second page"), OnClose = () => { } })
        .Width(300).Height(100);

    private static Element Toast(ToastSeverity severity)
    {
        var toast = ToastElement.New("The file could not be saved", severity);
        toast.ActionLabel = "Try again";
        toast.OnClose = () => { };
        return toast;
    }

    private static RichDocument Doc() => new([RichBlock.Paragraph("A message with a link", new RichSpan(17, 4, RichMarks.None with { Link = "https://a" }))]);

    private static Element FindPage()
    {
        FindBar find = null!;
        var page = new Page(_ => Flex.Column().Children(find.IsOpen ? find.Build() : Box.New(), Text.New("text")));
        find = new FindBar(page.Refresh) { LetterKeys = true };
        page.AfterBuild = find.Service;
        find.Search.Bind(1, 1, (_, _) => "text");
        find.Open();
        find.Search.SetQuery("t");
        return page.Mount();
    }

    private static Element ToolbarPage()
    {
        var editor = new Ref<RichTextEditorElement>();
        Page page = null!;
        RichTextToolbar bar = new(editor, () => page.Refresh());
        page = new Page(_ => Flex.Column().Children(bar.Build(), RichTextEditor.New(Doc()).AccessibleName("Message").Height(60).WithRef(editor)));
        return page.Mount();
    }

    private static Element SplitPage()
    {
        PaneSplitter split = null!;
        var page = new Page(p =>
        {
            split ??= new PaneSplitter(p.Refresh, null, 40, 160, 90);
            return Flex.Row().AlignItems(AlignItems.Stretch).Height(80).Width(200).Children(
                Box.New().Width(split.Size).FlexShrink(0), split.Handle(), Box.New().FlexGrow(1));
        });
        var host = page.Mount();
        split.AttachDrag(host);
        return host;
    }

    private sealed record Entry(string Name, int Size);

    private sealed class Table : Component
    {
        private readonly TableView<Entry> _table;
        public Table() => _table = new TableView<Entry>(
        [
            new TableColumn<Entry> { Id = "name", Header = "Name", Fill = 1, Compare = (a, b) => a.Name.CompareTo(b.Name), Text = e => e.Name },
            new TableColumn<Entry> { Id = "size", Header = "Size", Width = 100, Compare = (a, b) => a.Size.CompareTo(b.Size), Text = e => $"{e.Size}" },
        ], MarkDirty);
        public override Element Build() => Flex.Column(gap: 0).Width(300).Height(100).Children(_table.Header(), _table.Body([new("a.txt", 1), new("b.txt", 2)]).AccessibleName("Files").FlexGrow(1));
    }

    private static Theme Named(string name) => name switch
    {
        "Light" => Theme.Light,
        "Dark" => Theme.Dark,
        _ => ContrastThemes.Named(name) ?? ThemeCatalog.ById(name).ToTheme(),
    };

    public static TheoryData<string> Themes => ["Light", "Dark", .. ContrastThemes.Names, .. ThemeCatalog.All.Select(t => t.Id)];

    private static readonly string[] AtRestAndTouched = ["at rest", "hovered", "pressed", "focused"], AsItIs = ["as it is"];

    /// <summary>The scene in a state, with fonts that are the same on every system.</summary>
    private static (HeadlessSession Session, Element Element) Show(Scene scene, string state, string theme)
    {
        var session = HeadlessSession.Create(480, 360, options: HeadlessOptions.Golden());
        session.Application.Theme = Named(theme);
        var element = scene.Make();
        session.Window.SetRoot(Box.New().Padding(24).Width(480).Height(360).AlignItems(AlignItems.FlexStart).Children(element, Text.New("beside")));
        session.PumpFrames(3);
        scene.Then?.Invoke(session, element);
        var box = element.WindowBorderBox;
        var (x, y) = (box.X + Math.Min(box.Width / 2, 20), box.Y + Math.Min(box.Height / 2, 14));
        if (state is "hovered" or "pressed") session.Window.MoveMouse(x, y);
        if (state == "pressed") session.Window.MouseDown(x, y);
        if (state == "focused") session.Window.PressKey(KeyCode.Tab);
        // Past every fade, and the time a tooltip waits.
        session.PumpFrames(2);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        return (session, element);
    }

    [Theory, MemberData(nameof(Themes))]
    public void EveryControl_InEveryState_HasOnlyTheKnownFindings(string theme)
    {
        var problems = new List<string>();
        foreach (var (name, scene) in Scenes)
            foreach (string state in scene.States ? AtRestAndTouched : AsItIs)
            {
                var (session, _) = Show(scene, state, theme);
                using var _s = session;
                var gone = Known.Where(k => k.Scene == name).ToList();
                foreach (var finding in session.Window.AuditAccessibility())
                {
                    var match = Array.Find(Known, k => k.Scene == name && k.Rule == finding.Rule
                        && k.Element == (finding.Element.AccessibleName ?? finding.Element.GetType().Name));
                    if (match is null) problems.Add($"new: {name}, {state}: {finding}");
                    else gone.Remove(match);
                }
                problems.AddRange(gone.Select(k => $"gone, so take it out of the list: {name}, {state}: {k.Rule} of {k.Element} (step {k.Step})"));
            }
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    /// <summary>WCAG 1.4.10, and with it 1.4.4: larger text scales the whole app, so at 200 % a window 640 wide
    /// has the room of one 320 wide.</summary>
    [Fact]
    public void EveryControl_FitsAWindow320Wide()
    {
        var problems = new List<string>();
        foreach (var (name, scene) in Scenes)
        {
            using var session = HeadlessSession.Create(320, 480, options: HeadlessOptions.Golden());
            var element = scene.Make();
            session.Window.SetRoot(Box.New().Padding(8).Width(320).Height(480).Children(element));
            session.PumpFrames(3);
            scene.Then?.Invoke(session, element);
            session.PumpFrames(2);
            session.PumpFrame(TimeSpan.FromSeconds(1));

            void Look(Element e)
            {
                var box = e.WindowBorderBox;
                if (box.Width > 0 && (box.X < -0.5f || box.Right > 320.5f)) problems.Add($"{name}: {e.GetType().Name} from {box.X} to {box.Right}");
                if (e is ScrollViewElement) return;   // what is in it can be scrolled to
                foreach (var child in e.Children) Look(child);
            }
            Look(element);
            foreach (var popup in session.Window.OverlayContents) Look(popup);
        }
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    /// <summary>WCAG 2.4.7, which takes two frames to see and so is not the audit's: when Tab gets to
    /// something, some of what is drawn changes by 3 to 1, a ring or at least a caret.</summary>
    [Theory, InlineData("Light"), InlineData("Dark")]
    public void WhereTheFocusIs_Shows(string theme)
    {
        var unseen = new List<(string, string)>();
        foreach (var (name, scene) in Scenes.Where(s => s.Value.States))
        {
            var (session, element) = Show(scene, "at rest", theme);
            using var _s = session;
            byte[] rest = Pixels(session);
            var visited = new HashSet<Element>();
            while (true)
            {
                session.Window.PressKey(KeyCode.Tab);
                session.PumpFrames(2);
                if (session.Window.Window.FocusedElement is not { } focused || !visited.Add(focused)) break;
                byte[] now = Pixels(session);
                int changed = 0;
                for (int p = 0; p < now.Length; p += 4)
                    if ((now[p] != rest[p] || now[p + 1] != rest[p + 1] || now[p + 2] != rest[p + 2])
                        && ColorContrast.Ratio(new(now[p], now[p + 1], now[p + 2]), new(rest[p], rest[p + 1], rest[p + 2])) >= ColorContrast.Graphic) changed++;
                if (changed < 12) unseen.Add((name, focused.AccessibleName ?? focused.GetType().Name));
            }
        }
        Assert.Equal(string.Join('\n', KnownUnseenFocus.Select(k => (k.Scene, k.Element))), string.Join('\n', unseen));
    }

    /// <summary>In red, green, blue order, which is not the captured image's own.</summary>
    private static byte[] Pixels(HeadlessSession session)
    {
        using var image = session.Window.CapturePixels();
        using var rgba = new SKBitmap(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        image.ReadPixels(rgba.Info, rgba.GetPixels());
        return rgba.Bytes;
    }

    [Fact]
    public void TheGallery_HasEveryControl()
    {
        var shown = new HashSet<Type>();
        foreach (var scene in Scenes.Values)
        {
            var (session, element) = Show(scene, "at rest", "Light");
            using var _s = session;
            See(element.Parent!);
            foreach (var overlay in session.Window.OverlayContents) See(overlay);
        }
        var missing = typeof(Element).Assembly.GetExportedTypes()
            .Where(t => t.IsSubclassOf(typeof(Element)) && !t.IsAbstract && !shown.Contains(t) && !NotControls.ContainsKey(t)).Select(t => t.Name);
        Assert.Empty(missing);

        void See(Element element)
        {
            for (var t = element.GetType(); t != typeof(Element); t = t.BaseType!) shown.Add(t.IsGenericType ? t.GetGenericTypeDefinition() : t);
            foreach (var child in element.Children) See(child);
        }
    }
}
