using System.Globalization;
using Aperture.Core;
using Aperture.Theme;
using HultUI;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace Aperture;

/// <summary>
/// Show metadata: a page with everything the server knows about an item. What it scraped, its ids and
/// pages elsewhere, where it is, and what is in its files. Reached from the More button on an item's page
/// and from any card's menu; the refresh beside it is in ApertureApp.MetadataRefresh.cs.
///
/// <para>A page and not a dialog: a file with forty subtitle tracks is a long read, and a page scrolls,
/// has a place in Back's history and is laid out for a phone and a TV as every other one is.</para>
/// </summary>
public sealed partial class ApertureApp
{
    private readonly AsyncLoader<ItemMetadata?> _metadata = new(null);

    private void EnsureMetadata(string itemId)
    {
        if (_library is not { } lib) return;
        _metadata.Load(("metadata", _dataGeneration, itemId),
            () => Fetch<ItemMetadata?>(async () =>
            {
                var result = await lib.GetMetadataAsync(itemId).ConfigureAwait(false);
                return result.Ok
                    ? ApertureResult<ItemMetadata?>.Success(result.Value)
                    : result.As<ItemMetadata?>();
            }, null, "That item"));
    }

    // ── The way in ───────────────────────────────────────────────────────

    /// <summary>What a card's menu and the More button offer about an item's metadata. Nothing offline: the
    /// downloads keep no more of it than their own pages show.</summary>
    private List<ContextMenuItem> MetadataVerbs(MediaItem item)
    {
        var verbs = new List<ContextMenuItem>();
        if (IsOffline) return verbs;
        verbs.Add(new ContextMenuItem { Label = "Show metadata", Action = () => ShowMetadata(item) });
        if (CanRefreshMetadata)
            verbs.Add(new ContextMenuItem { Label = "Refresh metadata…", Action = () => OpenRefreshDialog(RefreshTarget.For(item)) });
        return verbs;
    }

    internal void ShowMetadata(MediaItem item) => Navigate(new Route(ApertureView.Metadata, item.Id, item.Name));

    /// <summary>The "…" after an item page's toggles: the things done to an item once in a while, which as
    /// buttons of their own would crowd the one that matters. Null when it would open on nothing.</summary>
    private Element? MoreButton(MediaItem item) => MetadataVerbs(item).Count == 0 ? null
        : MenuButton($"More for {item.Name}", "detail-more", () => MetadataVerbs(item));

    /// <summary>A "…" that opens a menu, at a click, a key, or the menu key: filled as the toggles it
    /// stands after, or <paramref name="plain"/> as a bar's icons are.</summary>
    private Element MenuButton(string name, string automationId, Func<IReadOnlyList<ContextMenuItem>> menu, bool plain = false)
    {
        var button = Flex.Row(gap: 0).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .CornerRadius(Halide.Radius1)
            .Cursor(CursorType.Pointer)
            .Tooltip("More")
            .AccessibleRole(AccessibilityRole.Button).AccessibleName(name)
            .AutomationId(automationId)
            .ContextMenu(menu);
        if (plain) button.Width(32).Height(32);
        else button.Padding(new Thickness(8, Halide.S3, 8, Halide.S3)).Background(Halide.Alpha(Halide.Text, 0.10));
        button.AddChild(Ui.Icon(Icons.More, 15f, plain ? Halide.TextMuted : Halide.TextDim));
        button.Pressable(e => _window.OpenContextMenu(e.CurrentTarget, e.Position));
        return plain ? button.HoverBg(Halide.Raised) : button;
    }

    // ── The page ─────────────────────────────────────────────────────────

    /// <summary>The widest the page gets: a line of an overview is read, not scanned.</summary>
    private const float MetadataWidth = 820f;

