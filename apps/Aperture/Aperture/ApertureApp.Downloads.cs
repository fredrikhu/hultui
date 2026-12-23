using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Theme;
using HultUI;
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

namespace Aperture;

/// <summary>
/// Downloads (docs/design/OFFLINE-DOWNLOADS.md): a film or an episode fetched from the server to play
/// later with no network. The queue and the catalogue are <see cref="DownloadQueue"/> and
/// <see cref="DownloadCatalog"/> in Aperture.Core; this file is what the app shows of them — the
/// Download button on an item's page, the Downloads page, the offline start, and on the desktop the
/// question before quitting with a download running.
///
/// <para>Each account has its own downloads, opened with the session (online, or offline from the
/// account last used) and closed with it. With no <see cref="IDownloadPlatform"/> (a TV) none of
/// this is built.</para>
/// </summary>
public sealed partial class ApertureApp
{
    private readonly IDownloadPlatform? _downloadPlatform;
    private readonly HttpMessageHandler? _downloadHttp;
    private DownloadQueue? _downloads;
    private ProgressStore? _offlineProgress;
    private ProgressSync? _progressSync;
    private string? _downloadsAccount;

    /// <summary>What the signed-in user may download: null until the server has said.</summary>
    private DownloadPermission? _mayDownload;

    /// <summary>A change from the queue is posted to the UI thread once until it has run.</summary>
    private int _downloadsPosted;

    /// <summary>The states the last build showed, so a change of state builds at once and a change of
    /// progress alone builds what shows it at most once a second.</summary>
    private string _downloadsShown = "";
    private long _downloadsBuiltAt;

    /// <summary>The catalogue's state version and the queue's wait the states were last looked at for: a
    /// tick that moved neither is progress alone.</summary>
    private int _downloadsShownVersion = -1;
    private DownloadWait _downloadsShownWait;

    private Timer? _reconnectTimer;
    private bool _reconnecting;
    private bool _quitAnyway;

    /// <summary>The account's download queue, or null (no platform, or no account open).</summary>
    internal DownloadQueue? Downloads => _downloads;

    /// <summary>Browsing the downloads with no server.</summary>
    internal bool IsOffline => _library is DownloadedLibrary;

    /// <summary>Whether the Download verbs are offered: a device that downloads, a user the server
    /// lets, and a server to download from.</summary>
    private bool CanOfferDownloads => _downloads is not null && _mayDownload is { Any: true } && !IsOffline;

    // ── The account's downloads ──────────────────────────────────────────

    /// <summary>Opens this account's downloads, unless they are the ones open.</summary>
    private void OpenDownloads(ServerInfo server, string userId)
    {
        if (_downloadPlatform is null) return;
        var account = server.Id + "/" + userId;
        if (_downloadsAccount == account && _downloads is not null) return;
        CloseDownloads();
        var catalog = new DownloadCatalog(_downloadPlatform.StorageRoot, server.Id, userId);
        _offlineProgress = new ProgressStore(catalog.Folder);
        _progressSync = new ProgressSync(catalog, _offlineProgress);
        _downloads = new DownloadQueue(catalog, _downloadPlatform, _downloadHttp)
        {
            AllowMetered = _settings.Data.DownloadOnMobileData,
        };
        _downloads.Changed += OnDownloadsChanged;
        _downloadsAccount = account;
        _downloadsShown = "";
        _downloadsShownVersion = -1;
        ApplyDownloadFolder();
        CountDownloaded(_downloads.Catalog.Snapshot());
        _downloads.Start();
    }

    /// <summary>Closes the open account's downloads. What is on disk stays, partial files too: the
    /// account's next session continues them.</summary>
    private void CloseDownloads()
    {
        StopReconnecting();
        if (_downloads is { } queue)
        {
            queue.Changed -= OnDownloadsChanged;
            queue.Dispose();
        }
        _downloads = null;
        _offlineProgress = null;
        _progressSync = null;
        _downloadsAccount = null;
        _mayDownload = null;
        CountDownloaded(null);
        ForgetDownloadedItems();
    }

    /// <summary>The signed-in server is where the queue downloads from; asks whether this user may.</summary>
    private void AttachDownloads(IMediaLibrary library)
    {
        if (_downloadPlatform is null) return;
        OpenDownloads(library.Server, library.User.Id.ToString("N"));
        _downloads!.Attach(library);
        _mayDownload = null;
        _ = AskMayDownloadAsync(library);
        _ = SyncProgressAsync(library);
    }

    /// <summary>
    /// Sends what was watched offline to the server that has just answered (§6): at a start online,
    /// a sign-in, or the server coming back. The pages are built again if anything changed, as the
    /// resume points and watched marks now agree with the server.
    /// </summary>
    private async Task SyncProgressAsync(IMediaLibrary library)
    {
        if (_progressSync is not { } sync || _offlineProgress is not { Count: > 0 }) return;
        // Called as the library is, from here: the library's own calls leave this thread at their
        // first wait.
        var result = await sync.SyncAsync(library).ConfigureAwait(false);
        if (result.Written + result.Superseded == 0) return;
        _app.Post(() =>
        {
            if (!ReferenceEquals(_library, library)) return;
            _dataGeneration++;
            Rerender();
        });
    }

    /// <summary>A finished download of the item, as something to play, while online (§5): the file
    /// starts at once, costs the server nothing and plays through bad Wi-Fi. Null when there is none
    /// or its file is gone.</summary>
    private PlaybackTarget? DownloadedTarget(string itemId, TimeSpan from)
    {
        if (IsOffline || _downloads is not { } queue) return null;
        if (queue.Catalog.VideoPath(itemId) is not { } path || queue.Catalog.Find(itemId) is not { } record) return null;
        return DownloadedLibrary.TargetOf(queue.Catalog, record, path, from);
    }

