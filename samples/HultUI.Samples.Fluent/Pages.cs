using HultUI.Core.Accessibility;
using HultUI.Icons;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;

namespace HultUI.Samples.Fluent;

// Inside the namespace on purpose. This assembly sits under HultUI, so an unqualified `Text`
// here binds to the HultUI.Text namespace (the shaping engine) rather than to the label
// builder — and an alias declared above the namespace loses to that. Declared in the
// namespace body, it wins.
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// The pages. They are ordinary functions returning elements — there is no page type, no
/// registration and no frame: <see cref="FluentApp"/> switches on an enum and builds one.
/// </summary>
public static class Pages
{
    // ──────────────────────────────────────────────────────────────────────
    // Home
    // ──────────────────────────────────────────────────────────────────────

    public static Element Home(FluentApp app, FluentPalette p) =>
        Column(
            F.Title(p, "Home").Margin(new Thickness(0, 0, 24, 0)),

            HeroCard(p),

            Box.New().Height(24f).FlexShrink(0),

            // Two columns of tiles, the way the Windows 11 home page lays out. FlexBasis 0 on
            // both is what makes them share the width evenly regardless of what is in them —
            // with auto basis the taller column's content would win and the split would drift.
            Flex.Row(gap: 4f).FlexShrink(0).AlignItems(AlignItems.FlexStart).Children(
                Flex.Column(gap: 4f).FlexGrow(1).FlexBasis(0f).Children(
                    Tile(p, Icons.Personalize, "Personalization", "Background, colors, themes",
                        TileRow(p, Icons.Color, "Accent color", AccentPreset.All[app.AccentIndex].Name),
                        TileRow(p, Icons.Layers, "Transparency", app.Transparency ? "On" : "Off")),
                    Tile(p, Icons.Network, "Network and internet", "Wi-Fi, VPN, hotspot",
                        TileRow(p, Icons.Network, "Wi-Fi", "Connected, secured"),
                        TileRow(p, Icons.Bluetooth, "Bluetooth", "3 devices paired"))),
                Flex.Column(gap: 4f).FlexGrow(1).FlexBasis(0f).Children(
                    Tile(p, Icons.Storage, "System", "Display, sound, storage",
                        TileRow(p, Icons.Storage, "Local disk (C:)", "312 GB of 512 GB free"),
                        TileRow(p, Icons.Brightness, "Display", "2560 x 1440, 120 Hz")),
                    Tile(p, Icons.Update, "Windows Update", "Last checked: today",
                        TileRow(p, Icons.Success, "You are up to date", "Checked 12 minutes ago")))));

    /// <summary>
    /// The device card at the top of Settings. WinUI fills this with a Mica-and-accent wash
    /// behind the device name; a linear gradient in the accent is the honest approximation.
    /// </summary>
    private static Element HeroCard(FluentPalette p)
    {
        var wash = Box.New().FlexShrink(0)
            .Width(96f).Height(96f)
            .CornerRadius(Fluent.OverlayRadius)
            .Background(Gradient.Linear(135f, p.Accent, Mix(p.Accent, p.Card, 0.55f)))
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Children(IconRenderer.Draw(Icons.Storage, 40f, p.TextOnAccent));

        return F.Card(p)
            .Padding(new Thickness(20, 20, 20, 20))
            .FlexDirection(FlexDirection.Row)
            .Gap(20f)
            .AlignItems(AlignItems.Center)
            .Children(
                wash,
                Flex.Column(gap: 4f).FlexGrow(1).Children(
                    F.Subtitle(p, "HULT-WORKSTATION"),
                    F.Body(p, "HultUI Fluent sample").TextColor(p.TextSecondary),
                    F.Caption(p, "Rendered by HultUI on Skia — no WinUI, no XAML, no WinRT")),
                F.Button(p, "Rename", () => { }));
    }

    private static Element Tile(FluentPalette p, Icon icon, string title, string subtitle, params Element[] rows)
    {
        var head = Flex.Row(gap: 16f).AlignItems(AlignItems.Center).Children(
            IconRenderer.Draw(icon, 20f, p.Accent),
            Flex.Column(gap: 2f).FlexGrow(1).Children(
                F.BodyStrong(p, title),
                F.Secondary(p, subtitle)));

        var children = new List<Element> { head };
        children.AddRange(rows);

        return F.Card(p)
            .Padding(new Thickness(16, 16, 16, 16))
            .Gap(4f)
            .Children([.. children]);
    }