    private Element BuildMetadataView(Route route)
    {
        EnsureMetadata(route.Id!);
        // The last item's, while this one's is on its way.
        var metadata = _metadata.Value is { } loaded && loaded.Item.Id == route.Id ? loaded : null;

        var column = Flex.Column(gap: 0).FlexGrow(1);
        var scroll = ScrollView.Vertical().FlexGrow(1).AutomationId("metadata").AccessibleName("Metadata");
        var page = Flex.Column(gap: Halide.S5).Padding(new Thickness(Halide.CloseSide)).MaxWidth(Dimension.Px(MetadataWidth));

        // In what scrolls, so the keys scroll the page from the Back button, which has the keyboard as the
        // page opens. On a D-pad above it: there nothing in the page takes the focus, so the page itself
        // is what Down goes to, and its arrows scroll it (docs/FOCUS.md, "Scrolling with the keys").
        var header = MetadataHeader(route, metadata);
        if (_window.ArrowKeysMoveFocus)
        {
            // As wide as the page, and clear of the ring around what scrolls.
            column.AddChild(Box.New().FlexShrink(0).MaxWidth(Dimension.Px(MetadataWidth))
                .Padding(new Thickness(Halide.CloseSide, Halide.CloseSide, Halide.S3, Halide.CloseSide)).Children(header));
            page.Padding(new Thickness(Halide.S3, Halide.CloseSide, Halide.CloseSide, Halide.CloseSide));
        }
        else page.AddChild(header);

        if (metadata is null)
            page.AddChild(EmptyState(_metadata.IsLoading ? Icons.Loading : Icons.Warning,
                _metadata.IsLoading ? "Loading…" : "The metadata didn't load", null, "metadata-empty"));
        else
        {
            page.AddChild(AboutCard(metadata));
            if (ElsewhereCard(metadata) is { } elsewhere) page.AddChild(elsewhere);
            page.AddChild(OnTheServerCard(metadata));
            for (int i = 0; i < metadata.Files.Count; i++)
                page.AddChild(FileCard(metadata.Files[i], i, metadata.Files.Count));
        }

        scroll.AddChild(page);
        column.AddChild(scroll);
        return column;
    }

    private Element MetadataHeader(Route route, ItemMetadata? metadata)
    {
        var header = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center);
        header.AddChild(Ui.IconButton(Icons.Back, Ui.HasKeyboard ? "Back (Esc)" : "Back", () => GoBack(), 16f,
            Halide.Text, "metadata-back").FlexShrink(0));

        var words = Flex.Column(gap: 2).FlexGrow(1).FlexShrink(1).MinWidth(Dimension.Px(0));
        words.AddChild(Text.New(metadata?.Item.Name ?? route.Title ?? "Metadata")
            .FontSize(Halide.Narrow ? 16f : 20f).FontWeight(FontWeight.SemiBold).TextColor(Halide.Text)
            .MaxLines(2).TextOverflow(TextOverflow.Ellipsis).AccessibleRole(AccessibilityRole.Heading));
        words.AddChild(Ui.Line(metadata is null ? "Metadata" : "Metadata · " + KindName(metadata.Item), 12f, Halide.TextMuted));
        header.AddChild(words);