    private async Task AskMayDownloadAsync(IMediaLibrary library)
    {
        var may = await library.GetDownloadPermissionAsync().ConfigureAwait(false);
        _app.Post(() =>
        {
            if (!ReferenceEquals(_library, library)) return;
            _mayDownload = may.Ok ? may.Value : DownloadPermission.None;
            Rerender();
        });
    }

    /// <summary>From the queue's thread: builds what shows downloads, once per change.</summary>
    private void OnDownloadsChanged()
    {
        if (Interlocked.Exchange(ref _downloadsPosted, 1) == 1) return;
        _app.Post(() =>
        {
            Interlocked.Exchange(ref _downloadsPosted, 0);
            DownloadsChangedOnUi();
        });
    }

    /// <summary>The records copied for a look at the states, for tests: a progress tick copies none.</summary>
    internal int DownloadStateLooks { get; private set; }

    private void DownloadsChangedOnUi()
    {
        if (_downloads is not { } queue) return;
        // Progress alone moves no state, and only the pages that show progress need it: a tick that
        // moved none costs Home, a grid or Settings a comparison, not a copy of every record (plan 17
        // round 22: 71 KB a tick at 212 records). Read before the copy, so a state that moves meanwhile
        // is looked at again on the next tick.
        int version = queue.Catalog.StateVersion;
        var wait = queue.Wait;
        bool stateMoved = false;
        if (version != _downloadsShownVersion || wait != _downloadsShownWait)
        {
            _downloadsShownVersion = version;
            _downloadsShownWait = wait;
            DownloadStateLooks++;
            var records = queue.Catalog.Snapshot();
            // A state that moved to Done or Failed is said, wherever the viewer is.
            var shown = ShownStates(records, wait);
            stateMoved = shown != _downloadsShown;
            if (stateMoved)
            {
                SayDownloadChanges(_downloadsShown, records);
                CountDownloaded(records);
            }
            _downloadsShown = shown;
        }
        long now = Environment.TickCount64;
        if (stateMoved)
        {
            // Every page, and the rail when its door comes or goes.
            _downloadsBuiltAt = now;
            Rerender();
            return;
        }

        // Progress alone builds what shows it, at most once a second: the Downloads page (bars, bytes,
        // speeds), and an item's Download button, alone. A season's page shows its episodes' states,
        // counted on its button and marked on their rows, which progress does not move: it builds for a
        // state, once or twice an episode, not each second (plan 17 round 22: 81 KB a build, about one
        // a second, while its button said "Downloading · 0 of 4").
        if (Current.View != ApertureView.Downloads && !DownloadButtonMoved()) return;
        if (now - _downloadsBuiltAt < 1000) { ScheduleDownloadsBuild(); return; }
        _downloadsBuiltAt = now;
        BuildProgress();
    }

    /// <summary>What a tick of progress builds: the Downloads page, or an item's Download button alone.</summary>
    private void BuildProgress()
    {
        if (Current.View == ApertureView.Downloads) RerenderView();
        else if (DownloadButtonMoved()) _downloadButtonMoved.Value++;
    }

    private bool _downloadsBuildScheduled;

    /// <summary>Progress that came within a second of the last build: built once the second is up.</summary>
    private void ScheduleDownloadsBuild()
    {
        if (_downloadsBuildScheduled) return;
        _downloadsBuildScheduled = true;
        _ = Task.Delay(1000).ContinueWith(_ => _app.Post(() =>
        {
            _downloadsBuildScheduled = false;
            _downloadsBuiltAt = Environment.TickCount64;
            BuildProgress();
        }), TaskScheduler.Default);
    }

    private static string ShownStates(IReadOnlyList<DownloadRecord> records, DownloadWait wait) =>
        wait + "|" + string.Join(",", records.Select(r => r.ItemId + ":" + r.State));

    /// <summary>Says a download that finished or failed since the last look.</summary>
    private void SayDownloadChanges(string before, IReadOnlyList<DownloadRecord> records)
    {
        if (before.Length == 0) return;
        foreach (var record in records)
        {
            if (before.Contains(record.ItemId + ":" + record.State, StringComparison.Ordinal)) continue;
            if (!before.Contains(record.ItemId + ":", StringComparison.Ordinal)) continue;
            if (record.State == DownloadState.Done)
                Flash($"Downloaded {record.Item.Name}", ToastSeverity.Success);
            else if (record.State == DownloadState.Failed)
                Flash($"Download failed: {record.Error ?? record.Item.Name}", ToastSeverity.Error);
        }
    }

    /// <summary>
    /// Every finished download, as the pages show them: with what was watched offline. Read again only when the
    /// catalogue's finished downloads or the offline watches moved (<see cref="DownloadCatalog.DoneVersion"/>,
    /// <see cref="ProgressStore.Version"/>); a progress build of the Downloads page copied every record and made
    /// every item again (plan 17 round 22). An item whose download and offline watch are the ones it was made
    /// from is the item made then, so the card made with it is handed back (<see cref="DownloadCard"/>): a
    /// download that finishes makes its own card, not every card. The catalogue replaces a download's details
    /// rather than change them in place, so the same details are the same object.
    /// </summary>
    private IReadOnlyList<MediaItem> DownloadedItems()
    {
        if (_downloads is not { } queue || _offlineProgress is not { } progress || _library is null) return [];
        var catalog = queue.Catalog;
        // Read before the records, so a change made meanwhile is read again next time.
        var from = new DoneItemsSource(catalog, catalog.DoneVersion, progress, progress.Version);
        if (from == _doneItemsFrom) return _doneItems;
        DownloadedItemsRead++;
        var items = new List<MediaItem>();
        var byId = new Dictionary<string, DoneItem>(StringComparer.Ordinal);
        foreach (var record in catalog.Snapshot())
        {
            if (record is not { State: DownloadState.Done, FileName: not null }) continue;
            var offline = progress.Get(record.ItemId);
            var watch = new OfflineWatch(offline is not null, offline?.Played == true, offline?.PositionTicks ?? 0);
            var item = _doneItemsById.TryGetValue(record.ItemId, out var was) && ReferenceEquals(was.Details, record.Item)
                       && was.Watch == watch
                ? was.Item
                : DownloadedLibrary.ItemOf(record.Item, offline);
            byId[record.ItemId] = new DoneItem(record.Item, watch, item);
            items.Add(item);
        }
        _doneItems = items;
        _doneItemsById = byId;
        _doneItemsFrom = from;
        return items;
    }

