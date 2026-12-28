using Aperture.Core;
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
/// Refresh metadata, as Jellyfin's own client has it: the same three ways, the same two switches, for an
/// administrator, who alone the server lets.
///
/// <para>The server only queues a refresh and never says when it is done. So this looks: each time the
/// server saves an item its stamp moves (<see cref="IMediaLibrary.GetMetadataStampAsync"/>), and when it
/// has, the pages are read again. A page left open shows the new poster by itself.</para>
/// </summary>
public sealed partial class ApertureApp
{
    // ── Who may ──────────────────────────────────────────────────────────

    private bool? _mayRefreshMetadata;
    private IMediaLibrary? _refreshAskedOf;
    private int _refreshAskedGeneration;

    /// <summary>Whether the refresh is offered: the server said this user is an administrator.</summary>
    internal bool CanRefreshMetadata =>
        _mayRefreshMetadata == true && _library is { } library && ReferenceEquals(_refreshAskedOf, library) && !IsOffline;

    /// <summary>From the browsing build: asks once per session. An ask that failed is made again when the
    /// data is next read again (F5), not at every build.</summary>
    private void EnsureMetadataPermission()
    {
        if (_library is not { } library) return;
        if (!ReferenceEquals(_refreshAskedOf, library))
        {
            _mayRefreshMetadata = null;
            ForgetRefreshes();   // another session's
        }
        else if (_mayRefreshMetadata is not null || _refreshAskedGeneration == _dataGeneration) return;
        _refreshAskedOf = library;
        _refreshAskedGeneration = _dataGeneration;
        _ = AskMayRefreshAsync(library);
    }

    private async Task AskMayRefreshAsync(IMediaLibrary library)
    {
        var may = await library.CanRefreshMetadataAsync().ConfigureAwait(false);
        if (!may.Ok) return;
        _app.Post(() =>
        {
            if (!ReferenceEquals(_library, library)) return;
            _mayRefreshMetadata = may.Value;
            if (may.Value) Rerender();   // nothing shows a no
        });
    }

    // ── The dialog ───────────────────────────────────────────────────────

    /// <summary>What a refresh is of: an item, or a whole library, whose <see cref="Kind"/> is null.</summary>
    internal sealed record RefreshTarget(string Id, string Name, MediaKind? Kind, string? Subtitle = null)
    {
        public static RefreshTarget For(MediaItem item) => new(item.Id, item.Name, item.Kind,
            item is { Kind: MediaKind.Episode or MediaKind.Season, SeriesName.Length: > 0 } ? item.SeriesName : null);
    }

    private RefreshDialog? _refreshDialog;

    /// <summary>The dialog that is open, for tests; null when none is.</summary>
    internal RefreshDialog? OpenRefresh => _refreshDialog;

