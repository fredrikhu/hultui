using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Theme;
using HultUI;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace Aperture;

/// <summary>
/// The sheet before a download (docs/design/OFFLINE-DOWNLOADS.md §7): the original or a smaller copy,
/// each with its size; for a copy, its one audio track and a picture subtitle to burn into it; and the
/// room left. It opens on the last choice, which Settings → Downloads also sets. Offered only what the
/// server lets this user have: a user who may only have copies sees no original, and the other way.
/// </summary>
public sealed partial class ApertureApp
{
    private DownloadSheet? _sheet;

    /// <summary>The sheet that is open, for tests; null when none is.</summary>
    internal DownloadSheet? OpenSheet => _sheet;

    /// <summary>Opens the sheet for <paramref name="item"/>; its Download queues it.</summary>
    /// <param name="full">The item is the page's, in full: the queue need not fetch it again.</param>
    internal void OpenDownloadSheet(MediaItem item, bool full)
    {
        var subtitle = item.Kind == MediaKind.Episode && item.SeriesName is { Length: > 0 } series
            ? $"{series} · {item.SubLine}" : null;
        OpenDownloadSheet([item], item.Name, subtitle, full);
    }

    /// <summary>Opens the sheet for several items at once (a season's episodes not yet downloaded, §7):
    /// one choice for them all, queued in order.</summary>
    internal void OpenDownloadSheet(IReadOnlyList<MediaItem> items, string title, string? subtitle, bool full = false)
    {
        if (_downloads is null || !CanOfferDownloads || _library is not { } library || _sheet is not null) return;
        if (_mayDownload is not { Any: true } permission || items.Count == 0) return;
        var sheet = new DownloadSheet(this, items, title, subtitle, full && items.Count == 1, permission, library);
        _sheet = sheet;
        var shown = Dialog.Show<bool>(_window, controller =>
        {
            sheet.Controller = controller;
            var host = sheet.Mount();
            // Dialog.Show makes its panel the dialog: the name goes on it, as the palette's does.
            host.AccessibleRole(AccessibilityRole.Dialog).AccessibleName($"Download {title}").AutomationId("download-sheet");
            return host;
        });
        // Completed inline as it closes, by Download, Cancel, Escape or the scrim.
        shown.ContinueWith(_ => { if (ReferenceEquals(_sheet, sheet)) _sheet = null; }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _ = LoadSheetAsync(sheet, library);
    }

    private async Task LoadSheetAsync(DownloadSheet sheet, IMediaLibrary library)
    {
        var choices = sheet.Items.Count == 1
            ? await library.GetDownloadChoicesAsync(sheet.Item.Id).ConfigureAwait(false)
            : await library.GetDownloadChoicesAsync([.. sheet.Items.Select(i => i.Id)]).ConfigureAwait(false);
        _app.Post(() =>
        {
            if (!ReferenceEquals(_sheet, sheet)) return;
            sheet.Loaded(choices);
        });
    }

    /// <summary>Settings → Downloads → Quality: what the next download's sheet opens on.</summary>
    internal void SetDownloadQuality(DownloadQuality quality)
    {
        if (_settings.Data.DownloadQuality == quality) return;
        _settings.Data.DownloadQuality = quality;
        _settings.Save();
        RerenderView();
    }

    /// <summary>Settings → Downloads → Quality, as a chip with the four in its menu.</summary>
    private Element DownloadQualityChip()
    {
        var current = _settings.Data.DownloadQuality;
        var label = DownloadQualities.Label(current);
        var chip = Box.New()
            .Padding(new Thickness(5, Halide.S3, 5, Halide.S3))
            .CornerRadius(Halide.Radius1)
            .BorderColor(Halide.Border).BorderWidth(1f)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.ComboBox)
            .AccessibleName($"Download quality: {label}")
            .AutomationId("settings-download-quality")
            .Pressable()
            .ContextMenu(() => (IReadOnlyList<ContextMenuItem>)
            [
                .. new[] { DownloadQuality.Original }.Concat(DownloadQualities.Copies).Select(q => new ContextMenuItem
                {
                    Label = DownloadQualities.Label(q),
                    IsChecked = _settings.Data.DownloadQuality == q,
                    Action = () => SetDownloadQuality(q),
                }),
            ])
            .Children(Ui.Line(label, 11.5f, Halide.TextDim));
        chip.OnClick(e => _window.OpenContextMenu(e.CurrentTarget, e.Position));
        return chip.HoverBg(Halide.Raised);
    }

