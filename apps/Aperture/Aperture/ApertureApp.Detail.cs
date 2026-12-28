using Aperture.Core;
using Aperture.Theme;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace Aperture;

/// <summary>
/// One item, in full: a backdrop with the artwork and the verbs over it, then whatever
/// sits under it — a series' seasons, a season's episodes. The page is the same shape for
/// every kind, so the Play button is always in the same place.
/// </summary>
public sealed partial class ApertureApp
{
    private Element BuildDetailView(Route route)
    {
        var itemId = route.Id!;
        EnsureDetail(itemId);

        var item = DetailItem;
        if (item is null || item.Id != itemId)
        {
            var loading = Flex.Column(gap: Halide.S3).FlexGrow(1)
                .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
                .AutomationId("detail-loading");
            loading.AddChild(Ui.Icon(DetailIsLoading ? Icons.Loading : Icons.Warning, 22f, Halide.TextFaint));
            loading.AddChild(Text.New(DetailIsLoading ? "Loading…" : "That item is no longer here")
                .FontSize(13f).TextColor(Halide.TextMuted));
            return loading;
        }

        // Series → its seasons; season → its episodes. A film has no children and asks
        // for none.
        if (item.Kind is MediaKind.Series or MediaKind.Season or MediaKind.BoxSet or MediaKind.Folder)
            EnsureChildren(item.Id, item.Kind);
        // A series' verb is its next episode, and only the server knows which that is.
        if (item.Kind == MediaKind.Series) EnsureNextInSeries(item.Id);
        // And what the request server knows about it: the seasons the library lacks.
        EnsureLibraryRequestState(item);

        var scroll = ScrollView.Vertical().FlexGrow(1).AutomationId("detail");
        // No FlexGrow on a scroll view's content: the viewport gives it an unbounded
        // height to measure in, and a growing child resolves that to infinity — which
        // collapses the scroll view itself and everything laid out beside it.
        var page = Flex.Column(gap: 0);
        page.AddChild(BuildHero(item));

        var body = Flex.Column(gap: Halide.S5).Padding(new Thickness(Halide.PageSide));

        if (item.Overview is { Length: > 0 } overview)
            body.AddChild(Text.New(overview).FontSize(13.5f).TextColor(Halide.TextDim).MaxWidth(Dimension.Px(820)));

        switch (item.Kind)
        {
            case MediaKind.Series:
                if (NewSeasonsLineFor(item) is { } newSeasons) body.AddChild(newSeasons);
                if (SeasonsUnderWay(item) is { } underWay) body.AddChild(underWay);
                body.AddChild(SeasonsSection(item));
                break;
            case MediaKind.Season or MediaKind.BoxSet or MediaKind.Folder:
                body.AddChild(EpisodesSection(item));
                break;
            case MediaKind.Episode when item.SeriesId is { Length: > 0 } seriesId:
                body.AddChild(Ui.Button(ButtonVariant.Ghost, $"All of {item.SeriesName}",
                    () => Navigate(new Route(ApertureView.Detail, seriesId, item.SeriesName)),
                    "detail-series", Icons.Episodes));
                break;
        }

        if (item.People.Count > 0)
            body.AddChild(CastSection(item));

        page.AddChild(body);
        scroll.AddChild(page);
        return scroll;
    }