    internal void OpenRefreshDialog(RefreshTarget target)
    {
        if (!CanRefreshMetadata || _library is not { } library || _refreshDialog is not null) return;
        MeasureDialogRoom();
        var dialog = new RefreshDialog(this, target, library);
        _refreshDialog = dialog;
        var shown = Dialog.Show<bool>(_window, controller =>
        {
            dialog.Controller = controller;
            var host = dialog.Mount();
            host.AccessibleRole(AccessibilityRole.Dialog).AccessibleName($"Refresh metadata of {target.Name}")
                .AutomationId("refresh-dialog");
            return host;
        });
        // Completed inline as it closes, by Refresh, Cancel, Escape or the scrim.
        shown.ContinueWith(_ => { if (ReferenceEquals(_refreshDialog, dialog)) _refreshDialog = null; }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>The dialog's choice and its content, built again on each.</summary>
    internal sealed class RefreshDialog(ApertureApp app, RefreshTarget target, IMediaLibrary library) : Component
    {
        private bool _images, _trickplay;

        public IDialogController<bool>? Controller { get; set; }

        /// <summary>Opens on the scan, as Jellyfin's does: the one that costs nothing to have asked for.</summary>
        public MetadataRefreshKind Kind { get; private set; } = MetadataRefreshKind.Scan;

        /// <summary>What is asked for. A scan leaves the pictures alone whatever the switches say.</summary>
        public MetadataRefresh Request => Kind == MetadataRefreshKind.Scan ? new(Kind) : new(Kind, _images, _trickplay);

        public void Choose(MetadataRefreshKind kind)
        {
            if (Kind == kind) return;
            Kind = kind;
            MarkDirty();
        }

        public void Confirm()
        {
            Controller?.Close(true);
            _ = app.RefreshMetadataAsync(library, target, Request);
        }

        public void Cancel() => Controller?.Close(false);

        public override Element Build()
        {
            var card = DialogCard(app._dialogRoom.Value, out var words);
            words.AddChild(Text.New("Refresh metadata").FontSize(16f).FontWeight(FontWeight.SemiBold)
                .TextColor(Halide.Text).AccessibleRole(AccessibilityRole.Heading));
            words.AddChild(Text.New(target.Subtitle is { } of ? $"{of} · {target.Name}" : target.Name)
                .FontSize(12f).TextColor(Halide.TextMuted).MaxLines(2).TextOverflow(TextOverflow.Ellipsis));

            var ways = Flex.Column(gap: Halide.S1).AccessibleRole(AccessibilityRole.Group).AccessibleName("How much");
            ways.AddChild(Way(MetadataRefreshKind.Scan, "Scan for new and updated files", "Reads only what has changed", "scan"));
            ways.AddChild(Way(MetadataRefreshKind.Missing, "Search for missing metadata", "Asks the providers again and fills in the gaps", "missing"));
            ways.AddChild(Way(MetadataRefreshKind.ReplaceAll, "Replace all metadata",
                "Asks the providers again and overwrites what is there, edits included. Locked fields stay.", "replace"));
            words.AddChild(ways);

            // Not for a scan, which leaves the pictures alone.
            if (Kind != MetadataRefreshKind.Scan)
            {
                var pictures = Flex.Column(gap: Halide.Phone ? Halide.S4 : Halide.S2)
                    .Padding(new Thickness(Halide.S1, Halide.S3, 0, Halide.S3));
                pictures.AddChild(Switch("Replace the images", _images, on => _images = on, "refresh-images"));
                pictures.AddChild(Switch("Replace the seek bar's previews (trickplay)", _trickplay, on => _trickplay = on, "refresh-trickplay"));
                words.AddChild(pictures);
            }

            words.AddChild(Text.New(target.Kind is null
                    ? "The server goes through the whole library, which can take hours. It asks the providers chosen in its dashboard."
                    : "The server does this in the background, with the providers chosen in its dashboard.")
                .FontSize(11.5f).TextColor(Halide.TextMuted));

            var actions = FootVerbs();
            actions.AddChild(Ui.Button(ButtonVariant.Secondary, "Cancel", Cancel, "refresh-cancel"));
            actions.AddChild(Ui.Button(ButtonVariant.Primary, "Refresh", Confirm, "refresh-confirm", Icons.Refresh));
            card.AddChild(actions);
            return card;
        }

        private Element Way(MetadataRefreshKind kind, string label, string what, string id) =>
            ChoiceRow(label, what, null, kind == Kind, () => Choose(kind), "refresh-" + id, $"{label}. {what}", whatLines: 3);

        private Element Switch(string label, bool on, Action<bool> set, string automationId)
        {
            var box = Checkbox.New(on, label);
            box.LabelGap = 10f;
            box.CheckedColor = Halide.Accent;
            box.CheckmarkColor = new Color(35, 23, 4);
            box.BoxColor = Halide.TextMuted;
            box.TextColor(Halide.TextDim).FontSize(12.5f);
            box.AutomationId = automationId;
            box.OnCheckedChanged(set);
            return box;
        }
    }

    // ── The asking, and its end ──────────────────────────────────────────

    /// <summary>A refresh the server took, until its item is seen saved.</summary>
    private sealed class RefreshWatch(RefreshTarget target, string stamp, bool alwaysSaves)
    {
        public RefreshTarget Target { get; } = target;
        /// <summary>The item's stamp from before the ask.</summary>
        public string Stamp { get; } = stamp;
        public bool AlwaysSaves { get; } = alwaysSaves;
        public int LooksLeft = RefreshLooks;
    }

    /// <summary>How often the watch looks, and how many times: two minutes in all. One film takes the server
    /// some seconds; one behind a library's refresh in its queue can take hours, and is not waited for.</summary>
    internal static readonly TimeSpan RefreshLookInterval = TimeSpan.FromSeconds(3);
    internal const int RefreshLooks = 40;

    private readonly List<RefreshWatch> _refreshes = [];
    private System.Threading.Timer? _refreshTimer;
    private bool _lookingAtRefreshes;

    /// <summary>Whether a refresh is being waited for, for tests.</summary>
    internal bool WatchingRefreshes => _refreshTimer is not null;

    internal async Task RefreshMetadataAsync(IMediaLibrary library, RefreshTarget target, MetadataRefresh refresh)
    {
        // Before the ask, or a quick server has saved the item by the time its stamp is read. A library's
        // own stamp says nothing about what is in it.
        string? before = null;
        if (target.Kind is not null && await library.GetMetadataStampAsync(target.Id).ConfigureAwait(false) is { Ok: true } stamp)
            before = stamp.Value;
        var asked = await library.RefreshMetadataAsync(target.Id, refresh).ConfigureAwait(false);
        _app.Post(() =>
        {
            if (!ReferenceEquals(_library, library)) return;
            if (!asked.Ok)
            {
                if (asked.Failure!.Kind == ApertureFailureKind.Forbidden)
                    Flash("Only the server's administrators may refresh metadata", ToastSeverity.Error);
                else FlashFailure(asked.Failure, target.Name);
                return;
            }
            if (target.Kind is null)
            {
                Flash($"The server is going through {target.Name}. What it finds shows when you refresh the page.", seconds: 5f);
                return;
            }
            Flash($"The server is refreshing {target.Name}");
            if (before is null) return;
            // Asked again before the last was seen done: the later ask is the one to wait for.
            _refreshes.RemoveAll(w => w.Target.Id == target.Id);
            _refreshes.Add(new RefreshWatch(target, before, refresh.AlwaysSaves));
            _refreshTimer ??= new System.Threading.Timer(_ => _app.Post(() => _ = LookAtRefreshesAsync()), null,
                RefreshLookInterval, RefreshLookInterval);
        });
    }

    /// <summary>One look: which of the items asked about the server has saved since.</summary>
    internal async Task LookAtRefreshesAsync()
    {
        if (_library is not { } library || _refreshes.Count == 0)
        {
            ForgetRefreshes();
            return;
        }
        // Not over a film: the pages under it would be read again and a toast drawn on it. The looks wait.
        if (_lookingAtRefreshes || _playingItem is not null) return;
        _lookingAtRefreshes = true;
        var looks = new List<(RefreshWatch Watch, ApertureResult<string?> Now)>();
        foreach (var watch in _refreshes.ToArray())
            looks.Add((watch, await library.GetMetadataStampAsync(watch.Target.Id).ConfigureAwait(false)));
        _app.Post(() =>
        {
            _lookingAtRefreshes = false;
            if (ReferenceEquals(_library, library)) TakeRefreshLooks(library, looks);
        });
    }

    private void TakeRefreshLooks(IMediaLibrary library, List<(RefreshWatch Watch, ApertureResult<string?> Now)> looks)
    {
        var done = new List<RefreshTarget>();
        foreach (var (watch, now) in looks)
        {
            if (!_refreshes.Contains(watch)) continue;   // asked again meanwhile
            // Gone is an end too: the scan found that the file is.
            bool gone = now is { Ok: false, Failure.Kind: ApertureFailureKind.NotFound };
            if (gone || (now is { Ok: true, Value: { } stamp } && stamp != watch.Stamp))
            {
                _refreshes.Remove(watch);
                done.Add(watch.Target);
                Flash(gone ? $"{watch.Target.Name} is no longer in the library" : RefreshedLine(watch.Target));
            }
            else if (--watch.LooksLeft <= 0)
            {
                _refreshes.Remove(watch);
                // A scan that found nothing new leaves no mark, so there is nothing to say of one.
                if (watch.AlwaysSaves)
                    Flash($"The server is still busy with {watch.Target.Name}. What it finds shows when you refresh the page.", seconds: 5f);
            }
        }
        if (_refreshes.Count == 0) ForgetRefreshes();
        if (done.Count > 0) ReadAgainAfterRefresh(library, done);
    }

    /// <summary>The server saves a series before it goes on to what is in it.</summary>
    private static string RefreshedLine(RefreshTarget target) => target.Kind switch
    {
        MediaKind.Series or MediaKind.Season => $"Refreshed {target.Name}. Its episodes follow.",
        MediaKind.BoxSet or MediaKind.Folder => $"Refreshed {target.Name}. What is in it follows.",
        _ => $"Refreshed {target.Name}",
    };

    /// <summary>
    /// Everything on screen read again, as F5 does, but for the library's grid. This comes by itself,
    /// seconds after it was asked for, and by then the user may be far down a long list: the grid keeps
    /// what it has loaded and where it is, and the item's own card is made again in place.
    /// </summary>
    private void ReadAgainAfterRefresh(IMediaLibrary library, List<RefreshTarget> done)
    {
        string old = _dataGeneration + "|";
        _dataGeneration++;
        if (_gridKey is { } key && key.StartsWith(old, StringComparison.Ordinal)) _gridKey = $"{_dataGeneration}|{key[old.Length..]}";
        foreach (var target in done)
            if (_gridItems.Any(i => i.Id == target.Id) || _queue.Any(i => i.Id == target.Id))
                _ = PatchFromServerAsync(library, target.Id);
        Rerender();
    }

    private async Task PatchFromServerAsync(IMediaLibrary library, string itemId)
    {
        var result = await library.GetItemAsync(itemId).ConfigureAwait(false);
        if (!result.Ok) return;
        var now = result.Value;
        _app.Post(() =>
        {
            if (!ReferenceEquals(_library, library)) return;
            // What a refresh can change of what a card shows; the rest stays the list's.
            PatchItem(itemId, old => old with
            {
                Name = now.Name,
                PrimaryImageTag = now.PrimaryImageTag,
                PrimaryAspectRatio = now.PrimaryAspectRatio,
                BackdropImageTag = now.BackdropImageTag,
                BackdropItemId = now.BackdropItemId,
                ProductionYear = now.ProductionYear,
                Overview = now.Overview,
                RunTime = now.RunTime,
                OfficialRating = now.OfficialRating,
                CommunityRating = now.CommunityRating,
                Genres = now.Genres,
                IndexNumber = now.IndexNumber,
                ParentIndexNumber = now.ParentIndexNumber,
            });
        });
    }

    private void ForgetRefreshes()
    {
        _refreshes.Clear();
        _refreshTimer?.Dispose();
        _refreshTimer = null;
    }
}