    /// <summary>The sheet's state and its content, built again on each choice.</summary>
    internal sealed class DownloadSheet : Component
    {
        private readonly ApertureApp _app;
        private readonly bool _full;
        private readonly DownloadPermission _permission;
        private ApertureResult<DownloadChoices>? _choices;

        private readonly string _title;
        private readonly string? _subtitle;

        public DownloadSheet(ApertureApp app, IReadOnlyList<MediaItem> items, string title, string? subtitle, bool full,
            DownloadPermission permission, IMediaLibrary library)
        {
            _app = app;
            Items = items;
            _title = title;
            _subtitle = subtitle;
            _full = full;
            _permission = permission;
            Library = library;
            Quality = Allowed(app._settings.Data.DownloadQuality);
        }

        /// <summary>What the sheet downloads: one item, or a season's episodes.</summary>
        public IReadOnlyList<MediaItem> Items { get; }
        public MediaItem Item => Items[0];
        private bool Several => Items.Count > 1;
        public IMediaLibrary Library { get; }
        public IDialogController<bool>? Controller { get; set; }

        public DownloadQuality Quality { get; private set; }
        public int? AudioStreamIndex { get; private set; }
        public int? BurnSubtitleIndex { get; private set; }

        /// <summary>What the file offers, once the server has said.</summary>
        public DownloadChoices? Choices => _choices is { Ok: true } ok ? ok.Value : null;

        /// <summary>The kinds offered, in order: the original if the user may have it, then the copies
        /// no taller than the file.</summary>
        public IReadOnlyList<DownloadQuality> Offered
        {
            get
            {
                var offered = new List<DownloadQuality>();
                if (_permission.Original) offered.Add(DownloadQuality.Original);
                if (_permission.SmallerCopy)
                    offered.AddRange(Choices?.Copies ?? DownloadQualities.Copies);
                return offered;
            }
        }

        /// <summary>The remembered choice, or the nearest the user may have: the first copy for one who
        /// may not have the original, the original for one who may not have copies.</summary>
        private DownloadQuality Allowed(DownloadQuality wanted)
        {
            var offered = Offered;
            if (offered.Contains(wanted)) return wanted;
            if (wanted != DownloadQuality.Original)
            {
                // A 1080p choice for a 720p file: the largest copy there is.
                var copy = offered.FirstOrDefault(q => q != DownloadQuality.Original, DownloadQuality.Original);
                if (copy != DownloadQuality.Original || offered.Contains(DownloadQuality.Original)) return copy;
            }
            return offered.Count > 0 ? offered[0] : DownloadQuality.Original;
        }

        public void Loaded(ApertureResult<DownloadChoices> choices)
        {
            _choices = choices;
            Quality = Allowed(Quality);
            if (Choices is { } set)
                AudioStreamIndex = set.PreferredAudio(_app._settings.Data.PreferredAudioLanguage)?.Index;
            MarkDirty();
        }

        public void Choose(DownloadQuality quality)
        {
            if (!Offered.Contains(quality) || Quality == quality) return;
            Quality = quality;
            MarkDirty();
        }

        public void ChooseAudio(int index)
        {
            AudioStreamIndex = index;
            MarkDirty();
        }

        public void ChooseBurnIn(int? index)
        {
            BurnSubtitleIndex = index;
            MarkDirty();
        }

        /// <summary>What is queued. Several items' tracks are each their own, so their copies carry the
        /// chosen track's language, found in each as its copy starts, and nothing burned in.</summary>
        public DownloadRequest Request => Quality == DownloadQuality.Original
            ? DownloadRequest.Original
            : Several
                ? new DownloadRequest(Quality, AudioLanguage:
                    Choices?.AudioTracks.FirstOrDefault(t => t.Index == AudioStreamIndex)?.Language
                    ?? _app._settings.Data.PreferredAudioLanguage)
                : new DownloadRequest(Quality, AudioStreamIndex, BurnSubtitleIndex);

