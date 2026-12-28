using Aperture.Core;
using Aperture.Core.Requests;
using Aperture.Theme;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace Aperture;

/// <summary>The two small views: search, and what the app knows about this server.</summary>
public sealed partial class ApertureApp
{
    // ── Search ───────────────────────────────────────────────────────────

    private readonly HultUI.Core.Reactivity.Ref<TextInputElement> _searchField = new();

    /// <summary>Set when the Search view is opened, cleared once the field has the
    /// keyboard. Focus is taken in <see cref="OnAfterBuild"/> rather than during the build:
    /// the element does not exist until the tree is mounted.</summary>
    private bool _pendingSearchFocus;

    /// <summary>Called from the app's own OnAfterBuild — a component has one.</summary>
    private void FocusPendingSearchField()
    {
        if (!_pendingSearchFocus) return;
        _pendingSearchFocus = false;
        _searchField.Current?.Focus();
    }

    private Element BuildSearchView()
    {
        EnsureSearch();

        var column = Flex.Column(gap: Halide.S4).FlexGrow(1)
            .Padding(new Thickness(Halide.PageSide, Halide.ScrollerSide, Halide.PageSide, Halide.PageSide));

        var field = TextInput.New(_searchTerm)
            .PlaceholderText("Search films, series and episodes")
            .OnTextChanged(v => { SetSearchTerm(v); })
            .Height(Dimension.Px(40)).FlexShrink(0)
            .TextColor(Halide.Text)
            .AutomationId("search-input")
            .WithRef(_searchField);
        // Not as far to the right as the results' scrollbar.
        if (Halide.Narrow) field.Width(Dimension.Px(Halide.ContentWidth));
        field.AccessibleName = "Search";
        field.On<KeyDownEvent>(e =>
        {
            if (e.Key == KeyCode.Escape) { SetSearchTerm(""); e.Handled = true; }
            // On a D-pad, Down from the field goes to the first result, where the window's rule took the
            // one under the middle of the wide field (the user's choice, on a Shield TV).
            else if (e.Key == KeyCode.Down && _window.ArrowKeysMoveFocus && e.Modifiers == KeyModifiers.None
                && _cursorKey.StartsWith("search:", StringComparison.Ordinal) && _cursorItems.Count > 0)
            {
                MoveCursorTo(0);
                e.Handled = true;
                e.StopPropagation = true;
            }
        });
        field.Key = "search-input";
        column.AddChild(field);

        var term = _searchTerm.Trim();
        if (term.Length < 2)
        {
            column.AddChild(Hint(Icons.Search, "Type at least two letters."));
            return column;
        }

        // The request server answers the same search, for what the library does not have
        // — which is exactly when a search comes back empty and someone wants to ask for it.
        EnsureRequestSearch(term);
        var library = SearchResults;
        IReadOnlyList<DiscoverItem> elsewhere = _requestServer is null ? [] : RequestSearchResults;

        // The field keeps the keyboard while you type; the arrows walk the results only
        // once one has been reached, which is why the cursor starts unset. One walk, both
        // sections, in the order drawn. Before the cards are made: a card asks the list what it is
        // to the keyboard (MarkOf), and made first, against the last list, the first result was no
        // stop, so neither Tab nor a TV's D-pad could reach the results from the field.
        var walk = new List<object>(library.Count + elsewhere.Count);
        walk.AddRange(library);
        walk.AddRange(elsewhere);
        SetCursorList($"search:{term}:{library.Count}:{elsewhere.Count}", walk, VisibleCards(Halide.Poster(140f)));

        var scroll = ScrollView.Vertical().FlexGrow(1);
        var sections = Flex.Column(gap: Halide.S5);

        if (SearchIsLoading && library.Count == 0)
            sections.AddChild(Hint(Icons.Loading, $"Searching {_library?.Server.Name}…"));
        else if (library.Count == 0)
            sections.AddChild(Hint(Icons.Warning, _requestServer is null
                ? $"Nothing matches “{term}”."
                : $"Nothing in your library matches “{term}”."));
        else
        {
            var heading = $"{library.Count} result{(library.Count == 1 ? "" : "s")}";
            if (_requestServer is not null) heading += " in your library";
            sections.AddChild(Ui.SectionHeading(heading));
            // A wrap of posters: a search crosses libraries, so the shelf shape is the one
            // thing every result has in common.
            sections.AddChild(PosterWrap(library.Count, i => PosterCard(library[i], Halide.Poster(140f), cursorIndex: i)));
        }

        if (_requestServer is not null)
        {
            var section = Flex.Column(gap: Halide.S3).AutomationId("search-requestable");
            if (RequestSearchLoading && elsewhere.Count == 0)
                section.AddChild(Hint(Icons.Loading, $"Asking {RequestServerTitle}…"));
            else if (elsewhere.Count > 0)
            {
                section.AddChild(Ui.SectionHeading($"Not in your library · {RequestServerTitle}"));
                int offset = library.Count;
                section.AddChild(PosterWrap(elsewhere.Count,
                    i => DiscoverCard(elsewhere[i], Halide.Poster(140f), cursorIndex: offset + i)));
            }
            sections.AddChild(section);
        }

        scroll.AddChild(sections);
        column.AddChild(scroll);
        return column;
    }