        if (metadata is not null && CanRefreshMetadata)
        {
            var target = RefreshTarget.For(metadata.Item);
            // The words beside the icon where there is room for them.
            header.AddChild(Halide.Phone
                ? Ui.IconButton(Icons.Refresh, "Refresh metadata", () => OpenRefreshDialog(target), 16f,
                    Halide.Text, "metadata-refresh").FlexShrink(0)
                : Ui.Button(ButtonVariant.Secondary, "Refresh metadata…", () => OpenRefreshDialog(target),
                    "metadata-refresh", Icons.Refresh).FlexShrink(0));
        }
        MarkArrivalFocus(header, verbs: 1);
        return header;
    }

    private static string KindName(MediaItem item) => item.Kind switch
    {
        MediaKind.Movie => "Film",
        MediaKind.Series => "Series",
        MediaKind.Season => item.SeriesName is { Length: > 0 } series ? "Season of " + series : "Season",
        MediaKind.Episode => string.Join(" · ", new[] { item.SeriesName, item.SubLine }.Where(s => s is { Length: > 0 })) is { Length: > 0 } where
            ? where : "Episode",
        MediaKind.BoxSet => "Collection",
        MediaKind.Folder => "Folder",
        _ => "Video",
    };

    private Element AboutCard(ItemMetadata metadata)
    {
        var item = metadata.Item;
        var card = Card("About");
        if (metadata.OriginalTitle != item.Name) Fact(card, "Original title", metadata.OriginalTitle);
        if (metadata.SortTitle != item.Name) Fact(card, "Sorted as", metadata.SortTitle);
        Fact(card, "Tagline", metadata.Tagline);
        Fact(card, item.Kind == MediaKind.Series ? "First aired" : item.Kind is MediaKind.Episode or MediaKind.Season ? "Aired" : "Released",
            MetadataText.Day(metadata.Released) ?? item.ProductionYear?.ToString(CultureInfo.InvariantCulture));
        Fact(card, "Ended", MetadataText.Day(metadata.Ended));
        Fact(card, "Airs", string.Join(" at ", new[] { string.Join(", ", metadata.AirDays), metadata.AirTime }.Where(s => s is { Length: > 0 })));
        Fact(card, "Status", item.SeriesStatus);
        Fact(card, "Runtime", item.RunTime is { } run ? Ui.Runtime(run) : null);
        Fact(card, "Age rating", item.OfficialRating);
        Fact(card, "Viewers' score", item.CommunityRating?.ToString("0.0") is { } score ? score + " of 10" : null);
        Fact(card, "Critics' score", metadata.CriticRating?.ToString("0") is { } critics ? critics + " %" : null);
        Fact(card, "Genres", string.Join(", ", item.Genres));
        Fact(card, item.Kind is MediaKind.Series or MediaKind.Season or MediaKind.Episode ? "Networks" : "Studios", string.Join(", ", metadata.Studios));
        Fact(card, "Countries", string.Join(", ", metadata.Countries));
        Fact(card, "Original language", metadata.OriginalLanguage);
        Fact(card, "Tags", string.Join(", ", metadata.Tags));
        Fact(card, "Overview", item.Overview);
        // The card's title is its first child.
        if (card.Children.Count == 1)
            card.AddChild(Text.New("The server has found nothing about it.").FontSize(12f).TextColor(Halide.TextMuted));
        return card;
    }

    /// <summary>Its ids on the sites the server read, and its pages there. A TV has no browser to open them
    /// in, and shows the ids alone.</summary>
    private Element? ElsewhereCard(ItemMetadata metadata)
    {
        bool links = metadata.Links.Count > 0 && !_window.ArrowKeysMoveFocus;
        if (metadata.Ids.Count == 0 && !links) return null;
        var card = Card("Elsewhere");
        foreach (var id in metadata.Ids) Fact(card, MetadataText.Provider(id.Provider), id.Value);
        if (links)
        {
            var row = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
            row.Flex.Wrap = FlexWrap.Wrap;
            for (int i = 0; i < metadata.Links.Count; i++)
            {
                var link = metadata.Links[i];
                var open = Ui.Button(ButtonVariant.Secondary, link.Name, () => OpenLink(link), "metadata-link-" + i, Icons.External);
                open.AccessibleName = $"{link.Name}, opens in your browser";
                row.AddChild(open.Tooltip(link.Url.AbsoluteUri));
            }
            card.AddChild(row);
        }
        return card;
    }

    private void OpenLink(MetadataLink link)
    {
        var token = _window.RequestActivationToken();
        // Off this thread: finding a browser reads files on Linux and can take a second on Windows.
        _ = Task.Run(() =>
        {
            if (WebLink.Open(link.Url, token) is { } why)
                _app.Post(() => Flash($"Couldn't open {link.Name}: {why}", ToastSeverity.Error, seconds: 5f));
        });
    }

    private Element OnTheServerCard(ItemMetadata metadata)
    {
        var card = Card("On the server");
        Fact(card, "Added", MetadataText.Moment(metadata.Item.DateAdded));
        if (metadata.Item.Kind == MediaKind.Series) Fact(card, "Last episode added", MetadataText.Moment(metadata.Item.DateLastMediaAdded));
        Fact(card, "Locked", metadata.Locked ? "All of it: a refresh leaves it as it is" : string.Join(", ", metadata.LockedFields.Select(Spaced)));
        // A film's is its file's, below.
        if (metadata.Files.Count == 0) PathFact(card, metadata.Path);
        Fact(card, "Item id", metadata.Item.Id);
        return card;

        static string Spaced(string field) => field == "ProductionLocations" ? "Countries"
            : field == "OfficialRating" ? "Age rating" : field;
    }

    private Element FileCard(MediaFile file, int index, int count)
    {
        var card = Card(count == 1 ? "File" : $"File {index + 1} of {count}").AutomationId("metadata-file-" + index);
        Fact(card, "Name", file.Name);
        Fact(card, "Format", file.Container?.ToUpperInvariant());
        Fact(card, "Size", file.Size is { } size ? Size(size) : null);
        Fact(card, "Bitrate", MetadataText.BitRate(file.BitRate));
        // Only where the versions differ in it: one file's is the film's.
        if (count > 1) Fact(card, "Runtime", file.RunTime is { } run ? Ui.Runtime(run) : null);
        PathFact(card, file.Path);
        foreach (var kind in file.Tracks.GroupBy(t => t.Kind).OrderBy(g => g.Key))
        {
            var list = Flex.Column(gap: Halide.S2).FlexGrow(1).FlexShrink(1).MinWidth(Dimension.Px(0));
            foreach (var track in kind) list.AddChild(TrackLines(track));
            card.AddChild(FactRow(kind.Key switch
            {
                MediaTrackKind.Video => "Video",
                MediaTrackKind.Audio => "Audio",
                _ => "Subtitles",
            }, list));
        }
        return card;
    }

    /// <summary>A track: what it is, and what else is known of it in a quieter line under it.</summary>
    private static Element TrackLines(MediaFileTrack track)
    {
        var lines = Flex.Column(gap: 1);
        lines.AddChild(FactText(MetadataText.Headline(track)));
        if (MetadataText.Details(track) is { Length: > 0 } details)
            lines.AddChild(FactText(details).FontSize(11.5f).TextColor(Halide.TextMuted));
        return lines;
    }

    /// <summary>Where something is on the server's disk: for its administrator, as in Jellyfin's own
    /// client. To anyone else it says how the server is laid out and nothing they can use.</summary>
    private void PathFact(BoxElement card, string? path)
    {
        if (CanRefreshMetadata) Fact(card, "Path", path);
    }

    /// <summary>One line of a card, left out when there is nothing to say.</summary>
    private static void Fact(BoxElement card, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        card.AddChild(FactRow(label, FactText(value).FlexGrow(1).FlexShrink(1).MinWidth(Dimension.Px(0))));
    }

    /// <summary>A value, which can be selected and copied: an id or a path is looked up to be used. With
    /// the pointer: as Tab stops, twenty values stood between two buttons, and on a D-pad they kept the
    /// page from being what Down goes to (<see cref="BuildMetadataView"/>).</summary>
    private static TextElement FactText(string value)
    {
        var text = Text.New(value).FontSize(12.5f).TextColor(Halide.TextDim).Selectable();
        text.TabIndex = -1;
        return text;
    }

    /// <summary>As the settings' rows (<see cref="LabelledRow"/>), with the label level with the first line
    /// of what can be many.</summary>
    private static Element FactRow(string label, Element value)
    {
        var row = LabelledRow(label, value);
        if (!Halide.Phone && row is BoxElement box) box.AlignItems(AlignItems.FlexStart);
        return row;
    }
}