        /// <summary>The items' runtimes added up, when each is known.</summary>
        private TimeSpan? Runtime => Choices?.Runtime
            ?? (Items.All(i => i.RunTime is not null) ? new TimeSpan(Items.Sum(i => i.RunTime!.Value.Ticks)) : null);

        /// <summary>The chosen kind's size: the server's for the original, the bitrate's guess for a copy.</summary>
        public long? SizeOf(DownloadQuality quality) => quality == DownloadQuality.Original
            ? Choices?.OriginalSize
            : DownloadQualities.Estimate(quality, Runtime);

        /// <summary>Whether the room left is known to be too little for the chosen kind.</summary>
        public bool TooBig =>
            SizeOf(Quality) is { } size && _app.FreeForDownloads() is { } free && size + (_app._downloads?.SpareBytes ?? 0) > free;

        /// <summary>Queues the download as chosen, remembers the choice, and closes.</summary>
        public void Confirm()
        {
            if (Offered.Count == 0 || TooBig) return;
            _app.SetDownloadQuality(Quality);
            var request = Request;
            foreach (var item in Items) _app.StartDownload(item, _full, request);
            Controller?.Close(true);
        }

        public void Cancel() => Controller?.Close(false);

        public override Element Build()
        {
            var card = Flex.Column(gap: Halide.S3)
                .Padding(new Thickness(Halide.S5))
                .CornerRadius(Halide.Radius3)
                .Background(Halide.Float)
                .BorderColor(Halide.BorderStrong).BorderWidth(1f)
                .Width(Dimension.Percent(92)).MaxWidth(Dimension.Px(460));
            card.AddChild(Text.New($"Download {_title}").FontSize(16f).FontWeight(FontWeight.SemiBold)
                .TextColor(Halide.Text).AccessibleRole(AccessibilityRole.Heading));
            if (_subtitle is { Length: > 0 } subtitle)
                card.AddChild(Ui.Line(subtitle, 12f, Halide.TextMuted));

            var kinds = Flex.Column(gap: Halide.S1).AccessibleRole(AccessibilityRole.Group).AccessibleName("Quality");
            foreach (var quality in Offered) kinds.AddChild(KindRow(quality));
            card.AddChild(kinds);

            // Always there, empty for the original: what follows keeps its place as the choice moves.
            var copy = Flex.Column(gap: Halide.S2);
            if (Quality != DownloadQuality.Original) AddCopyChoices(copy);
            card.AddChild(copy);

            card.AddChild(StatusLine());

            var actions = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
            actions.AddChild(Box.New().FlexGrow(1));
            actions.AddChild(Ui.Button(ButtonVariant.Secondary, "Cancel", Cancel, "download-sheet-cancel"));
            var download = Ui.Button(ButtonVariant.Primary, "Download", Confirm, "download-sheet-confirm", Icons.Download);
            download.Enabled(Offered.Count > 0 && !TooBig);
            actions.AddChild(download);
            card.AddChild(actions);
            return card;
        }

        /// <summary>One kind with its size: "720p · about 2.1 GB".</summary>
        private Element KindRow(DownloadQuality quality)
        {
            bool chosen = quality == Quality;
            string label = DownloadQualities.Label(quality);
            string? size = SizeOf(quality) is { } bytes
                ? quality == DownloadQuality.Original ? Size(bytes) : "about " + Size(bytes)
                : quality == DownloadQuality.Original && _choices is null ? "…" : null;
            string what = quality == DownloadQuality.Original ? "The file as it is" : "A smaller copy";

            var dot = Box.New().Width(16f).Height(16f).CornerRadius(8f).FlexShrink(0)
                .BorderColor(chosen ? Halide.Accent : Halide.TextMuted).BorderWidth(1.5f)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center);
            if (chosen) dot.AddChild(Box.New().Width(8f).Height(8f).CornerRadius(4f).Background(Halide.Accent));

