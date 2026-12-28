using System.Net;
using System.Net.Http.Headers;

namespace Aperture.Core.Downloads;

/// <summary>
/// Fetches downloads one at a time, in queue order, from the signed-in server
/// (docs/design/OFFLINE-DOWNLOADS.md §4). Plain .NET: the desktop app and the Android app run the
/// same queue, and the headless tests run it against a fake server.
///
/// <list type="bullet">
/// <item><b>Resume:</b> a broken download continues from the bytes on disk with <c>Range</c>, and
/// <c>If-Range</c> on what the server called the file, so a file replaced on the server starts
/// again rather than being spliced onto the old one's bytes.</item>
/// <item><b>Retries:</b> a failure is tried again after <see cref="RetryDelays"/>, then waits for the
/// network to change (<see cref="IDownloadPlatform.NetworkChanged"/>) or for Retry.</item>
/// <item><b>Waits:</b> no server, a metered network, too little room, or a refused session hold the
/// queue (<see cref="Wait"/>) without failing what is in it.</item>
/// </list>
///
/// <para>Thread-safe. The worker runs on the thread pool; <see cref="Changed"/> is raised there, and
/// a UI marshals it to its own thread.</para>
/// </summary>
public sealed partial class DownloadQueue : IDisposable
{
    private readonly object _gate = new();
    private readonly IDownloadPlatform _platform;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<string> _cancelled = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _attempts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _exhausted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _notBefore = new(StringComparer.Ordinal);
    private TaskCompletionSource _wake = NewWake();
    private IMediaLibrary? _source;
    private CancellationTokenSource? _current;
    private string? _runningId;
    private DownloadWait _wait;
    private bool _allowMetered;
    private double _speed;
    private long _lastTold;
    private long _lastShown;
    private Task? _worker;
    private bool _disposed;

    /// <param name="handler">The HTTP stack; the tests hand in a fake server. The queue owns it.</param>
    public DownloadQueue(DownloadCatalog catalog, IDownloadPlatform platform, HttpMessageHandler? handler = null)
    {
        Catalog = catalog;
        _platform = platform;
        // No overall timeout: a film takes as long as it takes. A stall is caught by the deadlines on
        // the answer and on each read instead (StallTimeout).
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _platform.NetworkChanged += OnNetworkChanged;
        Catalog.Changed += OnCatalogChanged;
    }

    public DownloadCatalog Catalog { get; }

    /// <summary>The pauses between tries after a failure: 5 s, 30 s and 2 minutes; then the queue
    /// waits for the network to change.</summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; set; } =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    /// <summary>A read that brings nothing for this long counts as a dropped connection, and so does a
    /// server that has not answered a file's request by then.</summary>
    public TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Room a download needs beyond its own size before it starts.</summary>
    public long SpareBytes { get; set; } = 500L * 1024 * 1024;

    /// <summary>Room below which a running download pauses the queue.</summary>
    public long FloorBytes { get; set; } = 1024L * 1024 * 1024;

    /// <summary>The storage new downloads go under (§3): a memory card, a folder chosen on the desktop;
    /// null for the account's own folder. Existing downloads stay where they are.</summary>
    public string? NewRoot { get; set; }

    /// <summary>The free bytes where new downloads go.</summary>
    public long? FreeForNew() => _platform.FreeBytes(Catalog.FolderUnder(NewRoot));