    /// <summary>
    /// The hero: the backdrop, darkened from the bottom and from the left so text keeps
    /// its contrast whatever the frame behind it holds, with the poster, the title block
    /// and the verbs laid over it.
    /// </summary>
    private Element BuildHero(MediaItem item)
    {
        var hero = HeroBox(Halide.CloseSide, out var picture, out var content);

        // The picture's element is there with no picture too, and draws nothing: while the picture is
        // on the way it takes it when it lands, in place, and one that failed leaves it as it is.
        var art = HeroInPlace(ImageUrlFor(item, ImageKind.Backdrop, null)?.ToString(),
            ArtAspect(item, ImageKind.Backdrop), (width, height) => ImageUrlFor(item, ImageKind.Backdrop, width, height));
        picture.AddChild(Waiting(PictureLook(Image.New(), art.Picture), art.Wait));

        // Two scrims: one up from the bottom edge for the title block, one in from the
        // left for the verbs. Both are the app ground's own colour, so the hero dissolves
        // into the page rather than ending at a line.
        // Both are decoration laid over the picture, so the pointer passes straight
        // through them: an absolutely positioned box that covers the hero would otherwise
        // swallow every click meant for the Play button underneath it.
        var vertical = Box.New().Size(Dimension.Percent(100), Dimension.Percent(100));
        vertical.BackgroundGradient = Halide.BackdropScrim();
        vertical.IsHitTestVisible = false;
        vertical.Position.Type = PositionType.Absolute;
        vertical.Position.Left = Dimension.Px(0);
        vertical.Position.Top = Dimension.Px(0);
        picture.AddChild(vertical);

        var horizontal = Box.New().Size(Dimension.Percent(70), Dimension.Percent(100));
        horizontal.BackgroundGradient = Halide.BackdropScrim(vertical: false);
        horizontal.IsHitTestVisible = false;
        horizontal.Position.Type = PositionType.Absolute;
        horizontal.Position.Left = Dimension.Px(0);
        horizontal.Position.Top = Dimension.Px(0);
        picture.AddChild(horizontal);

        // The poster, unless this is an episode — an episode's primary image is a still
        // from the episode, which the backdrop behind it already is. Nor on a phone: beside a
        // poster 150 wide, the title and its buttons ran off the screen; the backdrop shows the film.
        if (item.Kind != MediaKind.Episode && !Halide.Phone)
            content.AddChild(Artwork(item, ImageKind.Primary, 150f, 225f, Halide.Radius3));

        content.AddChild(TitleBlock(item));

        // Back, top-left over the artwork. Before the title block in the tree, so a reader comes to
        // it first, as it is drawn (TalkBack read it after the verbs and the overview); over it by
        // its z-index, for the pointer and the eye.
        var back = Ui.IconButton(Icons.Back, Ui.HasKeyboard ? "Back (Esc)" : "Back", () => GoBack(), 16f, Halide.Text, "detail-back");
        back.Background(Halide.Alpha(Halide.Bg, 0.55)).CornerRadius(Halide.Radius1).ZIndex(1);
        back.Position.Type = PositionType.Absolute;
        back.Position.Left = Dimension.Px(Halide.S4);
        back.Position.Top = Dimension.Px(Halide.S4);
        hero.AddChild(back);
        hero.AddChild(content);
        return hero;
    }

    private Element TitleBlock(MediaItem item)
    {
        var block = Flex.Column(gap: Halide.S3).FlexShrink(1).FlexGrow(1);

        if (item.Kind == MediaKind.Episode && item.SeriesName is { Length: > 0 } series)
            block.AddChild(Ui.Line(series, 13f, Halide.Accent300));

        block.AddChild(Text.New(item.Name).FontSize(Halide.Phone ? 24f : 30f).FontWeight(FontWeight.Bold).TextColor(Halide.Text)
            .MaxLines(2).TextOverflow(TextOverflow.Ellipsis).AccessibleRole(AccessibilityRole.Heading));

        var meta = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
        // On a phone the chips go on to a second line rather than off the screen.
        if (Halide.Phone) meta.Flex.Wrap = FlexWrap.Wrap;
        if (item.Kind == MediaKind.Episode && item.SubLine.Length > 0) meta.AddChild(Ui.Chip(item.SubLine));
        if (item.ProductionYear is { } year) meta.AddChild(Ui.Chip(year.ToString()));
        if (item.RunTime is { } run) meta.AddChild(Ui.Chip(Ui.Runtime(run)).AccessibleName(Ui.SpokenRuntime(run)));
        if (item.OfficialRating is { Length: > 0 } rating) meta.AddChild(Ui.Chip(rating));
        if (item.CommunityRating is { } score)
        {
            var star = Flex.Row(gap: 4).AlignItems(AlignItems.Center).FlexShrink(0);
            star.AddChild(Ui.Icon(Icons.Rating, 12f, Halide.Accent));
            star.AddChild(Ui.Mono(score.ToString("0.0"), 11.5f, Halide.TextDim));
            meta.AddChild(star);
        }
        if (item.UnplayedItemCount is > 0 and var unplayed)
            meta.AddChild(Ui.Chip($"{unplayed} unwatched", Halide.Accent300));
        if (item.Genres.Count > 0)
            meta.AddChild(Ui.Line(string.Join(" · ", item.Genres.Take(3)), 12f, Halide.TextMuted));
        block.AddChild(meta);

        block.AddChild(ActionRow(item));
        return block;
    }