            var row = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center)
                .Padding(new Thickness(Halide.S2, Halide.S3, Halide.S2, Halide.S3))
                .CornerRadius(Halide.Radius1)
                .Cursor(CursorType.Pointer)
                .AccessibleRole(AccessibilityRole.RadioButton)
                .AccessibleName(size is { } s && s != "…" ? $"{label}, {what}, {s}" : $"{label}, {what}")
                .AccessibleSelected(chosen)
                .AutomationId("download-quality-" + quality.ToString().ToLowerInvariant())
                .Pressable();
            if (chosen) row.Background(Halide.Raised);
            row.AddChild(dot);
            var words = Flex.Column(gap: 2).FlexGrow(1).FlexShrink(1).MinWidth(Dimension.Px(0));
            words.AddChild(Ui.Line(label, 13f, Halide.Text));
            words.AddChild(Ui.Line(what, 11.5f, Halide.TextMuted));
            row.AddChild(words);
            if (size is not null) row.AddChild(Ui.Line(size, 12f, Halide.TextDim).FlexShrink(0));
            row.OnClick(_ => Choose(quality));
            return row.HoverBg(Halide.Raised);
        }

        /// <summary>A copy's one audio track, and a picture subtitle to draw into it: chips, each with
        /// its menu, shown only where there is a choice to make.</summary>
        private void AddCopyChoices(BoxElement into)
        {
            var set = Choices;
            var chips = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
            chips.Flex.Wrap = FlexWrap.Wrap;
            if (set?.AudioTracks is { Count: > 1 } audio)
            {
                var current = audio.FirstOrDefault(t => t.Index == AudioStreamIndex) ?? audio[0];
                chips.AddChild(_app.OptionChip("Audio", current.Title, "download-sheet-audio",
                    () => [.. audio.Select(t => new ContextMenuItem
                    {
                        Label = t.Title,
                        IsChecked = t.Index == current.Index,
                        Action = () => ChooseAudio(t.Index),
                    })], Halide.BorderStrong));
            }
            if (!Several && set?.PictureSubtitles is { Count: > 0 } pictures)
            {
                var burned = pictures.FirstOrDefault(t => t.Index == BurnSubtitleIndex);
                chips.AddChild(_app.OptionChip("Subtitles in the picture", burned?.Title ?? "None", "download-sheet-burn",
                    () =>
                    [
                        new ContextMenuItem { Label = "None", IsChecked = burned is null, Action = () => ChooseBurnIn(null) },
                        .. pictures.Select(t => new ContextMenuItem
                        {
                            Label = t.Title,
                            IsChecked = t.Index == BurnSubtitleIndex,
                            Action = () => ChooseBurnIn(t.Index),
                        }),
                    ], Halide.BorderStrong));
            }
            if (chips.Children.Count > 0) into.AddChild(chips);
            into.AddChild(Text.New(Several
                    ? "Each copy has one audio track: the one in this language where an episode has it. Text subtitles are saved beside each."
                    : set?.PictureSubtitles is { Count: > 0 }
                    ? "A smaller copy has one audio track. Text subtitles are saved beside it; a picture subtitle is kept only drawn into the picture."
                    : "A smaller copy has one audio track. Its subtitles are saved beside it.")
                .FontSize(11.5f).TextColor(Halide.TextFaint));
        }

        /// <summary>The room left, or why there is no choice yet.</summary>
        private Element StatusLine()
        {
            if (_choices is { Ok: false } failed)
                return Text.New($"Could not read the file's tracks: {failed.Failure!.Message}")
                    .FontSize(11.5f).TextColor(Halide.TextMuted);
            var free = _app.FreeForDownloads();
            var place = _app.NewDownloadsPlace();
            if (TooBig)
                return Text.New($"Not enough space: {Size(free ?? 0)} free on {place}.")
                    .FontSize(11.5f).TextColor(Halide.StatusFail).AutomationId("download-sheet-space");
            return Text.New(free is { } room ? $"{Size(room)} free on {place}" : "")
                .FontSize(11.5f).TextColor(Halide.TextMuted).AutomationId("download-sheet-space");
        }
    }

    /// <summary>The room left where downloads go, when the device says.</summary>
    private long? FreeForDownloads() => _downloads?.FreeForNew();
}