    /// <summary>What <see cref="DownloadedItems"/> last read, from which catalogue and progress store at which versions.</summary>
    private IReadOnlyList<MediaItem> _doneItems = [];
    private DoneItemsSource _doneItemsFrom;
    private Dictionary<string, DoneItem> _doneItemsById = new(StringComparer.Ordinal);

    private readonly record struct DoneItemsSource(DownloadCatalog? Catalog, int Version, ProgressStore? Progress, int ProgressVersion);

    /// <summary>What an item's offline watch says, as <see cref="DownloadedLibrary.ItemOf"/> reads it.</summary>
    private readonly record struct OfflineWatch(bool Known, bool Played, long PositionTicks);

    private readonly record struct DoneItem(DownloadedItem Details, OfflineWatch Watch, MediaItem Item);

    /// <summary>Reads of the finished downloads (<see cref="DownloadedItems"/>), for tests.</summary>
    internal int DownloadedItemsRead { get; private set; }

    private void ForgetDownloadedItems()
    {
        _doneItems = [];
        _doneItemsFrom = default;
        _doneItemsById.Clear();
        _downloadCards.Clear();
    }

    // ── Verbs ────────────────────────────────────────────────────────────

    /// <summary>Queues the item as <paramref name="request"/> says: what the sheet calls once its
    /// Download is pressed (ApertureApp.DownloadSheet.cs).</summary>
    internal void StartDownload(MediaItem item, bool full, DownloadRequest? request = null)
    {
        if (_downloads is not { } queue || !CanOfferDownloads) return;
        request ??= DownloadRequest.Original;
        // What the server lets this user have: the sheet offers nothing else, and a caller that asks
        // for it anyway gets nothing.
        if (request.Quality == DownloadQuality.Original ? _mayDownload?.Original != true : _mayDownload?.SmallerCopy != true)
            return;
        if (queue.Enqueue(item, full, request: request)) RerenderView();
    }

    /// <summary>Takes a download off the device, stopping it first if it is what is playing.</summary>
    internal void RemoveDownload(string itemId)
    {
        if (_downloads is not { } queue) return;
        if (_playingItem?.Id == itemId) StopPlayback(report: true);
        queue.Remove(itemId);
        _offlineProgress?.Forget(itemId);
        // Offline, the item's page is gone with its file.
        if (IsOffline && Current.View == ApertureView.Detail && Current.Id == itemId) GoBack();
        RerenderView();
    }

    /// <summary>The verbs a download's state offers: the button's menu, a card's menu, a row's.</summary>
    private List<ContextMenuItem> DownloadVerbs(MediaItem item, DownloadRecord? record)
    {
        var verbs = new List<ContextMenuItem>();
        if (_downloads is not { } queue) return verbs;
        var id = item.Id;
        switch (record?.State)
        {
            case null when CanOfferDownloads && item.IsPlayable:
                verbs.Add(new ContextMenuItem { Label = "Download…", Action = () => OpenDownloadSheet(item, full: false) });
                break;
            case DownloadState.Queued:
                if (queue.Wait == DownloadWait.Metered && !record.AllowMetered)
                    verbs.Add(new ContextMenuItem { Label = "Download now on mobile data", Action = () => queue.AllowMeteredFor(id) });
                verbs.Add(new ContextMenuItem { Label = "Pause download", Action = () => queue.Pause(id) });
                verbs.Add(new ContextMenuItem { Label = "Cancel download", Action = () => RemoveDownload(id) });
                break;
            case DownloadState.Running:
                verbs.Add(new ContextMenuItem { Label = "Pause download", Action = () => queue.Pause(id) });
                verbs.Add(new ContextMenuItem { Label = "Cancel download", Action = () => RemoveDownload(id) });
                break;
            case DownloadState.Paused:
                verbs.Add(new ContextMenuItem { Label = "Resume download", Action = () => queue.Resume(id) });
                verbs.Add(new ContextMenuItem { Label = "Cancel download", Action = () => RemoveDownload(id) });
                break;
            case DownloadState.Done:
                verbs.Add(new ContextMenuItem { Label = "Delete download", Action = () => RemoveDownload(id) });
                break;
            case DownloadState.Failed:
                verbs.Add(new ContextMenuItem { Label = "Retry download", Action = () => queue.Retry(id) });
                verbs.Add(new ContextMenuItem { Label = "Remove download", Action = () => RemoveDownload(id) });
                break;
        }
        return verbs;
    }

    /// <summary>A card's menu gains the download's verbs.</summary>
    private void AddDownloadMenu(List<ContextMenuItem> items, MediaItem item)
    {
        if (_downloads is null || !item.IsPlayable) return;
        var verbs = DownloadVerbs(item, _downloads.Catalog.Find(item.Id));
        if (verbs.Count == 0) return;
        items.Add(ContextMenuItem.Separator());
        items.AddRange(verbs);
    }

    // ── The button on an item's page ─────────────────────────────────────
    //
    // The Download button is a part of its page (HultUI.Core.Components.Part, as the title bar and the
    // rail are): the one thing on a film's or an episode's page that a download's progress moves. A tick
    // that moves what it says ("Downloading · 41 %") builds the button alone, at most once a second, not
    // the page around it (plan 17 round 22: 54 KB a build of a film's page, about 1.7 builds a second
    // while it downloaded). Every build of the page builds the button as well: a state that moves can
    // move its place in the line.

    private readonly PartGroup _downloadButtonGroup = new();
    private readonly Signal<int> _downloadButtonMoved = new(0);
    private Part? _downloadButtonPart;