    /// <summary>Play (or Resume, with where from), then the two toggles, and "…" for the rest: a
    /// detail page that opens with six buttons hides the one that matters.</summary>
    private Element ActionRow(MediaItem item)
    {
        var row = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
        if (Halide.Phone) row.Flex.Wrap = FlexWrap.Wrap;

        if (item.IsPlayable)
        {
            var resumeAt = item.ResumePosition;
            var label = resumeAt is { } at ? $"Resume {Ui.Runtime(at)} in" : "Play";
            var play = Ui.Button(ButtonVariant.Primary, label,
                () => Play(item, resumeAt ?? TimeSpan.Zero), "detail-play",
                resumeAt is null ? Icons.Play : Icons.Resume);
            // What a screen reader says as the page opens, this button having the keyboard: the film
            // with the verb. The label says the verb alone, under the title it sits below; read out
            // alone it named nothing ("Play, button").
            play.AccessibleName = resumeAt is { } from ? $"Resume {item.Name}, {Ui.SpokenRuntime(from)} in" : $"Play {item.Name}";
            row.AddChild(play);

            if (resumeAt is not null)
                row.AddChild(Ui.Button(ButtonVariant.Secondary, "From the start",
                    () => Play(item, TimeSpan.Zero), "detail-play-start", Icons.Play));

            // Download, or what the download is doing: a part, which progress builds alone (ApertureApp.Downloads.cs).
            if (PlaceDownloadButton(item) is { } download) row.AddChild(download);
        }
        else if (item.Kind is MediaKind.Series or MediaKind.Season)
        {
            // The server's next-up for a series; for a season, the first episode without a
            // tick. Either way the label names the episode, so pressing it is never a
            // surprise about which one starts.
            var next = item.Kind == MediaKind.Series
                ? NextInSeries(item.Id)
                : Children.FirstOrDefault(c => c.Kind == MediaKind.Episode && !c.Played);
            if (next is not null)
                row.AddChild(Ui.Button(ButtonVariant.Primary,
                    next.ResumePosition is null ? $"Play {next.SubLine}" : $"Resume {next.SubLine}",
                    () => Play(next, next.ResumePosition ?? TimeSpan.Zero), "detail-play-next",
                    next.ResumePosition is null ? Icons.Play : Icons.Resume));
        }

        // A season, a series or a box set can be played straight through. The list comes
        // from what is already on screen, so "play all" plays what you are looking at.
        var queueable = QueueableChildren(item);
        if (queueable.Count > 1)
        {
            row.AddChild(Ui.Button(ButtonVariant.Secondary, "Play all",
                () => PlayQueue(queueable, QueueTitleFor(item)), "detail-play-all", Icons.Episodes));
            row.AddChild(Ui.Button(ButtonVariant.Secondary, "Shuffle",
                () => PlayQueue(queueable, QueueTitleFor(item), shuffle: true), "detail-shuffle", "shuffle"));
        }

        // The verbs end here: the page's first takes the keyboard as it opens, and a toggle never does.
        // A series with nothing left to watch has none, and it was Watched that took it, so Enter (OK
        // on a TV remote) toggled what the page opened on. With no verb the first card takes it (a
        // season, an episode), once the page knows it has none: a series' next episode and a season's
        // episodes load after the page does.
        int verbs = row.Children.Count;
        bool verbsKnown = !ChildrenAreLoading && !(item.Kind == MediaKind.Series && _seriesNext.IsLoading);

        // A season's episodes, downloaded together (ApertureApp.DownloadSeasons.cs). Not a verb the page
        // opens on: Enter there would open the sheet, and a season of one episode has no Play all.
        if (SeasonDownloadButton(item) is { } seasonDownload) row.AddChild(seasonDownload);

        row.AddChild(ToggleButton(item.Played ? Icons.Watched : "check", item.Played ? "Watched" : "Mark watched",
            item.Played, () => ToggleWatched(item), "detail-watched"));
        row.AddChild(ToggleButton(item.IsFavorite ? Icons.FavoriteOn : Icons.Favorite,
            item.IsFavorite ? "In favourites" : "Add to favourites",
            item.IsFavorite, () => ToggleFavorite(item), "detail-favorite"));
        if (MissingSeasonsButton(item) is { } missing) row.AddChild(missing);
        // Its metadata, shown and refreshed (ApertureApp.Metadata.cs).
        if (MoreButton(item) is { } more) row.AddChild(more);
        MarkArrivalFocus(row, verbs, verbsKnown);
        return row;
    }