    private static Element TileRow(FluentPalette p, Icon icon, string title, string detail) =>
        Box.New().FlexShrink(0)
            .Height(48f)
            .CornerRadius(Fluent.ControlRadius)
            .Padding(new Thickness(0, 8, 0, 8))
            .FlexDirection(FlexDirection.Row)
            .Gap(12f)
            .AlignItems(AlignItems.Center)
            .Cursor(CursorType.Pointer)
            .OnHover(b => b.Background(p.SubtleHover))
            .Children(
                IconRenderer.Draw(icon, 16f, p.TextSecondary),
                Flex.Column(gap: 0f).FlexGrow(1).Children(
                    F.Body(p, title).MaxLines(1).TextOverflow(TextOverflow.Ellipsis),
                    F.Caption(p, detail).MaxLines(1).TextOverflow(TextOverflow.Ellipsis)),
                IconRenderer.Draw(Icons.ChevronRight, 12f, p.TextTertiary));

    // ──────────────────────────────────────────────────────────────────────
    // Personalization
    // ──────────────────────────────────────────────────────────────────────

    public static Element Personalization(FluentApp app, FluentPalette p)
    {
        var mode = Dropdown.New(["Light", "Dark"], app.Dark ? 1 : 0)
            .Changed(i => app.SetDark(i == 1));

        var textScale = Slider.New(app.TextScale, 100, 225).Step(25)
            .OnValueChanged(v => app.TextScale = v)
            .Width(220f);
        textScale.ThumbRadius = 10f;

        return Column(
            F.Title(p, "Personalization").Margin(new Thickness(0, 0, 24, 0)),

            F.SettingsCard(p, Icons.Brightness, "Choose your mode",
                "Changes the app palette, and with it every framework widget on the page", mode),

            F.SettingsCard(p, Icons.Layers, "Transparency effects",
                "Windows and surfaces appear translucent",
                F.ToggleSwitch(p, app.Transparency, v => app.Transparency = v, "Transparency effects")),

            F.SettingsCard(p, Icons.Startup, "Animation effects",
                "Controls animate on hover, press and selection",
                F.ToggleSwitch(p, app.Animations, v => app.Animations = v, "Animation effects")),

            AccentCard(app, p),

            F.SettingsCard(p, Icons.Font, "Text size", null,
                Flex.Row(gap: 12f).AlignItems(AlignItems.Center).Children(
                    textScale,
                    F.Body(p, $"{app.TextScale:0}%").TextColor(p.TextSecondary))),

            Box.New().Height(24f).FlexShrink(0),
            F.SectionHeader(p, "Related settings"),
            LinkCard(p, Icons.Accessibility, "Accessibility", "Contrast themes, narrator, magnifier"),
            LinkCard(p, Icons.Keyboard, "Keyboard", "Repeat delay, shortcuts, input language"));
    }

    /// <summary>The accent picker. Every swatch restyles the framework widgets on the page as
    /// well as the sample's own — the dropdown, the slider and the checkboxes all follow,
    /// because they read the same <c>Theme</c> the palette produces.</summary>
    private static Element AccentCard(FluentApp app, FluentPalette p)
    {
        var swatches = new List<Element>();
        for (int i = 0; i < AccentPreset.All.Length; i++)
        {
            int index = i;
            var preset = AccentPreset.All[i];
            bool selected = app.AccentIndex == i;
            var color = p.IsDark ? preset.Dark : preset.Light;

            // The selected swatch gets a ring around it: the accent again, held off the square
            // by a gap of the card behind it. As an outline rather than a thicker border,
            // because a border is drawn inside the box — the ring used to be a 3px border in
            // the *card* colour, which against a card background is invisible, so the only
            // thing selecting a swatch did was shrink its colour from 38px to 34px. Measured.
            // An outline also keeps both states the same size, and the row's 8px gap has room
            // for the 4px it reaches, since only one swatch is ever selected.
            swatches.Add(Box.New().FlexShrink(0)
                .Width(40f).Height(40f)
                .CornerRadius(Fluent.ControlRadius)
                .Background(color)
                .Border(new Thickness(1), p.CardStroke)
                .Outline(selected ? 2f : 0f, color, offset: 2f)
                .Cursor(CursorType.Pointer)
                .Opacity(selected ? 1f : 0.9f)
                .OnHover(b => b.Opacity(1f))
                .Pressable(() => app.SetAccent(index))
                .AccessibleRole(AccessibilityRole.Button)
                .AccessibleName(preset.Name)
                // One of a set to pick from: a reader says which is chosen (TalkBack said nothing
                // of it, a Galaxy S25).
                .AccessibleSelected(selected)
                .Children(selected
                    ? IconRenderer.Draw(Icons.Success, 16f, p.TextOnAccent)
                    : Box.New()));
        }

        return F.Card(p)
            .Padding(new Thickness(16, 16, 16, 16))
            .Gap(16f)
            .Children(
                Flex.Row(gap: 16f).AlignItems(AlignItems.Center).Children(
                    IconRenderer.Draw(Icons.Color, 20f, p.TextPrimary),
                    Flex.Column(gap: 2f).FlexGrow(1).Children(
                        F.Body(p, "Accent color"),
                        F.Secondary(p, AccentPreset.All[app.AccentIndex].Name))),
                Flex.Row(gap: 8f).FlexWrap(FlexWrap.Wrap).Children([.. swatches]));
    }