    /// <summary>The item the page's latest build placed the button for.</summary>
    private MediaItem? _downloadButtonItem;

    /// <summary>What the button's latest build showed of its download.</summary>
    private DownloadButtonShows _downloadButtonShown;

    /// <summary>The app's build the button last built in, and the one that last placed it.</summary>
    private int _downloadButtonBuiltIn = -1, _downloadButtonPlacedIn = -1;

    /// <summary>Builds of the Download button's part, for tests.</summary>
    internal int DownloadButtonBuilds => _downloadButtonPart?.Builds ?? 0;

    /// <summary>What progress can move on the button: how far its download is, while it runs or is
    /// paused (its state and whether it may use mobile data, too, with no build of the page between).</summary>
    private readonly record struct DownloadButtonShows(DownloadState? State, string? Progress, bool AllowMetered);

    private static DownloadButtonShows ShowsOf(DownloadRecord? record) => new(record?.State,
        record is { State: DownloadState.Running or DownloadState.Paused } ? Percent(record) : null,
        record?.AllowMetered == true);

    /// <summary>The Download button's host, for the verb row of the page's build; null where there is
    /// no button (<see cref="DownloadButton"/>).</summary>
    private Element? PlaceDownloadButton(MediaItem item)
    {
        if (_downloads is not { } queue || !item.IsPlayable) return null;
        if (!CanOfferDownloads && queue.Catalog.Find(item.Id) is null) return null;
        _downloadButtonItem = item;
        _downloadButtonPlacedIn = Builds;
        var part = _downloadButtonPart ??= new Part(_downloadButtonGroup, BuildDownloadButtonPart, own: _downloadButtonMoved);
        var host = part.Mount();
        // Built just now, when its host was made; else again, with the page.
        part.Place(stale: _downloadButtonBuiltIn != Builds);
        return host;
    }

    private Element BuildDownloadButtonPart()
    {
        _downloadButtonBuiltIn = Builds;
        var item = _downloadButtonItem!;
        var record = _downloads?.Catalog.Find(item.Id);
        _downloadButtonShown = ShowsOf(record);
        // Gone since the page placed it (cancelled, signed out): nothing, till the page's next build.
        return DownloadButton(item, record) ?? Box.New();
    }

    /// <summary>From a tick of progress: whether the Download button on the page on screen no longer
    /// says what its download is doing. One record copied, whatever the catalogue holds.</summary>
    private bool DownloadButtonMoved() =>
        _downloadButtonPart is not null && _downloadButtonPlacedIn == Builds
        && _downloadButtonItem is { } item && Current.View == ApertureView.Detail && Current.Id == item.Id
        && _downloads is { } queue && ShowsOf(queue.Catalog.Find(item.Id)) != _downloadButtonShown;

    /// <summary>
    /// The Download button in a film's or an episode's verb row (§7): Download; then what the download
    /// is doing, with its verbs in the button's menu, which a click, the menu key or a long press opens.
    /// Null where there is nothing to offer: no platform, a user the server does not let, or an item
    /// that is not downloaded on a page shown offline.
    /// </summary>
    private Element? DownloadButton(MediaItem item, DownloadRecord? record)
    {
        if (_downloads is not { } queue || !item.IsPlayable) return null;
        if (record is null && !CanOfferDownloads) return null;

        if (record is null)
            return Ui.Button(ButtonVariant.Secondary, "Download", () => OpenDownloadSheet(item, full: true),
                "detail-download", Icons.Download);

        var (label, glyph) = DownloadLabel(record, queue);
        var button = Ui.Button(ButtonVariant.Secondary, label, null, "detail-download", glyph);
        button.AccessibleName = $"{label}, {item.Name}";
        if (record.State == DownloadState.Failed && record.Error is { Length: > 0 } why)
            button.Tooltip(why);
        var verbs = DownloadVerbs(item, record);
        button.ContextMenu(() => DownloadVerbs(item, queue.Catalog.Find(item.Id)));
        if (verbs.Count > 0)
            button.OnClick(e => _window.OpenContextMenu(e.CurrentTarget, e.Position));
        return button;
    }

    /// <summary>What a download's button says, and its glyph.</summary>
    private (string Label, string Glyph) DownloadLabel(DownloadRecord record, DownloadQueue queue)
    {
        return record.State switch
        {
            DownloadState.Done => (string.Join(" · ", new[] { "Downloaded", CopyLabel(record), record.TotalBytes is { } size ? Size(size) : null }
                .Where(p => p is not null)), Icons.Downloaded),
            DownloadState.Running => ($"Downloading · {Percent(record)}", Icons.Download),
            DownloadState.Paused => ($"Paused · {Percent(record)}", Icons.Pause),
            DownloadState.Failed => ("Download failed", Icons.Warning),
            _ => (WaitingLabel(record, queue), Icons.Pending),
        };
    }