    /// <summary>
    /// What "play all" would play here: the episodes under a season, everything playable
    /// under a box set. A series' own children are seasons, so its list is whatever season
    /// page you open — queueing a whole series from its poster would be a different
    /// feature, and a noisier one.
    /// </summary>
    internal IReadOnlyList<MediaItem> QueueableChildren(MediaItem item) =>
        item.Kind is MediaKind.Season or MediaKind.BoxSet or MediaKind.Folder
            ? Children.Where(c => c.IsPlayable).ToList()
            : [];

    private static string QueueTitleFor(MediaItem item) =>
        item.Kind == MediaKind.Season && item.SeriesName is { Length: > 0 } series
            ? $"{series} · {item.Name}"
            : item.Name;

    private Element ToggleButton(string glyph, string label, bool on, Action onClick, string automationId)
    {
        var b = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
            .Padding(new Thickness(8, Halide.S3, 8, Halide.S3))
            .CornerRadius(Halide.Radius1)
            .Background(on ? Halide.Tint(Halide.Accent) : Halide.Alpha(Halide.Text, 0.10))
            .Cursor(CursorType.Pointer)
            .Tooltip(label)
            .AccessibleRole(AccessibilityRole.Button).AccessibleName(label)
            .AutomationId(automationId);
        b.AddChild(Ui.Icon(glyph, 15f, on ? Halide.Accent : Halide.TextDim));
        b.Pressable(onClick);
        return b;
    }

    // ── Children ─────────────────────────────────────────────────────────

    private Element SeasonsSection(MediaItem series)
    {
        var seasons = Children.Where(c => c.Kind == MediaKind.Season).ToList();
        if (seasons.Count > 0)
            // With nothing to play, the first season takes the keyboard (MarkArrivalCard).
            return CardRow($"{seasons.Count} season{(seasons.Count == 1 ? "" : "s")}", seasons,
                item => MarkArrivalCard(SeasonCard(item, series.Id)), SeasonCardWidth, "row-seasons-" + series.Id);

        // A series whose episodes hang straight off it — a mini-series, or a library
        // whose folders were never split into seasons. Showing "no seasons" over a series
        // that plainly has episodes is the kind of dead end a client should never reach.
        return EpisodesSection(series);
    }

    /// <summary>
    /// A season's episodes as rows rather than posters: an episode is identified by its
    /// number and title, and a column of 16:9 stills with two lines each reads far better
    /// than a shelf of them.
    /// </summary>
    private Element EpisodesSection(MediaItem parent)
    {
        var episodes = Children.Where(c => c.Kind is MediaKind.Episode or MediaKind.Movie or MediaKind.Video).ToList();
        if (episodes.Count == 0)
            return ChildrenPlaceholder("episodes");

        var column = Flex.Column(gap: Halide.S3).AutomationId("episodes");
        column.AddChild(Ui.SectionHeading($"{episodes.Count} episode{(episodes.Count == 1 ? "" : "s")}"));
        foreach (var episode in episodes)
            column.AddChild(MarkArrivalCard(EpisodeRow(episode)));   // the first, with nothing to play
        return column;
    }

    private Element EpisodeRow(MediaItem episode)
    {
        // In a slim window the words go under the still, and the runtime under them.
        var row = (Halide.Slim ? Flex.Column(gap: Halide.S2) : Flex.Row(gap: Halide.S4).AlignItems(AlignItems.Center))
            .Padding(new Thickness(Halide.S2))
            .CornerRadius(Halide.Radius2)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button)
            .AccessibleName(CardName(episode, AccessibleNameFor(episode)))
            .AutomationId("episode-" + episode.Id);

        float still = MathF.Floor(MathF.Min(160f, Halide.ContentWidth - Halide.S2 * 2));
        row.AddChild(Artwork(episode, ImageKind.Primary, still, MathF.Round(still * 9f / 16f), Halide.Radius1));

        var text = Flex.Column(gap: 3).FlexGrow(1).FlexShrink(1);
        var heading = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
        if (episode.IndexNumber is { } number)
            heading.AddChild(Ui.Mono(number.ToString("00"), 12f, Halide.TextFaint));
        heading.AddChild(Ui.Line(episode.Name, 13.5f, Halide.Text).MaxLines(Halide.Slim ? 2 : 1));
        text.AddChild(heading);
        if (episode.Overview is { Length: > 0 } overview)
            text.AddChild(Text.New(overview).FontSize(12f).TextColor(Halide.TextMuted)
                .MaxLines(Halide.Slim ? 4 : 2).TextOverflow(TextOverflow.Ellipsis));
        row.AddChild(text);