    private static Element LinkCard(FluentPalette p, Icon icon, string title, string description) =>
        F.Card(p)
            .MinHeight(60f)
            .Padding(new Thickness(10, 16, 10, 16))
            .FlexDirection(FlexDirection.Row)
            .Gap(16f)
            .AlignItems(AlignItems.Center)
            .Pressable(() => { })
            .OnHover(b => b.Background(p.CardHover))
            .AccessibleRole(AccessibilityRole.Button)
            .AccessibleName(title)
            // The line under the title, which the button's name hides: TalkBack read
            // "Accessibility" alone (a Galaxy S25).
            .AccessibleDescription(description)
            .Children(
                IconRenderer.Draw(icon, 20f, p.TextPrimary),
                Flex.Column(gap: 2f).FlexGrow(1).Children(
                    F.Body(p, title),
                    F.Secondary(p, description)),
                IconRenderer.Draw(Icons.ChevronRight, 12f, p.TextSecondary));

    // ──────────────────────────────────────────────────────────────────────
    // Controls gallery
    // ──────────────────────────────────────────────────────────────────────

    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    public static Element Gallery(FluentApp app, FluentPalette p)
    {
        var input = TextInput.New("")
            .PlaceholderText("Type something")
            .Width(240f);

        var combo = Dropdown.New(["Never", "When plugged in", "Always"], app.ComboChoice)
            .Changed(i => app.ComboChoice = i)
            .AccessibleName("Download updates");

        var volume = Slider.New(app.Volume, 0, 100)
            .OnValueChanged(v => app.Volume = v)
            .AccessibleName("Volume")
            .Width(260f);
        volume.ThumbRadius = 10f;

        var hours = RangeSlider.New(app.HoursFrom, app.HoursTo, 0, 24)
            .MinimumGap(1)
            .HandleNames("From", "To")
            .OnValueChanged((from, to) => { app.HoursFrom = from; app.HoursTo = to; })
            .AccessibleName("Active hours")
            .Width(260f);
        hours.ThumbRadius = 10f;

        var items = new List<Element>
        {
            F.Title(p, "Controls gallery").Margin(new Thickness(0, 0, 8, 0)),
            F.Body(p, "Everything below is either a HultUI widget pointed at the Fluent palette "
                    + "or a Fluent shape composed from boxes. Both kinds are on this page on purpose.")
                .TextColor(p.TextSecondary).Margin(new Thickness(0, 0, 24, 0)),
        };

        if (app.InfoBarShown)
        {
            items.Add(F.InfoBar(p, F.Severity.Informational, "Heads up.",
                "This InfoBar can be dismissed, and it will come back when you switch pages.",
                () => app.InfoBarShown = false));
            items.Add(Box.New().Height(8f).FlexShrink(0));
        }

        items.Add(F.InfoBar(p, F.Severity.Success, "Saved.", "Your changes were written to disk."));
        items.Add(F.InfoBar(p, F.Severity.Warning, "Low disk space.", "12 GB remaining on drive C."));
        items.Add(F.InfoBar(p, F.Severity.Error, "Could not connect.", "The host refused the connection."));

        items.Add(Section(p, "Buttons",
            Flex.Row(gap: 8f).FlexWrap(FlexWrap.Wrap).AlignItems(AlignItems.Center).Children(
                F.Button(p, "Accent button", app.CountClick, accent: true),
                F.Button(p, "Standard button", app.CountClick),
                F.Button(p, "With an icon", app.CountClick, icon: Icons.Update),
                F.SubtleIconButton(p, Icons.Search, "Search", app.CountClick),
                FlyoutButton(p, app),
                F.Body(p, $"Clicked {app.ClickCount} times").TextColor(p.TextSecondary).WithRef(app.ClickLabel))));

        items.Add(Section(p, "Toggles and selection",
            Flex.Row(gap: 40f).FlexWrap(FlexWrap.Wrap).Children(
                Flex.Column(gap: 12f).Children(
                    ToggleRow(p, "Wi-Fi", app.ToggleA, v => app.ToggleA = v),
                    ToggleRow(p, "Airplane mode", app.ToggleB, v => app.ToggleB = v)),
                Flex.Column(gap: 12f).Children(
                    Checkbox.New(app.CheckA, "Show hidden files").OnCheckedChanged(v => app.CheckA = v),
                    Checkbox.New(app.CheckB, "Use compact spacing").OnCheckedChanged(v => app.CheckB = v)),
                Flex.Column(gap: 12f).Children(
                    RadioButton.New("cadence", app.RadioChoice == 0, "Every hour")
                        .OnRadioChanged(_ => app.RadioChoice = 0),
                    RadioButton.New("cadence", app.RadioChoice == 1, "Every day")
                        .OnRadioChanged(_ => app.RadioChoice = 1),
                    RadioButton.New("cadence", app.RadioChoice == 2, "Never")
                        .OnRadioChanged(_ => app.RadioChoice = 2)))));

        items.Add(Section(p, "Choices",
            Flex.Row(gap: 24f).FlexWrap(FlexWrap.Wrap).AlignItems(AlignItems.Center).Children(
                Segmented.New(["Day", "Week", "Month"], app.CalendarView)
                    .Changed(i => app.CalendarView = i)
                    .AccessibleName("Calendar view"),
                Flex.Row(gap: 4f).AlignItems(AlignItems.Center).Children(
                    ToggleButton.New("Bold", app.Bold, ButtonVariant.Ghost).OnToggled(on => app.Bold = on),
                    ToggleButton.New("Italic", app.Italic, ButtonVariant.Ghost).OnToggled(on => app.Italic = on),
                    F.Body(p, "Sample text").FontWeight(app.Bold ? FontWeight.Bold : FontWeight.Regular).Italic(app.Italic)
                        .Margin(new Thickness(0, 0, 0, 8))),
                MultiSelect.New(Days, app.QuietDays)
                    .Changed(days => app.QuietDays = days)
                    .Summarize(days => days.Count == Days.Length ? "Every day" : string.Join(", ", days.Select(d => Days[d][..3])))
                    .Width(220f)
                    .AccessibleName("Quiet days"))));

        items.Add(Section(p, "Text and lists",
            Flex.Row(gap: 12f).FlexWrap(FlexWrap.Wrap).AlignItems(AlignItems.Center).Children(
                input, combo)));

        // The marker shows the colour while it is being chosen, and the card through it.
        items.Add(Section(p, "Color",
            Flex.Row(gap: 16f).FlexWrap(FlexWrap.Wrap).AlignItems(AlignItems.Center).Children(
                ColorPicker.New(app.Highlight).AllowAlpha()
                    .Changed(c => app.Highlight = c)
                    .AccessibleName("Highlight color"),
                Box.New().FlexShrink(0)
                    .Padding(new Thickness(4, 8, 4, 8))
                    .CornerRadius(Fluent.ControlRadius)
                    .Background(app.Highlight)
                    .Children(F.Body(p, "Highlighted text")))));

        items.Add(Section(p, "Table",
            Flex.Column(gap: 0).Height(250f).Children(
                app.Downloads.Header(),
                DownloadRows(app, p).FlexGrow(1))));

        items.Add(Section(p, "Ranges",
            Flex.Column(gap: 16f).Children(
                Flex.Row(gap: 16f).AlignItems(AlignItems.Center).Children(
                    volume,
                    F.Body(p, $"{app.Volume:0}").TextColor(p.TextSecondary)),
                Flex.Row(gap: 16f).AlignItems(AlignItems.Center).Children(
                    hours,
                    F.Body(p, $"Active from {app.HoursFrom:0}:00 to {app.HoursTo:0}:00").TextColor(p.TextSecondary)),
                Flex.Column(gap: 8f).Children(
                    F.Secondary(p, "Downloading update — 68%"),
                    F.ProgressBar(p, 0.68f)))));

        int notifying = (app.NotifyMail ? 1 : 0) + (app.NotifyCalendar ? 1 : 0) + (app.NotifyStore ? 1 : 0);
        items.Add(Box.New().Height(24f).FlexShrink(0));
        items.Add(F.SectionHeader(p, "Expander"));
        items.Add(F.Expander(p, Icons.Notifications, "Notifications",
            app.ExpanderOpen
                ? "Showing per-app settings"
                : $"{notifying} {(notifying == 1 ? "app" : "apps")} allowed to notify you",
            app.ExpanderOpen, v => app.ExpanderOpen = v,
            ToggleRow(p, "Mail", app.NotifyMail, v => app.NotifyMail = v),
            ToggleRow(p, "Calendar", app.NotifyCalendar, v => app.NotifyCalendar = v),
            ToggleRow(p, "Store", app.NotifyStore, v => app.NotifyStore = v)));

        return Column([.. items]);
    }