    /// <summary>How often a queue held for Wi-Fi looks at the network again. Windows does not say when
    /// a connection is set to metered or back, so the queue asks rather than waits to be told.</summary>
    public TimeSpan MeteredRecheck { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Downloads may use a metered network (Settings → Downloads → Download on mobile data).
    /// Turned off while a download runs on one, the download stops and waits for Wi-Fi.</summary>
    public bool AllowMetered
    {
        get { lock (_gate) return _allowMetered; }
        set
        {
            lock (_gate) _allowMetered = value;
            StopIfMetered();
            Kick();
        }
    }

    /// <summary>
    /// Holds the whole queue: a running download stops where it is, and nothing starts until this is
    /// false again. Android sets it when its daily allowance for a background transfer runs out, and
    /// clears it when Aperture is next opened (docs/design/OFFLINE-DOWNLOADS.md §4).
    /// </summary>
    public bool Suspended
    {
        get { lock (_gate) return _suspended; }
        set
        {
            lock (_gate)
            {
                if (_suspended == value) return;
                _suspended = value;
                if (value) CancelCurrent();
            }
            Kick();
        }
    }
    private bool _suspended;

    /// <summary>Whether anything waits to download or is downloading: what keeps Android's download
    /// service, and so the process, alive.</summary>
    public bool HasWork => Catalog.Snapshot().Any(r => r.State is DownloadState.Queued or DownloadState.Running);

    /// <summary>Raised, on any thread, when anything a page shows changed: a state, the wait, or
    /// progress (at most four times a second).</summary>
    public event Action? Changed;

    /// <summary>Why nothing moves although something waits; <see cref="DownloadWait.None"/> otherwise.</summary>
    public DownloadWait Wait
    {
        get { lock (_gate) return _wait; }
    }

    /// <summary>The item whose bytes are moving, or null.</summary>
    public string? RunningId
    {
        get { lock (_gate) return _runningId; }
    }

    public bool IsDownloading => RunningId is not null;

    /// <summary>The running download's speed in bytes a second, smoothed; 0 when nothing runs.</summary>
    public double Speed
    {
        get { lock (_gate) return _runningId is null ? 0 : _speed; }
    }

    /// <summary>The server to download from, or null offline. A new session also clears a wait for
    /// sign-in.</summary>
    public void Attach(IMediaLibrary? source)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_source, source)) return;
            _source = source;
            if (_wait == DownloadWait.SignIn) _wait = DownloadWait.None;
            _attempts.Clear();
            _exhausted.Clear();
            _notBefore.Clear();
            // The running download belongs to the session that started it.
            CancelCurrent();
        }
        Start();
        Kick();
    }

    /// <summary>Puts an item at the end of the queue. False when it is already in it.</summary>
    /// <param name="full">The item is the full one (an item page's): the queue need not ask the server
    /// for its overview and chapters.</param>
    /// <param name="request">The original, or a smaller copy with its audio track (§2); the original
    /// when not given.</param>
    public bool Enqueue(MediaItem item, bool full = false, bool allowMetered = false, DownloadRequest? request = null)
    {
        if (!item.IsPlayable) return false;
        request ??= DownloadRequest.Original;
        bool added = Catalog.Add(new DownloadRecord
        {
            Item = DownloadedItem.From(item),
            Detailed = full,
            State = DownloadState.Queued,
            AddedAt = DateTimeOffset.UtcNow,
            AllowMetered = allowMetered,
            Quality = request.Quality,
            AudioStreamIndex = request.Quality == DownloadQuality.Original ? null : request.AudioStreamIndex,
            BurnSubtitleIndex = request.Quality == DownloadQuality.Original ? null : request.BurnSubtitleIndex,
            AudioLanguage = request.Quality == DownloadQuality.Original || request.AudioStreamIndex is not null
                ? null : request.AudioLanguage,
            Root = NewRoot is { Length: > 0 } root
                   && !string.Equals(Catalog.FolderUnder(root), Catalog.Folder, StringComparison.OrdinalIgnoreCase)
                ? root : null,
            TotalBytes = DownloadQualities.Estimate(request.Quality, item.RunTime),
        });
        if (added)
        {
            lock (_gate) _cancelled.Remove(item.Id);
            Start();
            Kick();
        }
        return added;
    }

    /// <summary>Stops a waiting or running download and keeps what it has.</summary>
    public void Pause(string itemId)
    {
        Catalog.Update(itemId, r => { if (r.State is DownloadState.Queued or DownloadState.Running) r.State = DownloadState.Paused; });
        lock (_gate) if (_runningId == itemId) CancelCurrent();
        Kick();
    }

    /// <summary>Puts a paused or failed download back in the queue, where it was.</summary>
    public void Resume(string itemId)
    {
        Catalog.Update(itemId, r =>
        {
            if (r.State is DownloadState.Paused or DownloadState.Failed) { r.State = DownloadState.Queued; r.Error = null; }
        });
        lock (_gate)
        {
            _attempts.Remove(itemId);
            _exhausted.Remove(itemId);
            _notBefore.Remove(itemId);
            if (_wait is DownloadWait.NoSpace or DownloadWait.Network) _wait = DownloadWait.None;
        }
        Kick();
    }

    /// <summary>Tries a failed or stuck download again now.</summary>
    public void Retry(string itemId) => Resume(itemId);

    /// <summary>Lets one waiting download use mobile data although the setting says no.</summary>
    public void AllowMeteredFor(string itemId)
    {
        Catalog.Update(itemId, r => r.AllowMetered = true);
        Kick();
    }

    /// <summary>Takes a download out of the queue, or a finished one off the device, with its files.</summary>
    public void Remove(string itemId)
    {
        bool running;
        lock (_gate)
        {
            running = _runningId == itemId;
            if (running)
            {
                // The worker lets go of the file first, then removes it (DownloadAsync's finally).
                _cancelled.Add(itemId);
                CancelCurrent();
            }
            _attempts.Remove(itemId);
            _exhausted.Remove(itemId);
            _notBefore.Remove(itemId);
            // Room was freed: a queue held for space looks again.
            if (_wait == DownloadWait.NoSpace) _wait = DownloadWait.None;
        }
        if (!running) Catalog.Remove(itemId);
        Kick();
    }

    /// <summary>Stops the running download. Called under the lock; the worker's own code then runs on
    /// a pool thread, never inline in the caller (a page's thread) while the lock is held.</summary>
    private void CancelCurrent()
    {
        if (_current is { IsCancellationRequested: false } current) _ = current.CancelAsync();
    }

    /// <summary>Wakes the worker to look at the queue again.</summary>
    public void Kick()
    {
        TaskCompletionSource wake;
        lock (_gate) { wake = _wake; _wake = NewWake(); }
        wake.TrySetResult();
    }

    /// <summary>Starts the worker if anything waits for it.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _worker is { IsCompleted: false }) return;
            _worker = Task.Run(RunAsync);
        }
    }

    /// <summary>The queue in a line, for a notification.</summary>
    public DownloadQueueStatus Status()
    {
        var records = Catalog.Snapshot();
        string? running;
        DownloadWait wait;
        bool suspended;
        lock (_gate) { running = _runningId; wait = _wait; suspended = _suspended; }
        if (suspended)
        {
            // Said at once, before the worker has stopped what ran and looked again: a word "between
            // two downloads" meanwhile would have Android start its download service again from the
            // background, which it refuses.
            int held = records.Count(r => r.State is DownloadState.Queued or DownloadState.Running);
            return new DownloadQueueStatus(null, null, held, held > 0 ? DownloadWait.Suspended : DownloadWait.None);
        }
        var current = running is null ? null : records.FirstOrDefault(r => r.ItemId == running);
        int waiting = records.Count(r => r.State == DownloadState.Queued);
        double? fraction = current?.Progress;
        return new DownloadQueueStatus(current?.Item, fraction, waiting, wait);
    }

    // ── The worker ───────────────────────────────────────────────────────

    private static TaskCompletionSource NewWake() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            Task wake;
            lock (_gate) wake = _wake.Task;
            var (next, wait, until) = PickNext();
            SetWait(next is null ? wait : DownloadWait.None);
            if (next is null)
            {
                // Held for Wi-Fi: look again in a while, as the network may turn unmetered unsaid.
                if (wait == DownloadWait.Metered && until is null) until = DateTimeOffset.UtcNow + MeteredRecheck;
                // Nothing to do: sleep until a kick, or until the earliest retry is due. (Infinite is
                // -1 ms, so only a due time may be clamped, or an idle worker would spin.)
                var sleep = Timeout.InfiniteTimeSpan;
                if (until is { } at) sleep = at - DateTimeOffset.UtcNow < TimeSpan.Zero ? TimeSpan.Zero : at - DateTimeOffset.UtcNow;
                try { await Task.WhenAny(wake, Task.Delay(sleep, _stop.Token)).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                continue;
            }
            try { await DownloadAsync(next).ConfigureAwait(false); }
            catch (Exception) when (!_stop.IsCancellationRequested)
            {
                // Nothing a download does may stop the queue; the record says what went wrong.
            }
        }
    }

    /// <summary>The next download to run, or why none can, and when the earliest retry is due.</summary>
    private (DownloadRecord? Next, DownloadWait Wait, DateTimeOffset? Until) PickNext()
    {
        var records = Catalog.Snapshot();
        // Asked outside the lock: on Windows it is a COM call.
        bool meteredNetwork = records.Any(r => r.State == DownloadState.Queued) && _platform.IsMetered;
        lock (_gate)
        {
            var queued = records.Where(r => r.State == DownloadState.Queued && !_cancelled.Contains(r.ItemId)).ToList();
            if (queued.Count == 0) return (null, DownloadWait.None, null);
            if (_suspended) return (null, DownloadWait.Suspended, null);
            if (_wait == DownloadWait.SignIn) return (null, DownloadWait.SignIn, null);
            if (_source is null) return (null, DownloadWait.Network, null);
            if (_wait == DownloadWait.NoSpace) return (null, DownloadWait.NoSpace, null);

            bool metered = meteredNetwork && !_allowMetered;
            var now = DateTimeOffset.UtcNow;
            DateTimeOffset? soonest = null;
            bool heldByMeter = false;
            foreach (var record in queued)
            {
                if (metered && !record.AllowMetered) { heldByMeter = true; continue; }
                if (_exhausted.Contains(record.ItemId)) continue;
                if (_notBefore.TryGetValue(record.ItemId, out var at) && at > now)
                {
                    if (soonest is null || at < soonest) soonest = at;
                    continue;
                }
                return (record, DownloadWait.None, null);
            }
            if (soonest is not null) return (null, DownloadWait.None, soonest);
            return (null, heldByMeter ? DownloadWait.Metered : DownloadWait.Network, null);
        }
    }

    private void SetWait(DownloadWait wait)
    {
        bool changed;
        lock (_gate)
        {
            // A refused session and a full disk hold until something clears them (Attach, Resume).
            if (_wait is DownloadWait.SignIn or DownloadWait.NoSpace && wait == DownloadWait.None
                && Catalog.Snapshot().Any(r => r.State == DownloadState.Queued)) return;
            changed = _wait != wait;
            _wait = wait;
        }
        if (changed) Tell(force: true);
    }

    private async Task DownloadAsync(DownloadRecord record)
    {
        var id = record.ItemId;
        IMediaLibrary source;
        CancellationTokenSource current;
        lock (_gate)
        {
            if (_source is null) return;
            source = _source;
            _current = current = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _runningId = id;
            _speed = 0;
        }
        Catalog.Update(id, r => { r.State = DownloadState.Running; r.Error = null; });
        var ct = current.Token;
        try
        {
            using var awake = _platform.KeepAwake();
            await FetchAsync(source, id, ct).ConfigureAwait(false);
            lock (_gate) { _attempts.Remove(id); _notBefore.Remove(id); }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Paused, removed, a new session, or the app closing: whoever cancelled set the state,
            // except a closing app and a new session, which leave it to run again.
            Catalog.Update(id, r => { if (r.State == DownloadState.Running) r.State = DownloadState.Queued; });
        }
        catch (DownloadFailure failure)
        {
            Handle(id, failure);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            if (IsDiskFull(ex)) Handle(id, new DownloadFailure(DownloadWait.NoSpace, "Not enough space"));
            else Handle(id, new DownloadFailure(DownloadWait.Network, "The connection dropped"));
        }
        finally
        {
            bool remove;
            lock (_gate)
            {
                _runningId = null;
                _current = null;
                remove = _cancelled.Remove(id);
            }
            current.Dispose();
            if (remove) Catalog.Remove(id);
            Tell(force: true);
        }
    }

    /// <summary>What a failure does to the download and the queue.</summary>
    private void Handle(string id, DownloadFailure failure)
    {
        switch (failure.Wait)
        {
            case DownloadWait.SignIn:
                Catalog.Update(id, r => r.State = DownloadState.Queued);
                lock (_gate) _wait = DownloadWait.SignIn;
                break;
            case DownloadWait.NoSpace:
                Catalog.Update(id, r => r.State = DownloadState.Queued);
                lock (_gate) _wait = DownloadWait.NoSpace;
                break;
            case DownloadWait.Network:
                Catalog.Update(id, r => { r.State = DownloadState.Queued; r.Error = failure.Message; });
                lock (_gate)
                {
                    int tries = _attempts.GetValueOrDefault(id);
                    _attempts[id] = tries + 1;
                    if (tries < RetryDelays.Count) _notBefore[id] = DateTimeOffset.UtcNow + RetryDelays[tries];
                    else _exhausted.Add(id);
                }
                break;
            default:
                // Nothing to wait for: the server said no, or the file is gone.
                Catalog.Update(id, r => { r.State = DownloadState.Failed; r.Error = failure.Message; });
                break;
        }
    }

    private async Task FetchAsync(IMediaLibrary source, string id, CancellationToken ct)
    {
        var record = Catalog.Find(id) ?? throw new OperationCanceledException(ct);
        // A memory card taken out, a drive unplugged: not a network to wait for. Retry finds it back.
        if (record.Root is { Length: > 0 } root && !Directory.Exists(root))
            throw new DownloadFailure(DownloadWait.None, "The storage it goes to is not there");
        if (record.Quality != DownloadQuality.Original)
        {
            await FetchCopyAsync(source, id, record, ct).ConfigureAwait(false);
            return;
        }

        var offerResult = await source.GetDownloadAsync(id, ct).ConfigureAwait(false);
        if (!offerResult.Ok) throw DownloadFailure.From(offerResult.Failure!, source.Server.Host);
        var offer = offerResult.Value;

        await DetailAsync(source, record, ct).ConfigureAwait(false);

        var fileName = record.FileName ?? "video." + Extension(offer.Container, offer.Url);
        Catalog.Update(id, r => { r.FileName = fileName; r.MediaSourceId = offer.MediaSourceId; r.TotalBytes ??= offer.Size; });

        Directory.CreateDirectory(Catalog.ItemFolder(id));
        var part = Catalog.PathOf(id, fileName + ".part");
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;

        long? total = offer.Size ?? record.TotalBytes;
        if (total is { } size)
        {
            long needed = Math.Max(0, size - have) + SpareBytes;
            if (_platform.FreeBytes(Catalog.ItemFolder(id)) is { } free && free < needed)
                throw new DownloadFailure(DownloadWait.NoSpace, "Not enough space");
        }

        await SavePicturesAsync(source, id, offer.Authorization, ct).ConfigureAwait(false);
        await SaveSubtitlesAsync(id, offer.Subtitles, offer.Authorization, ct).ConfigureAwait(false);
        await FetchFileAsync(id, offer, part, have, ct).ConfigureAwait(false);

        var final = Catalog.PathOf(id, fileName);
        File.Move(part, final, overwrite: true);
        long length = new FileInfo(final).Length;
        Catalog.Update(id, r =>
        {
            r.State = DownloadState.Done;
            r.Bytes = length;
            r.TotalBytes = length;
            r.CompletedAt = DateTimeOffset.UtcNow;
            r.Error = null;
        });
    }

    /// <summary>The item in full (overview, chapters), once: a card's item is the lean one.</summary>
    private async Task DetailAsync(IMediaLibrary source, DownloadRecord record, CancellationToken ct)
    {
        if (record.Detailed) return;
        var full = await source.GetItemAsync(record.ItemId, ct).ConfigureAwait(false);
        if (!full.Ok) return;
        var item = DownloadedItem.From(full.Value);
        var segments = await source.GetSegmentsAsync(record.ItemId, ct).ConfigureAwait(false);
        if (segments.Ok)
            item.Segments = [.. segments.Value.Select(s => new DownloadedSegment { Kind = s.Kind, StartTicks = s.Start.Ticks, EndTicks = s.End.Ticks })];
        Catalog.Update(record.ItemId, r => { r.Item = item; r.Detailed = true; }, save: false);
    }

    /// <summary>The poster (an episode's still) and the backdrop, for the pages offline. Best
    /// effort: a picture the server does not have leaves the placeholder.</summary>
    private async Task SavePicturesAsync(IMediaLibrary source, string id, string? authorization, CancellationToken ct)
    {
        var record = Catalog.Find(id);
        if (record is null) return;
        var item = record.Item;
        if (!record.HasPoster && item.PrimaryImageTag is { Length: > 0 } primary
            && source.ImageUrl(item.Id, ImageKind.Primary, primary, maxWidth: item.Kind == MediaKind.Episode ? 960 : 600) is { } posterUrl
            && await SavePictureAsync(posterUrl, Catalog.PathOf(id, "poster.jpg"), authorization, ct).ConfigureAwait(false))
            Catalog.Update(id, r => r.HasPoster = true, save: false);

        var backdropUrl = item.BackdropImageTag is { Length: > 0 } own
            ? source.ImageUrl(item.Id, ImageKind.Backdrop, own, maxWidth: 1920)
            : item.BackdropItemId is { Length: > 0 } parent
                ? source.ImageUrl(parent, ImageKind.Backdrop, null, maxWidth: 1920)
                : null;
        if (!record.HasBackdrop && backdropUrl is not null
            && await SavePictureAsync(backdropUrl, Catalog.PathOf(id, "backdrop.jpg"), authorization, ct).ConfigureAwait(false))
            Catalog.Update(id, r => r.HasBackdrop = true, save: false);
    }

    /// <summary>
    /// The server's subtitle files (§2), saved beside the video in <c>subs/</c>, before it: they are
    /// small, and the download is not whole without them. One saved already is not fetched again. A
    /// connection that fails is retried as the video's would be; one the server will not send is
    /// left out, and the film plays without it.
    /// </summary>
    private async Task SaveSubtitlesAsync(string id, IReadOnlyList<SubtitleOffer>? subtitles, string? authorization,
        CancellationToken ct)
    {
        if (subtitles is not { Count: > 0 } offers) return;
        foreach (var subtitle in offers)
        {
            if (Catalog.Find(id)?.Subtitles.Any(s => s.Index == subtitle.Index) != false) continue;
            string file = $"subs/{subtitle.Index}.{LanguageTag(subtitle.Language)}.{subtitle.Format}";
            byte[] bytes;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, subtitle.Url);
                if (authorization is { Length: > 0 } auth) request.Headers.TryAddWithoutValidation("Authorization", auth);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                using var response = await _http.SendAsync(request, deadline.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                    throw new DownloadFailure(DownloadWait.SignIn, "Sign in to continue downloads");
                if (!response.IsSuccessStatusCode) continue;
                bytes = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                throw new DownloadFailure(DownloadWait.Network, "The connection dropped");
            }
            var path = Catalog.PathOf(id, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
            var saved = new SavedSubtitle { Index = subtitle.Index, File = file, Title = subtitle.Title, Language = subtitle.Language };
            // A new list: a snapshot handed out shares the old one.
            Catalog.Update(id, r => r.Subtitles = [.. r.Subtitles.Where(s => s.Index != subtitle.Index), saved], save: false);
        }
    }

    /// <summary>A language tag fit for a file name: letters, digits and dashes, else <c>und</c>.</summary>
    private static string LanguageTag(string? language)
    {
        var tag = new string((language ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(16).ToArray());
        return tag.Length > 0 ? tag : "und";
    }

    private async Task<bool> SavePictureAsync(Uri url, string path, string? authorization, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (authorization is { Length: > 0 }) request.Headers.TryAddWithoutValidation("Authorization", authorization);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await _http.SendAsync(request, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return false;
            var bytes = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
            if (bytes.Length == 0) return false;
            await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
                                   || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return false;
        }
    }

    /// <summary>The video's bytes into <paramref name="part"/>, continuing from <paramref name="have"/>.</summary>
    private async Task FetchFileAsync(string id, DownloadOffer offer, string part, long have, CancellationToken ct)
    {
        var record = Catalog.Find(id) ?? throw new OperationCanceledException(ct);
        // Bytes with nothing to check them against are not continued: a file replaced on the server
        // would be spliced onto them.
        if (have > 0 && record.Validator is null) have = 0;

        using var request = new HttpRequestMessage(HttpMethod.Get, offer.Url);
        if (offer.Authorization is { Length: > 0 } auth) request.Headers.TryAddWithoutValidation("Authorization", auth);
        if (have > 0)
        {
            request.Headers.Range = new RangeHeaderValue(have, null);
            request.Headers.TryAddWithoutValidation("If-Range", record.Validator);
        }

        // The client has no timeout of its own (a film takes as long as it takes), so a server that never
        // answers would hold the queue at 0 % until the app closed: the answer gets the stall's deadline,
        // and one that does not come is a dropped connection, tried again. Only the answer: the body has
        // the stall's deadline on each read.
        HttpResponseMessage answer;
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            deadline.CancelAfter(StallTimeout);
            try
            {
                answer = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new DownloadFailure(DownloadWait.Network, "The server did not answer");
            }
        }
        using var response = answer;
        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                throw new DownloadFailure(DownloadWait.SignIn, "Sign in to continue downloads");
            case HttpStatusCode.Forbidden:
                throw new DownloadFailure(DownloadWait.None, "Your account may not download from this server");
            case HttpStatusCode.NotFound:
                throw new DownloadFailure(DownloadWait.None, "It is no longer on the server");
            case HttpStatusCode.RequestedRangeNotSatisfiable:
                // Asked from past the end: the file on disk is whole if it is as long as the server's.
                if (record.TotalBytes is { } whole && have >= whole) return;
                File.Delete(part);
                throw new DownloadFailure(DownloadWait.Network, "The server's file changed; starting again");
        }
        if ((int)response.StatusCode >= 500)
            throw new DownloadFailure(DownloadWait.Network, $"The server had a problem ({(int)response.StatusCode})");
        if (!response.IsSuccessStatusCode)
            throw new DownloadFailure(DownloadWait.None, $"The server refused the download ({(int)response.StatusCode})");

        long start = 0;
        long? total;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.From != have)
            {
                // Not the bytes asked for: start again on the next try, from nothing.
                File.Delete(part);
                throw new DownloadFailure(DownloadWait.Network, "The server sent the wrong part; starting again");
            }
            start = have;
            total = range.Length ?? (response.Content.Headers.ContentLength is { } rest ? have + rest : record.TotalBytes);
        }
        else
        {
            // A whole file: the server ignored the range, or the file changed (If-Range).
            total = response.Content.Headers.ContentLength ?? offer.Size;
            var validator = response.Headers.ETag?.ToString()
                            ?? response.Content.Headers.LastModified?.ToString("R");
            Catalog.Update(id, r => { r.Validator = validator; r.Bytes = 0; }, save: true);
        }
        Catalog.Update(id, r => { r.TotalBytes = total; r.Bytes = start; }, save: false);

        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var file = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read,
            bufferSize: 1, useAsync: true);
        file.SetLength(start);
        file.Position = start;

        var buffer = new byte[256 * 1024];
        long written = start;
        long sinceSpaceCheck = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long lastSave = 0, windowStart = 0, windowBytes = 0;
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            int read;
            try { read = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new DownloadFailure(DownloadWait.Network, "The connection stalled");
            }
            if (read == 0) break;
            await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;
            sinceSpaceCheck += read;
            windowBytes += read;

            long now = clock.ElapsedMilliseconds;
            if (now - windowStart >= 1000)
            {
                CountSpeed(windowBytes, now - windowStart);
                windowStart = now;
                windowBytes = 0;
            }

            if (sinceSpaceCheck >= 64L * 1024 * 1024)
            {
                sinceSpaceCheck = 0;
                if (_platform.FreeBytes(Catalog.ItemFolder(id)) is { } free && free < FloorBytes)
                    throw new DownloadFailure(DownloadWait.NoSpace, "Not enough space");
            }

            bool save = now - lastSave >= 5000;
            if (save)
            {
                lastSave = now;
                await file.FlushAsync(ct).ConfigureAwait(false);
            }
            long at = written;
            Catalog.Update(id, r => r.Bytes = at, save: save);
        }
        await file.FlushAsync(ct).ConfigureAwait(false);

        if (total is { } expected && written != expected)
            throw new DownloadFailure(DownloadWait.Network, "The download ended early");
    }

    private static string Extension(string? container, Uri url)
    {
        // The server's container names a family ("mkv", "mov,mp4,m4a,..."): the first is the file's.
        var first = container?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (first is { Length: > 0 and <= 5 } && first.All(char.IsAsciiLetterOrDigit)) return first.ToLowerInvariant();
        var ext = Path.GetExtension(url.AbsolutePath).TrimStart('.');
        return ext is { Length: > 0 and <= 5 } && ext.All(char.IsAsciiLetterOrDigit) ? ext.ToLowerInvariant() : "bin";
    }

    private static bool IsDiskFull(Exception ex) =>
        ex is IOException io && (io.HResult == unchecked((int)0x80070070) || io.HResult == unchecked((int)0x80070027)
                                 || io.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase));

    // ── Telling ──────────────────────────────────────────────────────────

    private void OnCatalogChanged() => Tell(force: false);

    /// <summary>Tells the pages (at most four times a second) and the notification (twice). A change
    /// that comes too soon is told once the time is up, so the last one always arrives: a download
    /// that stops moving (held, paused by the network) still shows where it stopped.</summary>
    private void Tell(bool force)
    {
        long now = Environment.TickCount64;
        bool tellPages, show, trail = false;
        lock (_gate)
        {
            // A closed queue has said its last (Dispose): nothing is shown for it after that.
            if (_disposed) return;
            tellPages = force || now - _lastTold >= 250;
            show = force || now - _lastShown >= 500;
            if (tellPages) _lastTold = now;
            if (show) _lastShown = now;
            if ((!tellPages || !show) && !_trailing && !_disposed)
            {
                _trailing = true;
                trail = true;
            }
        }
        if (tellPages) Changed?.Invoke();
        if (show && _platform.ShowsProgress) _platform.ShowProgress(Status());
        if (trail)
            _ = Task.Delay(500).ContinueWith(_ =>
            {
                lock (_gate) _trailing = false;
                if (!_disposed) Tell(force: true);
            }, TaskScheduler.Default);
    }
    private bool _trailing;

    private void OnNetworkChanged()
    {
        lock (_gate)
        {
            _exhausted.Clear();
            _notBefore.Clear();
            _attempts.Clear();
            if (_wait == DownloadWait.Network) _wait = DownloadWait.None;
        }
        StopIfMetered();
        Kick();
    }

    /// <summary>Stops the running download when the network has turned metered and it may not use
    /// one: Wi-Fi gone and mobile data taking over, or the setting turned off. It waits for Wi-Fi with
    /// what it has.</summary>
    private void StopIfMetered()
    {
        string? running;
        bool allowed;
        lock (_gate) { running = _runningId; allowed = _allowMetered; }
        if (running is null || allowed || Catalog.Find(running) is not { AllowMetered: false }) return;
        // Asked outside the lock: on Windows it is a COM call.
        if (!_platform.IsMetered) return;
        lock (_gate) if (_runningId == running && !_allowMetered) CancelCurrent();
    }

    public void Dispose()
    {
        Task? worker;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            worker = _worker;
        }
        _platform.NetworkChanged -= OnNetworkChanged;
        Catalog.Changed -= OnCatalogChanged;
        _stop.Cancel();
        Kick();
        // The partial file is kept for next time; the worker only has to let go of it.
        bool stopped = true;
        try { stopped = worker?.Wait(TimeSpan.FromSeconds(3)) ?? true; } catch (AggregateException) { }
        Catalog.Save();
        // Nothing of this queue's is under way any more: Android's notification goes, and its service
        // stops (an account signed out mid-download, the window closed with nothing waiting).
        _platform.ShowProgress(DownloadQueueStatus.Idle);
        // A worker still on its way out keeps the client and the token it uses; the GC takes them.
        if (!stopped) return;
        _http.Dispose();
        _stop.Dispose();
    }

    /// <summary>A download that cannot go on: what the queue waits for, or <see cref="DownloadWait.None"/>
    /// for a failure that waits for nothing.</summary>
    private sealed class DownloadFailure(DownloadWait wait, string message) : Exception(message)
    {
        public DownloadWait Wait { get; } = wait;

        public static DownloadFailure From(ApertureFailure failure, string host) => failure.Kind switch
        {
            ApertureFailureKind.Unauthorized => new(DownloadWait.SignIn, "Sign in to continue downloads"),
            ApertureFailureKind.Network or ApertureFailureKind.Timeout or ApertureFailureKind.Server
                => new(DownloadWait.Network, failure.UserMessage(host)),
            ApertureFailureKind.Forbidden => new(DownloadWait.None, "Your account may not download from this server"),
            _ => new(DownloadWait.None, failure.UserMessage(host, "It")),
        };
    }
}