        var right = Halide.Slim ? Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center)
            : Flex.Column(gap: 4).AlignItems(AlignItems.FlexEnd).FlexShrink(0);
        if (episode.RunTime is { } run) right.AddChild(Ui.Mono(Ui.Runtime(run), 11.5f, Halide.TextFaint).AccessibleName(Ui.SpokenRuntime(run)));
        if (episode.Played) right.AddChild(Ui.Icon(Icons.Watched, 14f, Halide.StatusOk));
        else if (episode.ResumePosition is { } at && episode.RunTime is { } total)
            right.AddChild(Ui.Line(Ui.Remaining(total, at), 11.5f, Halide.Accent300).AccessibleName(Ui.SpokenRemaining(total, at)));
        row.AddChild(right);

        // Starting from an episode queues the rest of them: clicking the fourth of twelve
        // means "from here", not "this one only".
        row.Pressable(() =>
        {
            var season = Children.Where(c => c.IsPlayable).ToList();
            int at = season.FindIndex(c => c.Id == episode.Id);
            if (at >= 0) PlayQueue(season, episode.SeasonName ?? episode.SeriesName ?? "", at);
            else Play(episode, episode.ResumePosition ?? TimeSpan.Zero);
        });
        row.HoverBg(Halide.Raised);
        return row;
    }

    // ── Cast and crew ────────────────────────────────────────────────────

    /// <summary>
    /// Billing order, actors first: the server sends People in the order the credits run,
    /// so the first faces are the ones a poster would name. Crew follows as one line of
    /// names rather than more cards — a director is a fact about the film, not a shelf.
    /// </summary>
    private Element CastSection(MediaItem item)
    {
        var column = Flex.Column(gap: Halide.S3).AutomationId("cast");

        var cast = item.People.Where(p => p.Kind is PersonKind.Actor or PersonKind.GuestStar).ToList();
        if (cast.Count > 0)
            column.AddChild(CardRow("Cast", cast.Count, i => PersonCard(cast[i]), PersonCardWidth,
                "row-cast-" + item.Id));

        var crew = item.People.Where(p => p.Kind is not (PersonKind.Actor or PersonKind.GuestStar)).ToList();
        if (crew.Count > 0)
        {
            var line = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center);
            line.Flex.Wrap = FlexWrap.Wrap;
            foreach (var group in crew.GroupBy(p => p.Kind).OrderBy(g => (int)g.Key))
            {
                var names = string.Join(", ", group.Select(p => p.Name).Take(3));
                var chunk = Flex.Row(gap: 6).AlignItems(AlignItems.Center).FlexShrink(0);
                chunk.AddChild(Ui.Line(KindLabel(group.Key, group.Count()), 11.5f, Halide.TextFaint).FlexShrink(0));
                chunk.AddChild(Ui.Line(names, 12f, Halide.TextDim).MaxLines(Halide.Narrow ? 4 : 1));
                if (Halide.Narrow) chunk.FlexShrink(1).MaxWidth(Dimension.Px(Halide.ContentWidth));
                line.AddChild(chunk);
            }
            column.AddChild(line);
        }
        return column;
    }

    private static string KindLabel(PersonKind kind, int count) => kind switch
    {
        PersonKind.Director => count == 1 ? "Director" : "Directors",
        PersonKind.Writer => count == 1 ? "Writer" : "Writers",
        PersonKind.Producer => count == 1 ? "Producer" : "Producers",
        PersonKind.Composer => "Music",
        _ => "Crew",
    };

    internal const float PersonCardWidth = 104f;

    /// <summary>A face, a name, and the character — clicking opens everything they are in.</summary>
    private Element PersonCard(MediaPerson person)
    {
        var card = Flex.Column(gap: Halide.S2)
            .Width(PersonCardWidth).FlexShrink(0)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.Button)
            .AccessibleName(person.Role is { Length: > 0 } role ? $"{person.Name} as {role}" : person.Name)
            .AutomationId("person-" + person.Id)
            .Tooltip(person.Role is { Length: > 0 } r ? $"{person.Name} — {r}" : person.Name);

        // Round, so a face reads as a person and not as another poster on the shelf.
        var portrait = Box.New()
            .Width(PersonCardWidth).Height(PersonCardWidth)
            .CornerRadius(PersonCardWidth / 2)
            .Background(Halide.Raised)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center);
        // The picture is square and the frame is a circle, so the frame has to do the
        // cutting — a rounded box clips its children round (ElementRenderer).
        portrait.Box.OverflowX = Overflow.Hidden;
        portrait.Box.OverflowY = Overflow.Hidden;

        var url = _library?.ImageUrl(person.Id, ImageKind.Primary, person.PrimaryImageTag,
            maxWidth: ArtworkPixels(PersonCardWidth));
        var art = ArtInPlace(url, StandInPixels(PersonCardWidth) is { } old
            ? _library?.ImageUrl(person.Id, ImageKind.Primary, person.PrimaryImageTag, maxWidth: old) : null);
        // The glyph takes the face when it lands, in place.
        portrait.AddChild(Waiting(art.Picture is { } face ? PictureLook(Image.New(), face) : Glyph(Icons.User, 30f), art.Wait));
        card.AddChild(portrait);

        var caption = Flex.Column(gap: 1).Width(PersonCardWidth);
        caption.AddChild(Ui.Line(person.Name, 12f, Halide.Text).TextAlign(TextAlign.Center));
        if (person.Role is { Length: > 0 } role2)
            caption.AddChild(Ui.Line(role2, 11f, Halide.TextMuted).TextAlign(TextAlign.Center));
        card.AddChild(caption);

        card.Pressable(() => Navigate(new Route(ApertureView.Person, person.Id, person.Name)));
        return card;
    }

    private Element ChildrenPlaceholder(string what)
    {
        var row = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center).AutomationId("children-" + what);
        row.AddChild(Ui.Icon(ChildrenAreLoading ? Icons.Loading : Icons.Warning, 14f, Halide.TextFaint));
        row.AddChild(Ui.Line(ChildrenAreLoading ? $"Loading {what}…" : $"No {what} here", 12f, Halide.TextMuted));
        return row;
    }

    // ── The two toggles ──────────────────────────────────────────────────

    /// <param name="reload">True from the detail page, whose whole content is this item.
    /// False from a card, where re-reading the library would throw away the grid, the
    /// scroll position and the cursor to change one tick.</param>
    private void ToggleWatched(MediaItem item, bool reload = true)
    {
        if (_library is not { } lib) return;
        bool played = !item.Played;
        // A new season's first episode marked watched is a new season started: the watch looks
        // again, and the card leaves the row (a reload looks anyway, through Refresh).
        bool newSeason = NoticeFor(item) is not null;
        _ = ApplyAsync(() => lib.SetPlayedAsync(item.Id, played),
            played ? "Marked watched" : "Marked unwatched", reload,
            () =>
            {
                PatchItem(item.Id, i => i with
                {
                    Played = played,
                    // Watching something to the end is what clears its resume point, and
                    // marking it watched by hand means the same thing.
                    ResumePosition = played ? null : i.ResumePosition,
                    PlayedPercentage = played ? 100 : null,
                });
                if (newSeason) LookForNewSeasons();
            });
    }

    private void ToggleFavorite(MediaItem item, bool reload = true)
    {
        if (_library is not { } lib) return;
        bool favorite = !item.IsFavorite;
        _ = ApplyAsync(() => lib.SetFavoriteAsync(item.Id, favorite),
            favorite ? "Added to favourites" : "Removed from favourites", reload,
            () => PatchItem(item.Id, i => i with { IsFavorite = favorite }));
    }

    /// <summary>
    /// Applies a change the server has confirmed to the copies already on screen. Not a
    /// cache: the next load re-reads everything. It exists so that acting on a card leaves
    /// the shelf where it was, which is the whole reason to act on a card.
    /// </summary>
    private void PatchItem(string itemId, Func<MediaItem, MediaItem> change)
    {
        for (int i = 0; i < _gridItems.Count; i++)
            if (_gridItems[i].Id == itemId) _gridItems[i] = change(_gridItems[i]);
        _gridPatches++;   // the grid's kept rows show the old copies
        for (int i = 0; i < _queue.Count; i++)
            if (_queue[i].Id == itemId) _queue[i] = change(_queue[i]);
        Rerender();
    }

    /// <summary>
    /// A change the server owns: send it, say what happened, and re-read. The re-read is
    /// the point — the watched flag lives on the server, and a client that flips its own
    /// copy is one failed request away from lying.
    /// </summary>
    private async Task ApplyAsync(Func<Task<ApertureResult<bool>>> call, string done,
        bool reload = true, Action? patch = null)
    {
        var result = await call().ConfigureAwait(false);
        _app.Post(() =>
        {
            if (!result.Ok)
            {
                FlashFailure(result.Failure!);
                return;
            }
            Flash(done);
            if (reload) Refresh();
            else patch?.Invoke();
        });
    }
}