    /// <summary>The gallery's table's rows: one is chosen by a press, and by the arrow keys, Home and End
    /// while the table has the keyboard. A screen reader reads the row, and its cells one by one.</summary>
    private static VirtualListElement<FluentApp.Download> DownloadRows(FluentApp app, FluentPalette p)
    {
        var rows = app.Downloads.Sort(FluentApp.DownloadRows);
        var list = app.Downloads.Body(FluentApp.DownloadRows)
            .SelectedIndex(Chosen())
            .SelectionHighlight(p.SubtleHover, 4f)
            .OnActivateItem(row => app.ChosenDownload = row)
            .OnKeyDown(e =>
            {
                int next = e.Key switch
                {
                    KeyCode.Up => Math.Max(0, Chosen() - 1),
                    KeyCode.Down => Math.Min(rows.Count - 1, Chosen() + 1),
                    KeyCode.Home => 0,
                    KeyCode.End => rows.Count - 1,
                    _ => -1,
                };
                if (next < 0 || e.Modifiers != KeyModifiers.None) return;
                e.Handled = true;
                app.ChosenDownload = rows[next];
            })
            .AccessibleName("Downloads");
        list.IsFocusable = true;
        return list;

        int Chosen()
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] == app.ChosenDownload) return i;
            return -1;
        }
    }

    /// <summary>A button with a flyout under it — the framework's popover in WinUI's look.</summary>
    private static Element FlyoutButton(FluentPalette p, FluentApp app)
    {
        var button = F.Button(p, "Empty bin", () => { });
        button.On<ClickEvent>(e => app.EmptyBinFlyout.Toggle(e.CurrentTarget));
        button.AccessibleExpanded = app.EmptyBinFlyout.IsOpen;
        return button;
    }

    private static Element ToggleRow(FluentPalette p, string label, bool on, Action<bool> onChanged) =>
        Flex.Row(gap: 12f).FlexShrink(0).AlignItems(AlignItems.Center).Children(
            F.ToggleSwitch(p, on, onChanged, label),
            F.Body(p, label));

    // ──────────────────────────────────────────────────────────────────────
    // Form
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>Fields that say their label, that they are required and what is wrong with them to a screen
    /// reader. The same as the reader VM's native form (scripts/reader-vm/guest/winui-reference --form),
    /// which they are compared with.</summary>
    public static Element Form(FluentApp app, FluentPalette p)
    {
        string? postcode = app.FormPostcode.Length == 5 && app.FormPostcode.All(char.IsAsciiDigit) ? null : "Enter five digits.";
        string? country = app.FormCountry >= 0 ? null : "Choose a country.";
        string? terms = app.FormTerms ? null : "Accept the terms.";
        string? age = app.FormAge.Length == 0 || int.TryParse(app.FormAge, out _) ? null : "Enter your age in years.";
        var nickname = TextInput.New(app.FormNickname).OnTextChanged(v => app.FormNickname = v).Width(280f);
        nickname.On<BlurEvent>(_ => app.FormNicknameError = app.FormNickname.All(char.IsLetter) ? null : "Use letters only.");

        return Column(
            F.Title(p, "Form").Margin(new Thickness(0, 0, 8, 0)),
            F.Body(p, "Each label names its field, and each field says itself whether it is required and "
                    + "what is wrong with it. Send goes to the first field with an error.")
                .TextColor(p.TextSecondary).Margin(new Thickness(0, 0, 16, 0)),
            F.Card(p).Padding(new Thickness(20, 20, 20, 20)).Children(
                Flex.Column(gap: 16f).AlignItems(AlignItems.FlexStart).WithRef(app.FormFields).Children(
                    Field.New("Email address", TextInput.New(app.FormEmail).OnTextChanged(v => app.FormEmail = v).Width(280f))
                        .Required().Error(app.FormEmailError),
                    Field.New("Postcode", TextInput.New(app.FormPostcode).OnTextChanged(v => app.FormPostcode = v).Width(280f)).Error(postcode),
                    Field.New("Nickname", nickname).Error(app.FormNicknameError),
                    Field.New("Country", Dropdown.New(["Denmark", "Norway", "Sweden"], app.FormCountry)
                        .Changed(i => app.FormCountry = i).Width(280f)).Required().Error(country),
                    Field.New(Checkbox.New(app.FormTerms, "Terms").OnCheckedChanged(v => app.FormTerms = v)).Required().Error(terms),
                    Field.New("Age", TextInput.New(app.FormAge).OnTextChanged(v => app.FormAge = v).Width(280f)).Error(age),
                    Agreement(app, p),
                    Button.New("Send").OnClick(_ =>
                    {
                        app.FormEmailError = app.FormEmail.Contains('@') ? null : "Enter an address with an @.";
                        Field.FocusFirstError(app.FormFields.Current);
                    }))),
            // In another language than the app: a screen reader is told so of each.
            F.Card(p).Margin(new Thickness(8, 0, 0, 0)).Padding(new Thickness(20, 20, 20, 20)).Children(
                Flex.Column(gap: 16f).AlignItems(AlignItems.FlexStart).Children(
                    F.Body(p, "Tout est bien qui finit bien.").Language("fr"),
                    Field.New("Your answer in French", TextInput.New(app.FormFrench).OnTextChanged(v => app.FormFrench = v)
                        .Width(280f).Language("fr")))));
    }

    /// <summary>Links in a text: Tab stops at each, Enter opens it, and a reader finds each as a link.</summary>
    private static Element Agreement(FluentApp app, FluentPalette p)
    {
        const string text = "By signing up you accept the terms of use and the privacy policy.";
        TextLink To(string words) => new(text.IndexOf(words, StringComparison.Ordinal), words.Length, words);
        return F.Body(p, text)
            .Links([To("terms of use"), To("privacy policy")], words => app.FormLinks.Current?.Announce($"Opened the {words}"))
            .Width(280f).WithRef(app.FormLinks);
    }

    // ──────────────────────────────────────────────────────────────────────
    // Rich text
    // ──────────────────────────────────────────────────────────────────────

    public static Element RichText(FluentApp app, FluentPalette p)
    {
        var doc = app.Notes;
        int words = doc.ToPlainText().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        var editor = RichTextEditor.New(doc)
            .OnDocumentChanged(d => app.Notes = d)
            .OnSelectionChanged(app.Refresh)
            .OnLinkRequested(app.NotesToolbar.OpenLinkEditor)
            .OnImageRequested(app.NotesToolbar.OpenPictureEditor)
            .Images(app.Picture)
            .OnImagePasted(app.StorePicture, e => app.NotesExported = "Could not add the picture: " + e.Message)
            .HighlightSearch(app.NotesFind.IsOpen ? app.NotesFind.Search : null)
            .OnLinkActivated(url => app.ClickCount++)
            .SpellCheck()
            .ReadOnly(app.NotesReadOnly)
            .PlaceholderText("Write something. # for a heading, - for a list, **bold**.")
            .AutoHeight(320, 640)
            .AutomationId("notes-editor");
        // The toolbar reads the editor on screen through the ref, so it is built before the ref
        // moves to this freshly built one.
        var toolbar = app.NotesToolbar.Build();
        editor.WithRef(app.NotesEditor);

        return Column(
            F.Title(p, "Rich text").Margin(new Thickness(0, 0, 8, 0)),
            F.Body(p, "A RichTextEditor and its toolbar, on the framework's text pipeline. Markdown "
                    + "shortcuts work as you type, Ctrl+B/I/U format, Ctrl+K adds a link, Ctrl+F "
                    + "finds, and Tab nests a list item. In a table, Tab moves cell to cell and the "
                    + "context menu adds rows and columns. A picture's address is a file path here, and "
                    + "one that is pasted, a screenshot say, is kept as a file. A misspelled word gets a "
                    + "wavy line, and its context menu corrects it.")
                .TextColor(p.TextSecondary).Margin(new Thickness(0, 0, 16, 0)),
            Section(p, "Editor",
                Flex.Column(gap: 10f).Children([
                    toolbar,
                    .. app.NotesFind.IsOpen ? [app.NotesFind.Build()] : Array.Empty<Element>(),
                    editor,
                    Flex.Row(gap: 24f).AlignItems(AlignItems.Center).Children(
                        ToggleRow(p, "Read only", app.NotesReadOnly, v => app.NotesReadOnly = v),
                        F.Body(p, $"{words} words, {doc.BlockCount} blocks").TextColor(p.TextSecondary)),
                    // Written out for other programs: a web page, or RTF for a word processor.
                    Flex.Row(gap: 8f).AlignItems(AlignItems.Center).Children([
                        F.Button(p, "Save as HTML…", () => app.ExportNotes(rtf: false)),
                        F.Button(p, "Save as RTF…", () => app.ExportNotes(rtf: true)),
                        .. app.NotesExported is { } exported
                            ? [F.Body(p, exported).TextColor(p.TextSecondary).Margin(new Thickness(0, 0, 0, 8)).AutomationId("notes-exported")]
                            : Array.Empty<Element>()])])),
            // The same document as HultUI.RichText.Markdown writes it, as you type.
            Section(p, "As Markdown",
                TextArea.New(HultUI.RichText.Markdown.RichMarkdown.Write(doc)).ReadOnly()
                    .FontFamily("monospace").FontSize(13f).Height(260f)
                    .AutomationId("notes-markdown")));
    }

    /// <summary>What the rich text page opens with: one of everything.</summary>
    public static Core.RichText.RichDocument NotesSample()
    {
        const string intro = "Text can be bold, italic, underlined, struck, code or a link to the docs.";
        int At(string word) => intro.IndexOf(word, StringComparison.Ordinal);
        Core.RichText.RichSpan S(string word, Core.RichText.RichMarks marks) => new(At(word), word.Length, marks);
        return new Core.RichText.RichDocument(
        [
            Core.RichText.RichBlock.Heading(1, "Meeting notes"),
            Core.RichText.RichBlock.Paragraph(intro,
                S("bold", new(Core.RichText.InlineStyle.Bold)),
                S("italic", new(Core.RichText.InlineStyle.Italic)),
                S("underlined", new(Core.RichText.InlineStyle.Underline)),
                S("struck", new(Core.RichText.InlineStyle.Strike)),
                S("code", new(Core.RichText.InlineStyle.Code)),
                S("a link to the docs", new(Link: "https://example.org/docs"))),
            Core.RichText.RichBlock.Heading(2, "Decisions"),
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.BulletItem, "Ship the editor behind a flag"),
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.BulletItem, "Markdown in and out", indent: 1),
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.NumberedItem, "Write the plan"),
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.NumberedItem, "Build it"),
            Core.RichText.RichBlock.Heading(2, "To do"),
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.TaskItem, "Layout and caret") with { Checked = true },
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.TaskItem, "Markdown package"),
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.Quote, "Make it work, make it right, make it fast."),
            Core.RichText.RichBlock.Of(Core.RichText.BlockKind.CodeBlock, "var editor = RichTextEditor.New(doc);") with { Info = "cs" },
            Core.RichText.RichBlock.Heading(2, "Who does what"),
            .. Cells(3,
                "Owner", "Task", "Days",
                "Ana", "Pictures as blocks", "2",
                "Bo", "Tables, with Tab between the cells", "3"),
            Core.RichText.RichBlock.Picture(new Core.RichText.RichImage("sample:aurora", "A green and violet aurora over hills")),
        ]);

        // A table `columns` wide, row by row; its last column right-aligned, as numbers are.
        static IEnumerable<Core.RichText.RichBlock> Cells(int columns, params string[] texts) =>
            texts.Select((t, i) => Core.RichText.RichBlock.Cell(i / columns, i % columns, t) with
            {
                Align = i % columns == columns - 1 ? Core.RichText.BlockAlign.End : Core.RichText.BlockAlign.Start,
            });
    }

    /// <summary>A picture drawn here rather than loaded: an aurora over hills, for the notes.</summary>
    public static IImageSource Aurora(int width, int height) =>
        SkiaImageSource.FromPixels(AuroraPixels(width, height), width, height, width * 4, PixelFormat.Rgba8888);

    /// <summary>The aurora as a PNG file, for an export to embed.</summary>
    public static byte[] AuroraPng(int width, int height)
    {
        var info = new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque);
        using var image = SkiaSharp.SKImage.FromPixelCopy(info, AuroraPixels(width, height), width * 4);
        using var png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static byte[] AuroraPixels(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float u = (float)x / width, v = (float)y / height;
                // Night sky, deepening upwards; a green band with violet at its top edge.
                float band = MathF.Exp(-MathF.Pow((v - 0.35f - 0.12f * MathF.Sin(u * 7f)) / 0.12f, 2));
                float r = 10 + 60 * band * v + 30 * (1 - v);
                float g = 18 + 200 * band;
                float b = 40 + 90 * band * (1 - v) + 60 * (1 - v);
                // Hills along the bottom.
                if (v > 0.78f + 0.08f * MathF.Sin(u * 5f + 1f)) (r, g, b) = (12, 22, 26);
                int at = (y * width + x) * 4;
                pixels[at] = (byte)Math.Clamp(r, 0, 255);
                pixels[at + 1] = (byte)Math.Clamp(g, 0, 255);
                pixels[at + 2] = (byte)Math.Clamp(b, 0, 255);
                pixels[at + 3] = 255;
            }
        return pixels;
    }

    /// <summary>A gallery section: a bold label, then a card holding the specimens.</summary>
    private static Element Section(FluentPalette p, string title, Element content) =>
        Flex.Column(gap: 8f).FlexShrink(0).Margin(new Thickness(24, 0, 0, 0)).Children(
            // Held at the top of the page while its card scrolls under it, until the section
            // ends; on the page's own fill, so the card does not show through.
            Box.New().Background(p.Layer).Padding(new Thickness(0, 0, 8, 0)).Sticky()
                .AutomationId("section-" + title).Children(F.SectionHeader(p, title)),
            F.Card(p).Padding(new Thickness(20, 20, 20, 20)).Children(content));

    // ──────────────────────────────────────────────────────────────────────
    // About
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>What Settings' own About page has: text to select and copy, with the mouse, by Shift and the
    /// arrows once Tab has reached it, or by a screen reader, which reads it by line and word.</summary>
    public static Element About(FluentApp app, FluentPalette p) =>
        Column(
            F.Title(p, "About").Margin(new Thickness(0, 0, 24, 0)),

            F.Card(p).Padding(new Thickness(20, 20, 20, 20)).Gap(12f).Children(
                F.Subtitle(p, "What this sample is"),
                F.Body(p,
                    "A HultUI app dressed in the Windows 11 design language. There is no WinUI, "
                    + "no XAML and no WinRT anywhere in it — the window is borderless, the "
                    + "caption bar is HultUI elements, and every surface below it is a box with "
                    + "a colour and a corner radius.")
                    .TextColor(p.TextSecondary).LineHeight(20f).Selectable(),
                F.Body(p,
                    "The values are Microsoft's published ones where they exist. Look at "
                    + "Fluent.cs and you will find CardBackgroundFillColorDefault and "
                    + "ControlStrokeColorSecondary under those names, so the sample can be "
                    + "checked against the real colour table rather than taken on trust.")
                    .TextColor(p.TextSecondary).LineHeight(20f).Selectable()),

            Box.New().Height(24f).FlexShrink(0),
            F.SectionHeader(p, "Specifications"),
            SpecRow(p, Icons.Gallery, "Framework", "HultUI, retained mode, Skia renderer"),
            SpecRow(p, Icons.Font, "Type", IconRenderer.UseSegoe
                ? "Segoe UI Variable Text and Display"
                : "Platform default — Segoe UI Variable is a Windows font"),
            SpecRow(p, Icons.Color, "Icons", IconRenderer.UseSegoe
                ? "Segoe Fluent Icons"
                : "Phosphor — Segoe Fluent Icons was not found on this machine"),
            SpecRow(p, Icons.Layers, "Backdrop", "A flat colour standing in for Mica"),
            SpecRow(p, Icons.Personalize, "Accent", AccentPreset.All[app.AccentIndex].Name),

            Box.New().Height(24f).FlexShrink(0),
            F.InfoBar(p, F.Severity.Informational, "One thing is faked.",
                "Mica samples the desktop wallpaper and blurs it. Nothing here can see the "
                + "wallpaper, so the backdrop is the flat colour Mica lands on — measured off "
                + "the WinUI Gallery, where the whole top and left is a uniform #202020."));

    private static Element SpecRow(FluentPalette p, Icon icon, string label, string value) =>
        F.Card(p)
            .MinHeight(52f)
            .Padding(new Thickness(8, 16, 8, 16))
            .FlexDirection(FlexDirection.Row)
            .Gap(16f)
            .AlignItems(AlignItems.Center)
            .Children(
                IconRenderer.Draw(icon, 16f, p.TextSecondary),
                F.Body(p, label).Width(140f),
                F.Body(p, value).TextColor(p.TextSecondary).FlexGrow(1).Selectable());

    // ──────────────────────────────────────────────────────────────────────

    /// <summary>The page column. 4px between cards is the Windows 11 Settings rhythm — close
    /// enough that a run of cards reads as one list, far enough that each keeps its own edge.</summary>
    private static Element Column(params Element[] children) =>
        Flex.Column(gap: 4f).FlexShrink(0).Children(children);

    private static Color Mix(Color a, Color b, float t) => new(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t),
        a.A);
}