    private static Element PosterWrap(int count, Func<int, Element> card)
    {
        var wrap = Flex.Row(gap: Halide.PosterGap).AlignItems(AlignItems.FlexStart);
        wrap.Flex.Wrap = FlexWrap.Wrap;
        wrap.Gap(Halide.PosterGap);
        for (int i = 0; i < count; i++) wrap.AddChild(card(i));
        return wrap;
    }

    private static Element Hint(string glyph, string text)
    {
        var row = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center).FlexShrink(0);
        row.AddChild(Ui.Icon(glyph, 14f, Halide.TextFaint));
        row.AddChild(Text.New(text).FontSize(12.5f).TextColor(Halide.TextMuted));
        return row;
    }

    // ── One person, and what has been hearted ────────────────────────────

    /// <summary>Everything the server credits this person with, newest first.</summary>
    private Element BuildPersonView(Route route)
    {
        var personId = route.Id!;
        EnsurePersonItems(personId);
        return ShelfView(route.Title ?? "Person", PersonItems, PersonItemsLoading,
            "person-view", Icons.User,
            emptyHeadline: $"Nothing here credits {route.Title}",
            emptyHint: "The server knows the name, but nothing in your libraries lists it.");
    }

    private Element BuildFavouritesView()
    {
        EnsureFavourites();
        return ShelfView("Favourites", Favourites, FavouritesLoading,
            "favourites-view", Icons.FavoriteOn,
            emptyHeadline: "Nothing hearted yet",
            emptyHint: "The heart on a film or series puts it here.");
    }

    /// <summary>Home's Continue watching row in full: the same stills, with their progress
    /// bars, as a wrap.</summary>
    private Element BuildContinueWatchingView()
    {
        EnsureResumeAll();
        return ShelfView("Continue watching", ResumeAll, ResumeAllLoading,
            "continue-watching-view", Icons.Play,
            emptyHeadline: "Nothing half-watched",
            emptyHint: "Something stopped partway through lands here.",
            stills: true);
    }

    /// <summary>Home's Next up row in full: the next episode of every series being
    /// watched, as posters, as on the row.</summary>
    private Element BuildNextUpView()
    {
        EnsureNextUpAll();
        return ShelfView("Next up", NextUpAll, NextUpAllLoading,
            "next-up-view", Icons.Shows,
            emptyHeadline: "Nothing up next",
            emptyHint: "Finish an episode and the one after it lands here.");
    }

    /// <summary>
    /// A titled wrap of posters over a list that is already loaded in full — a person's
    /// credits, the favourites, what is part-watched (as stills). Not the library grid:
    /// these lists are tens of items, not thousands, so they need no virtualization and no
    /// paging, and a wrap reads better than a strict grid when the count is odd.
    /// </summary>
    private Element ShelfView(string title, IReadOnlyList<MediaItem> items, bool loading,
        string automationId, string glyph, string emptyHeadline, string emptyHint, bool stills = false)
    {
        var column = Flex.Column(gap: Halide.S4).FlexGrow(1).AutomationId(automationId);

        var bar = PageBar();
        bar.AddChild(Ui.IconButton(Icons.Back, "Back (Esc)", () => GoBack(), 15f, Halide.TextMuted,
            automationId + "-back"));
        AddBarTitle(bar, title, items.Count > 0 ? Ui.Mono(items.Count.ToString(), 11.5f, Halide.TextFaint) : null);
        column.AddChild(bar);

        if (items.Count == 0)
        {
            var empty = Flex.Column(gap: Halide.S2).FlexGrow(1)
                .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center);
            empty.AddChild(Ui.Icon(loading ? Icons.Loading : glyph, 24f, Halide.TextFaint));
            empty.AddChild(Text.New(loading ? "Asking the server…" : emptyHeadline)
                .FontSize(15f).FontWeight(FontWeight.SemiBold).TextColor(Halide.TextDim));
            if (!loading)
                empty.AddChild(Text.New(emptyHint).FontSize(12f).TextColor(Halide.TextMuted));
            column.AddChild(empty);
            return column;
        }

        var scroll = ScrollView.Vertical().FlexGrow(1);
        var wrap = Flex.Row(gap: Halide.PosterGap).AlignItems(AlignItems.FlexStart)
            .Padding(new Thickness(0, Halide.PageSide, Halide.PageSide, Halide.PageSide));
        wrap.Flex.Wrap = FlexWrap.Wrap;
        wrap.Gap(Halide.PosterGap);
        SetCursorList(automationId, items, VisibleCards(stills ? Halide.StillWidth : Halide.Poster(150f)));
        for (int i = 0; i < items.Count; i++)
            wrap.AddChild(stills ? StillCard(items[i], cursorIndex: i) : PosterCard(items[i], Halide.Poster(150f), cursorIndex: i));
        scroll.AddChild(wrap);
        column.AddChild(scroll);
        return column;
    }

    // ── Settings ─────────────────────────────────────────────────────────

    /// <summary>
    /// What this app knows and where it keeps it — deliberately a page of facts rather
    /// than a page of switches. The two things worth changing here are the session and
    /// the library data, and both are one button.
    /// </summary>
    private Element BuildSettingsView()
    {
        var scroll = ScrollView.Vertical().FlexGrow(1);
        var page = Flex.Column(gap: Halide.S5).Padding(new Thickness(Halide.CloseSide))
            .MaxWidth(Dimension.Px(720));

        page.AddChild(Text.New("Settings").FontSize(20f).FontWeight(FontWeight.SemiBold).TextColor(Halide.Text).AccessibleRole(AccessibilityRole.Heading));

        if (_library is { } lib)
        {
            var server = Card("Server");
            server.AddChild(Row("Name", lib.Server.Name));
            server.AddChild(Row("Address", lib.Server.Address));
            server.AddChild(Row("Version", lib.Server.Version));
            server.AddChild(Row("Signed in as", lib.User.Name));
            server.AddChild(Row("This device", _settings.Device.DeviceName));
            page.AddChild(server);

            // Wraps: on a phone the two buttons do not fit side by side.
            var session = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
            session.Flex.Wrap = FlexWrap.Wrap;
            session.Gap(Halide.S2);
            session.AddChild(Ui.Button(ButtonVariant.Secondary, "Refresh everything", Refresh,
                "settings-refresh", Icons.Refresh));
            session.AddChild(Ui.Button(ButtonVariant.Danger, "Sign out", AskSignOut,
                "settings-signout", Icons.SignOut));
            page.AddChild(session);

            if (!IsOffline)
            {
                page.AddChild(RequestServerCard());
                page.AddChild(NewSeasonsSettingsCard());
            }
            if (DownloadsSettingsCard() is { } downloads) page.AddChild(downloads);
        }

        var storage = Card("Where things are kept");
        storage.AddChild(Row("Settings", ApertureSettings.DefaultPath));
        storage.AddChild(Row("Access token", TokenStore()));
        storage.AddChild(Row("Artwork", $"in memory, {_posters.PendingCount} loading"));
        if (_library is { } signedIn)
            storage.AddChild(Row("Seasons seen", new SeasonBaselineStore(_settings.Folder, signedIn.Server.Id,
                signedIn.User.Id.ToString("N")).Path));
        page.AddChild(storage);

        var playback = Card("Playback");
        playback.AddChild(Row("Decoder", _backends is null ? "no libmpv found" : "libmpv"));
        playback.AddChild(Row("Volume", $"{(int)Math.Round(_settings.Data.Volume * 100)}%"));
        playback.AddChild(SettingRow("Quality", QualityChip()));
        playback.AddChild(Text.New(_settings.Data.MaxStreamingKbps is null
                ? "The file as it is: the server sends it untouched and spends no CPU."
                : "A ceiling makes the server re-encode anything bigger — for a link that can't carry the original.")
            .FontSize(11.5f).TextColor(Halide.TextFaint));
        playback.AddChild(SettingRow("Intros and recaps", SkipChip("Intros and recaps", "settings-skip-intros",
            () => _settings.Data.SkipIntros, mode => _settings.Data.SkipIntros = mode)));
        playback.AddChild(SettingRow("Credits and previews", SkipChip("Credits and previews", "settings-skip-credits",
            () => _settings.Data.SkipCredits, mode => _settings.Data.SkipCredits = mode)));
        playback.AddChild(Text.New("Where the server has marked them, or the file has chapters named for them.")
            .FontSize(11.5f).TextColor(Halide.TextFaint));
        page.AddChild(playback);

        scroll.AddChild(page);
        return scroll;
    }

    private static BoxElement Card(string title)
    {
        var card = Flex.Column(gap: Halide.S2)
            .Padding(new Thickness(Halide.S4))
            .CornerRadius(Halide.Radius2)
            .Background(Halide.Surface)
            .BorderColor(Halide.Border).BorderWidth(1f);
        card.AddChild(Text.New(title).FontSize(13f).FontWeight(FontWeight.SemiBold).TextColor(Halide.TextDim).AccessibleRole(AccessibilityRole.Heading));
        return card;
    }

    /// <summary>A settings row whose right-hand side is something to press rather than
    /// something to read.</summary>
    private static Element SettingRow(string label, Element control)
    {
        if (!Halide.Phone) return LabelledRow(label, control);
        // On a phone the control keeps its own width under the label: stretched, a chip would
        // span the card.
        var column = Flex.Column(gap: 4).AlignItems(AlignItems.FlexStart);
        column.AddChild(Text.New(label).FontSize(12f).TextColor(Halide.TextMuted));
        column.AddChild(control);
        return column;
    }

    /// <summary>The streaming ceilings worth offering, coarsest first. Kilobits, because
    /// that is what the server's own settings page speaks.</summary>
    private static readonly (int? Kbps, string Label)[] QualityChoices =
    [
        (null, "Original"),
        (20_000, "20 Mbps"),
        (10_000, "10 Mbps"),
        (4_000, "4 Mbps"),
        (2_000, "2 Mbps"),
        (1_000, "1 Mbps"),
    ];

    internal static string QualityLabel(int? kbps) =>
        QualityChoices.FirstOrDefault(c => c.Kbps == kbps).Label ?? $"{kbps} kbps";

    private Element QualityChip()
    {
        return ChoiceChip("Quality", QualityLabel(_settings.Data.MaxStreamingKbps), "settings-quality", QualityMenu);
    }

    /// <summary>A setting's value, which opens a menu of the others.</summary>
    private Element ChoiceChip(string label, string value, string automationId, Func<IReadOnlyList<ContextMenuItem>> menu)
    {
        var chip = Box.New()
            .Padding(new Thickness(5, Halide.S3, 5, Halide.S3))
            .CornerRadius(Halide.Radius1)
            .BorderColor(Halide.Border).BorderWidth(1f)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(HultUI.Core.Accessibility.AccessibilityRole.ComboBox)
            .AccessibleName($"{label}: {value}")
            .AutomationId(automationId)
            .ContextMenu(menu)
            .Children(Ui.Line(value, 11.5f, Halide.TextDim));
        chip.Pressable(e => _window.OpenContextMenu(e.CurrentTarget, e.Position));
        return chip.HoverBg(Halide.Raised);
    }

    private IReadOnlyList<ContextMenuItem> QualityMenu()
    {
        var current = _settings.Data.MaxStreamingKbps;
        var items = new List<ContextMenuItem>();
        foreach (var (kbps, label) in QualityChoices)
        {
            var choice = kbps;
            items.Add(new ContextMenuItem
            {
                Label = label,
                IsChecked = current == choice,
                Action = () => SetMaxStreamingKbps(choice),
            });
        }
        return items;
    }

    private static Element Row(string label, string value) =>
        // A minimum width of 0: a value with a long unbroken word (a path's file name) shrinks
        // with the row and is cut by character, instead of holding the row at that word's width
        // and running past the card's edge.
        LabelledRow(label, Ui.Mono(value, 12f, Halide.TextDim).FlexShrink(1).MinWidth(Dimension.Px(0)));

    /// <summary>A label and what it labels: side by side, the label 130 wide; on a phone the label
    /// over it, since 130 beside it leaves the value about 80 DIP.</summary>
    private static Element LabelledRow(string label, Element content)
    {
        var name = Text.New(label).FontSize(12f).TextColor(Halide.TextMuted);
        if (Halide.Phone)
        {
            var column = Flex.Column(gap: 2).AlignItems(AlignItems.FlexStart);
            column.AddChild(name);
            column.AddChild(content.AlignSelf(AlignSelf.Stretch));
            return column;
        }
        var row = Flex.Row(gap: Halide.S4).AlignItems(AlignItems.Center);
        row.AddChild(name.Width(Dimension.Px(130)));
        row.AddChild(content);
        return row;
    }

    /// <summary>Where this platform keeps the access token: what CredentialStore.Default is.</summary>
    private static string TokenStore() =>
        OperatingSystem.IsAndroid() ? "the Android Keystore"
        : HultUI.CredentialStore.DefaultName ?? "not stored on this platform — you sign in each launch";
}