    /// <summary>What a waiting download says: why the queue waits, or its place in line among those waiting,
    /// read from <paramref name="going"/> (the Downloads page's one copy of what is on its way) when given. Each
    /// waiting row used to copy every record for it, finished ones too: 14 KB a row at 70 records (plan 17
    /// round 22).</summary>
    private string WaitingLabel(DownloadRecord record, DownloadQueue queue, IReadOnlyList<DownloadRecord>? going = null)
    {
        switch (queue.Wait)
        {
            case DownloadWait.Network: return IsOffline ? "Waiting for the server" : "Waiting for the network";
            case DownloadWait.Metered when !record.AllowMetered: return "Waiting for Wi-Fi";
            case DownloadWait.NoSpace: return "Waiting · not enough space";
            case DownloadWait.SignIn: return "Sign in to continue";
            case DownloadWait.Suspended: return "Waiting · paused by Android";
        }
        // Its place among those waiting, in queue order; 0 when it is not among them.
        int place = 0, at = 0;
        var records = going ?? queue.Catalog.Unfinished();
        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            if (r.State != DownloadState.Queued) continue;
            at++;
            if (r.ItemId != record.ItemId) continue;
            place = at;
            break;
        }
        return place <= 1 && queue.RunningId is null ? "Waiting" : $"Waiting · {Ordinal(place)} in line";
    }

    /// <summary>A copy's size, "720p"; null for the original, which needs no word.</summary>
    private static string? CopyLabel(DownloadRecord record) =>
        record.Quality == DownloadQuality.Original ? null : DownloadQualities.Label(record.Quality);

    private static string Percent(DownloadRecord record) =>
        record.Progress is { } progress ? $"{(int)(progress * 100)} %" : Size(record.Bytes);

    private static string Ordinal(int n) => (n % 100) switch
    {
        11 or 12 or 13 => n + "th",
        _ => (n % 10) switch { 1 => n + "st", 2 => n + "nd", 3 => n + "rd", _ => n + "th" },
    };

    /// <summary>Bytes in the unit a person reads: "850 MB", "12.4 GB".</summary>
    internal static string Size(long bytes)
    {
        const double Mb = 1024 * 1024, Gb = Mb * 1024;
        if (bytes >= Gb) return (bytes / Gb).ToString(bytes >= 100 * Gb ? "0" : "0.0") + " GB";
        if (bytes >= Mb) return (bytes / Mb).ToString("0") + " MB";
        return Math.Max(0, bytes / 1024) + " KB";
    }

    // ── The Downloads page ───────────────────────────────────────────────

    /// <summary>
    /// The Downloads page (§7): what is on its way, with its bar and its verbs; then what is downloaded,
    /// as cards the arrows walk (Enter opens, Space plays, the menu deletes); and the storage line.
    /// Offline it is where Aperture opens, under the strip that says so.
    /// </summary>
    private Element BuildDownloadsView()
    {
        var column = Flex.Column(gap: 0).FlexGrow(1).AutomationId("downloads");

        var bar = Flex.Row(gap: Halide.S3).FlexShrink(0)
            .Height(56).AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Halide.S5, 0, Halide.S5))
            .BorderColor(Halide.Border).BorderWidth(new Thickness(0, 0, 1, 0));
        if (CanGoBack)
            bar.AddChild(Ui.IconButton(Icons.Back, "Back (Esc)", () => GoBack(), 15f, Halide.TextMuted, "downloads-back"));
        bar.AddChild(Text.New("Downloads").FontSize(18f).FontWeight(FontWeight.SemiBold).TextColor(Halide.Text)
            .AccessibleRole(AccessibilityRole.Heading));
        bar.AddChild(Box.New().FlexGrow(1));
        if (StorageLine() is { } storage)
            bar.AddChild(Ui.Mono(storage, 11.5f, Halide.TextFaint).AutomationId("downloads-storage").FlexShrink(1));
        column.AddChild(bar);

        if (IsOffline) column.AddChild(OfflineStrip());

        // What is on its way, copied once for its rows and their places in line; the finished ones only when
        // they moved (DownloadedItems).
        IReadOnlyList<DownloadRecord> going = _downloads?.Catalog.Unfinished() ?? [];
        var done = DownloadedItems();

        if (going.Count == 0 && done.Count == 0)
        {
            var empty = Flex.Column(gap: Halide.S2).FlexGrow(1)
                .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center);
            empty.AddChild(Ui.Icon(Icons.Download, 24f, Halide.TextFaint));
            empty.AddChild(Text.New("Nothing downloaded yet").FontSize(15f).FontWeight(FontWeight.SemiBold).TextColor(Halide.TextDim));
            empty.AddChild(Text.New("A film's or an episode's page has a Download button.").FontSize(12f).TextColor(Halide.TextMuted));
            column.AddChild(empty);
            SetCursorList("downloads", [], 1);
            _downloadCards.Clear();
            return column;
        }

        var scroll = ScrollView.Vertical().FlexGrow(1);
        var page = Flex.Column(gap: Halide.S4).Padding(new Thickness(Halide.S4, Halide.S5, Halide.S5, Halide.S5));

        // The page's parts are keyed, so the cards' row is matched with the one it replaces when the In progress
        // part comes or goes (by place it was patched from the list of rows, and every card moved).
        if (going.Count > 0)
        {
            page.AddChild(Keyed(Ui.SectionHeading("In progress", WaitLine()), "downloads-going-heading"));
            var list = Flex.Column(gap: Halide.S2);
            foreach (var record in going) list.AddChild(DownloadRow(record, going));
            page.AddChild(Keyed(list, "downloads-going"));
        }

        if (done.Count > 0)
        {
            page.AddChild(Keyed(Ui.SectionHeading("Downloaded", done.Count.ToString()), "downloads-done-heading"));
            if (DeleteWatchedButton(done) is { } deleteWatched)
                page.AddChild(Keyed(Flex.Row(gap: Halide.S2).Children(deleteWatched), "downloads-done-watched"));
            var wrap = Flex.Row(gap: Halide.PosterGap).AlignItems(AlignItems.FlexStart);
            wrap.Flex.Wrap = FlexWrap.Wrap;
            wrap.Gap(Halide.PosterGap);
            SetCursorList("downloads", done, VisibleCards(Halide.StillWidth));
            _downloadCards.Begin(Builds);
            for (int i = 0; i < done.Count; i++) wrap.AddChild(DownloadCard(done[i], i));
            page.AddChild(Keyed(wrap, "downloads-done"));
        }
        else
        {
            SetCursorList("downloads", [], 1);
            _downloadCards.Clear();
        }

        scroll.AddChild(page);
        column.AddChild(scroll);
        return column;
    }

    private static T Keyed<T>(T element, string key) where T : Element
    {
        element.Key = key;
        return element;
    }

    /// <summary>
    /// A finished download's card, handed back as it is when what it shows is what it was made with in the
    /// build before (REACTIVITY.md, "Hand back the elements a key does not change"): its item (the same item
    /// while its download and its offline watch are, <see cref="DownloadedItems"/>), its place in the walk, the
    /// cursor on it, the picture it draws, its downloaded mark and the scale its glyphs are cut at. The page
    /// builds once a second while anything downloads, and on each state that moves; it made every card again
    /// each time, about 9 KB a card (plan 17 round 22: 840 KB a build at 60 finished and 10 on their way). The
    /// picture is asked for either way, which keeps one on screen recent in the cache and finds a card whose
    /// picture the cache let go of.
    /// </summary>
    private Element DownloadCard(MediaItem item, int index)
    {
        var picture = ShownPicture(item, ImageKind.Backdrop, Halide.StillWidth, Halide.StillHeight);
        var state = new DownloadCardState(item, index, MarkOf(index), picture, IsDownloaded(item.Id), Ui.DisplayScale);
        if (_downloadCards.TryKeep(item.Id, state, out var kept)) return kept;
        DownloadCardsMade++;
        return _downloadCards.Made(item.Id, state, StillCard(item, index, picture));
    }

    /// <summary>What a finished download's card shows; see <see cref="DownloadCard"/>.</summary>
    private readonly record struct DownloadCardState(MediaItem Item, int Index, CardMark Mark, CardArt Picture,
        bool Downloaded, float Scale);

    /// <summary>The Downloads page's cards, by item, numbered by the app's builds.</summary>
    private readonly KeptElements<DownloadCardState> _downloadCards = new();

    /// <summary>Finished downloads' cards made (not handed back), for tests.</summary>
    internal int DownloadCardsMade { get; private set; }

    /// <summary>Why the queue is not moving, for the In progress heading; null when it is.</summary>
    private string? WaitLine() => _downloads?.Wait switch
    {
        DownloadWait.Network => IsOffline ? "waiting for the server" : "waiting for the network",
        DownloadWait.Metered => "waiting for Wi-Fi",
        DownloadWait.NoSpace => "waiting: not enough space",
        DownloadWait.SignIn => "sign in to continue",
        DownloadWait.Suspended => "paused by Android",
        _ => null,
    };

    /// <summary>One download on its way: its title, what it is doing, a bar, and its verbs as buttons.
    /// <paramref name="going"/> is every download on its way, for its place in line.</summary>
    private Element DownloadRow(DownloadRecord record, IReadOnlyList<DownloadRecord> going)
    {
        var queue = _downloads!;
        var item = record.Item.ToMediaItem(record.Item.Played, null);
        var row = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center)
            .Padding(new Thickness(Halide.S3, Halide.S4, Halide.S3, Halide.S4))
            .CornerRadius(Halide.Radius2)
            .Background(Halide.Surface)
            .BorderColor(Halide.Border).BorderWidth(1f)
            .AutomationId("download-" + record.ItemId);
        if (Halide.Phone) row.Flex.Wrap = FlexWrap.Wrap;

        var text = Flex.Column(gap: 4).FlexGrow(1).FlexShrink(1).MinWidth(Dimension.Px(0));
        var title = item.Kind == MediaKind.Episode && item.SeriesName is { Length: > 0 } series
            ? $"{series} · {item.SubLine} · {item.Name}"
            : item.Name;
        text.AddChild(Ui.Line(title, 13f, Halide.Text));
        var status = RowStatus(record, queue, going);
        text.AddChild(Ui.Line(status, 11.5f, record.State == DownloadState.Failed ? Halide.StatusFail : Halide.TextMuted));
        if (record.Progress is { } progress && record.State != DownloadState.Failed)
            text.AddChild(Bar(progress));
        row.AddChild(text);
        row.AccessibleRole(AccessibilityRole.Group).AccessibleName($"{title}: {status}");

        var verbs = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center).FlexShrink(0);
        if (Halide.Phone)
        {
            // A line of their own under the text, wrapping there: "Pause · Use mobile data · Cancel"
            // is wider than a phone held upright.
            verbs.Box.Width = Dimension.Percent(100);
            verbs.Flex.Wrap = FlexWrap.Wrap;
        }
        var id = record.ItemId;
        switch (record.State)
        {
            case DownloadState.Running or DownloadState.Queued:
                verbs.AddChild(Ui.Button(ButtonVariant.Ghost, "Pause", () => queue.Pause(id), "download-pause-" + id, Icons.Pause));
                break;
            case DownloadState.Paused:
                verbs.AddChild(Ui.Button(ButtonVariant.Ghost, "Resume", () => queue.Resume(id), "download-resume-" + id, Icons.Download));
                break;
            case DownloadState.Failed:
                verbs.AddChild(Ui.Button(ButtonVariant.Ghost, "Retry", () => queue.Retry(id), "download-retry-" + id, Icons.Refresh));
                break;
        }
        if (record.State == DownloadState.Queued && queue.Wait == DownloadWait.Metered && !record.AllowMetered)
            verbs.AddChild(Ui.Button(ButtonVariant.Ghost, "Use mobile data", () => queue.AllowMeteredFor(id), "download-metered-" + id));
        verbs.AddChild(Ui.Button(ButtonVariant.Ghost, record.State == DownloadState.Failed ? "Remove" : "Cancel",
            () => RemoveDownload(id), "download-cancel-" + id, Icons.Withdraw));
        row.AddChild(verbs);
        return row;
    }

    private string RowStatus(DownloadRecord record, DownloadQueue queue, IReadOnlyList<DownloadRecord> going)
    {
        switch (record.State)
        {
            case DownloadState.Running:
            {
                var parts = new List<string>();
                if (CopyLabel(record) is { } copy) parts.Add(copy);
                parts.Add(Percent(record));
                // A copy's size is the server's to find out as it goes: until it is done, it is a guess.
                if (record.TotalBytes is { } total)
                    parts.Add(record.Quality == DownloadQuality.Original
                        ? $"{Size(record.Bytes)} of {Size(total)}"
                        : $"{Size(record.Bytes)} of about {Size(total)}");
                double speed = queue.Speed;
                if (speed > 0)
                {
                    parts.Add(Size((long)speed) + "/s");
                    if (record.TotalBytes is { } all && all > record.Bytes)
                        parts.Add(Ui.Runtime(TimeSpan.FromSeconds((all - record.Bytes) / speed)) + " left");
                }
                return "Downloading · " + string.Join(" · ", parts);
            }
            case DownloadState.Paused:
                return CopyLabel(record) is { } paused ? $"Paused · {paused} · {Percent(record)}" : "Paused · " + Percent(record);
            case DownloadState.Failed:
                return "Failed: " + (record.Error ?? "unknown");
            default:
                return WaitingLabel(record, queue, going) + (record.Error is { Length: > 0 } last ? $" · {last}" : "");
        }
    }

    private static Element Bar(double fraction)
    {
        var track = Box.New().Height(3f).AlignSelf(AlignSelf.Stretch).Background(Halide.Alpha(Halide.Text, 0.15))
            .CornerRadius(1.5f);
        track.AccessibilityHidden = true;
        track.AddChild(Box.New().Height(3f).Width(Dimension.Percent((float)Math.Clamp(fraction * 100, 0, 100)))
            .Background(Halide.Accent).CornerRadius(1.5f));
        return track;
    }

    /// <summary>"12.4 GB of downloads · 38 GB free", or null with nothing to say.</summary>
    private string? StorageLine()
    {
        if (_downloads is not { } queue || _downloadPlatform is null) return null;
        long used = queue.Catalog.BytesOnDisk();
        // The room where new downloads go.
        var free = queue.FreeForNew();
        return free is { } room ? $"{Size(used)} of downloads · {Size(room)} free" : $"{Size(used)} of downloads";
    }

    /// <summary>Settings → Downloads: where the files are and how much room is left.</summary>
    private Element? DownloadsSettingsCard()
    {
        if (_downloads is not { } queue) return null;
        var card = Card("Downloads");
        AddStorageRows(card);
        card.AddChild(SettingRow("Quality", DownloadQualityChip()));
        card.AddChild(Text.New(_settings.Data.DownloadQuality == DownloadQuality.Original
                ? "Downloads start as the file itself. Each download's sheet can choose a smaller copy."
                : "Downloads start as a smaller copy the server makes. Each download's sheet can choose otherwise.")
            .FontSize(11.5f).TextColor(Halide.TextFaint));
        card.AddChild(MobileDataRow());
        if (_mayDownload is { Any: false } && !IsOffline)
            card.AddChild(Text.New("Your account on this server is not allowed to download. A server administrator can allow it under Users → Allow media downloading, or allow smaller copies with video transcoding.")
                .FontSize(11.5f).TextColor(Halide.TextFaint));
        return card;
    }

    // ── Offline ──────────────────────────────────────────────────────────

    /// <summary>
    /// The stored session could not reach its server (§5): with that account's downloads on this
    /// device, Aperture opens on them rather than on the sign-in form. False when it should not: a
    /// refused token, a device that does not download, or nothing downloaded.
    /// </summary>
    private bool TryOpenOffline(ServerAccountData account, ApertureFailure failure)
    {
        if (_downloadPlatform is null) return false;
        if (failure.Kind is not (ApertureFailureKind.Network or ApertureFailureKind.Timeout)) return false;
        if (!Guid.TryParse(account.UserId, out var userId)) return false;
        var server = account.ToServerInfo();
        OpenDownloads(server, userId.ToString("N"));
        if (!_downloads!.Catalog.Snapshot().Any(r => r.State == DownloadState.Done))
        {
            CloseDownloads();
            return false;
        }
        var user = new SignedInUser(userId, account.UserName, "", account.UserImageTag);
        AdoptOffline(new DownloadedLibrary(server, user, _downloads.Catalog, _offlineProgress!));
        return true;
    }

    private void AdoptOffline(DownloadedLibrary library)
    {
        CloseRequestServer();
        _library?.Dispose();
        _library = library;
        _posters.Authorize(null, null);
        _stage = ApertureStage.Browsing;
        _connectFailure = null;
        _dataGeneration++;
        _downloads?.Attach(null);
        ResetHistory(new Route(ApertureView.Downloads));
        StartReconnecting();
    }

    /// <summary>The strip over the offline Downloads page, with Retry.</summary>
    private Element OfflineStrip()
    {
        var strip = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center).FlexShrink(0)
            .Padding(new Thickness(Halide.S2, Halide.S5, Halide.S2, Halide.S5))
            .Background(Halide.Alpha(Halide.StatusWarn, 0.12))
            .BorderColor(Halide.Border).BorderWidth(new Thickness(0, 0, 1, 0))
            .AutomationId("offline-strip");
        strip.AddChild(Ui.Icon(Icons.Offline, 15f, Halide.StatusWarn));
        strip.AddChild(Ui.Line(_reconnecting ? $"Offline · trying {_library?.Server.Host}…" : "Offline · showing your downloads",
            12.5f, Halide.TextDim).FlexGrow(1).FlexShrink(1));
        var retry = Ui.Button(ButtonVariant.Secondary, "Retry", RetryServer, "offline-retry", Icons.Refresh);
        strip.AddChild(retry);
        strip.AccessibleRole(AccessibilityRole.Group).AccessibleName("Offline, showing your downloads");
        return strip;
    }

    /// <summary>While offline the server is tried again once a minute, and on a network change.</summary>
    private void StartReconnecting()
    {
        StopReconnecting();
        _reconnectTimer = new Timer(_ => _app.Post(RetryServer), null,
            TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        if (_downloadPlatform is not null) _downloadPlatform.NetworkChanged += OnNetworkChangedOffline;
    }

    private void StopReconnecting()
    {
        _reconnectTimer?.Dispose();
        _reconnectTimer = null;
        if (_downloadPlatform is not null) _downloadPlatform.NetworkChanged -= OnNetworkChangedOffline;
    }

    private void OnNetworkChangedOffline() => _app.Post(RetryServer);

    /// <summary>Tries the stored session again. When it answers, the whole app comes back.</summary>
    internal void RetryServer()
    {
        if (!IsOffline || _reconnecting) return;
        if (_settings.Data.Active is not { } account || _settings.TokenFor(account.ServerId) is not { } token) return;
        _reconnecting = true;
        RerenderView();
        var device = _settings.Device;
        var server = account.ToServerInfo();
        var offline = _library;
        _ = Task.Run(async () =>
        {
            var result = await ConnectSession(server, token, device).ConfigureAwait(false);
            _app.Post(() =>
            {
                _reconnecting = false;
                if (!ReferenceEquals(_library, offline))
                {
                    if (result.Ok) result.Value.Dispose();
                    return;
                }
                if (result.Ok)
                {
                    StopReconnecting();
                    Adopt(result.Value, remember: false);
                    Flash($"Back online with {server.Name}", ToastSeverity.Success);
                }
                else if (result.Failure!.Kind is not (ApertureFailureKind.Network or ApertureFailureKind.Timeout))
                {
                    // The server answered and refused the token: the form, as at any start.
                    StopReconnecting();
                    SignOut(keepAccount: true);
                    _connectFailure = result.Failure;
                    _connectServer = server;
                }
                RerenderView();
            });
        });
    }

    // ── Mobile data ──────────────────────────────────────────────────────

    /// <summary>Settings → Downloads → Download on mobile data (§4): off, a metered network holds the
    /// queue, and a waiting download's menu still lets that one through.</summary>
    private Element MobileDataRow()
    {
        bool on = _settings.Data.DownloadOnMobileData;
        const string Label = "Download on mobile data";
        var row = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center).Cursor(CursorType.Pointer);
        var toggle = ToggleSwitch.New(on).FlexShrink(0).OnToggled(SetDownloadOnMobileData);
        // The switch handles its own click and stops it there, or a click on it would toggle twice.
        toggle.On<ClickEvent>(e => e.StopPropagation = true);
        toggle.AutomationId = "settings-mobile-data";
        toggle.AccessibleName = Label;
        row.AddChild(toggle);
        var words = Flex.Column(gap: 2).FlexShrink(1).MinWidth(Dimension.Px(0));
        words.AddChild(Ui.Line(Label, 12.5f, Halide.Text));
        words.AddChild(Text.New(on
                ? "Downloads use mobile data and a phone's hotspot as they would Wi-Fi."
                : "On mobile data or a phone's hotspot, downloads wait for Wi-Fi.")
            .FontSize(11.5f).TextColor(Halide.TextFaint));
        row.AddChild(words);
        // The words press the switch; the keyboard has the switch itself.
        row.On<ClickEvent>(_ => SetDownloadOnMobileData(!_settings.Data.DownloadOnMobileData));
        return row;
    }

    internal void SetDownloadOnMobileData(bool on)
    {
        if (_settings.Data.DownloadOnMobileData == on) return;
        _settings.Data.DownloadOnMobileData = on;
        _settings.Save();
        if (_downloads is { } queue) queue.AllowMetered = on;
        RerenderView();
    }

    // ── Android: the window goes, the downloads stay ─────────────────────

    private bool _keepDownloads;
    private DownloadHandoff? _handoff;

    /// <summary>
    /// <see cref="Dispose"/>, except that a queue with anything waiting or running is handed over
    /// with the session it downloads with (§4: swiping Aperture away from the recent apps keeps the
    /// downloads running, as Android's download service holds the process). Null when there was
    /// nothing to keep. The caller disposes the handover once its queue is idle.
    /// </summary>
    public DownloadHandoff? DisposeKeepingDownloads()
    {
        _keepDownloads = true;
        Dispose();
        var kept = _handoff;
        _handoff = null;
        return kept;
    }

    /// <summary>Takes the queue and its session out of the app, so that disposing the app ends neither.</summary>
    private DownloadHandoff? HandOffDownloads()
    {
        if (_downloads is not { HasWork: true } queue || IsOffline || _library is not { } library) return null;
        StopReconnecting();
        queue.Changed -= OnDownloadsChanged;
        _downloads = null;
        _offlineProgress = null;
        _progressSync = null;
        _downloadsAccount = null;
        _mayDownload = null;
        _library = null;
        return new DownloadHandoff(queue, library);
    }

    /// <summary>Opens the Downloads page (Android's download notification). Not over a film, and not
    /// where there are no downloads.</summary>
    public void ShowDownloads()
    {
        if (_downloads is null || _stage != ApertureStage.Browsing || _playingItem is not null) return;
        Navigate(new Route(ApertureView.Downloads));
    }

    /// <summary><see cref="ShowDownloads"/> from any thread (the notification's tap comes on
    /// Android's): on this app's UI thread, or nowhere once its application has ended.</summary>
    public void PostShowDownloads() => _app.Post(ShowDownloads);

    // ── Quitting with a download running (the desktop) ──────────────────

    /// <summary>Closing Aperture while a download runs asks first (§4): it continues when Aperture next opens.</summary>
    private void OnCloseRequested(WindowCloseRequest request)
    {
        if (_quitAnyway || _downloads is not { IsDownloading: true } queue) return;
        request.Cancel();
        int going = queue.Catalog.Snapshot().Count(r => r.State is DownloadState.Running or DownloadState.Queued);
        string message = going <= 1
            ? "1 download is running. It continues when Aperture next opens."
            : $"{going} downloads are waiting or running. They continue when Aperture next opens.";
        _ = Dialog.Confirm(_window, "Quit Aperture?", message, "Quit", "Keep downloading")
            .ContinueWith(answer =>
            {
                if (answer.Status != TaskStatus.RanToCompletion || !answer.Result) return;
                _app.Post(() =>
                {
                    _quitAnyway = true;
                    _window.Close();
                });
            }, TaskScheduler.Default);
    }
}
