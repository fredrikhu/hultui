using HultUI.Core.Storage;

namespace Aperture.Core.Downloads;

/// <summary>
/// Watch progress made offline (docs/design/OFFLINE-DOWNLOADS.md §6): where the viewer stopped in a
/// downloaded item, whether it counts as watched, and when, kept in <c>progress.json</c> beside the
/// downloads until the server has it. Recorded as online playback reports it: every ten seconds, on
/// pause and on stop.
/// </summary>
public sealed class ProgressStore
{
    /// <summary>Past this share of the runtime an item counts as watched: Jellyfin's own default
    /// (<c>MaxResumePct</c>).</summary>
    public const double WatchedShare = 0.90;

    private readonly object _gate = new();
    private readonly JsonFile<ProgressData> _file;
    private readonly Dictionary<string, ProgressEntry> _entries;
    private readonly TimeProvider _time;

    public ProgressStore(string folder, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _file = new JsonFile<ProgressData>(folder, "progress.json", DownloadJsonContext.Default.ProgressData);
        _entries = (_file.Load()?.Entries ?? [])
            .Where(e => e is { ItemId.Length: > 0 })
            .GroupBy(e => e.ItemId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.WatchedAt).First(), StringComparer.Ordinal);
    }

    /// <summary>The offline record for an item, or null when it was not watched offline.</summary>
    public ProgressEntry? Get(string itemId)
    {
        lock (_gate)
            return _entries.TryGetValue(itemId, out var e)
                ? new ProgressEntry { ItemId = e.ItemId, PositionTicks = e.PositionTicks, Played = e.Played, WatchedAt = e.WatchedAt }
                : null;
    }

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    private int _version;

    /// <summary>Moves with every record made, changed or forgotten: the Downloads page compares it before it
    /// reads the finished downloads' watch state again.</summary>
    internal int Version => Volatile.Read(ref _version);

    /// <summary>Records where playback is. Past <see cref="WatchedShare"/> of
    /// <paramref name="runtime"/> it counts as watched and the resume point goes, as on the server.
    /// <paramref name="wasPlayed"/>: the item was watched before this sitting, and stays so.
    /// Returns the record as kept.</summary>
    public ProgressEntry Record(string itemId, TimeSpan position, TimeSpan? runtime, bool wasPlayed = false, bool save = true)
    {
        bool watched = runtime is { Ticks: > 0 } run && position.Ticks >= run.Ticks * WatchedShare;
        ProgressEntry entry;
        lock (_gate)
        {
            entry = new ProgressEntry
            {
                ItemId = itemId,
                PositionTicks = watched ? 0 : Math.Max(0, position.Ticks),
                // Watching a watched item again leaves it watched, as the server does.
                Played = watched || wasPlayed || (_entries.TryGetValue(itemId, out var before) && before.Played),
                WatchedAt = _time.GetUtcNow(),
            };
            _entries[itemId] = entry;
            _version++;
        }
        if (save) Save();
        return new ProgressEntry { ItemId = entry.ItemId, PositionTicks = entry.PositionTicks, Played = entry.Played, WatchedAt = entry.WatchedAt };
    }

    /// <summary>Marks an item watched or not, as the page's toggle does offline.</summary>
    public void SetPlayed(string itemId, bool played)
    {
        lock (_gate)
        {
            _entries[itemId] = new ProgressEntry { ItemId = itemId, PositionTicks = 0, Played = played, WatchedAt = _time.GetUtcNow() };
            _version++;
        }
        Save();
    }

    /// <summary>Every offline record, oldest watch first.</summary>
    public IReadOnlyList<ProgressEntry> All()
    {
        lock (_gate)
            return _entries.Values.OrderBy(e => e.WatchedAt)
                .Select(e => new ProgressEntry { ItemId = e.ItemId, PositionTicks = e.PositionTicks, Played = e.Played, WatchedAt = e.WatchedAt })
                .ToList();
    }

    /// <summary>Forgets an item's offline record: the server has it, or the download is gone.</summary>
    public void Forget(string itemId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _entries.Remove(itemId);
            if (removed) _version++;
        }
        if (removed) Save();
    }

    /// <summary>Forgets the record only if it is still the one made at <paramref name="watchedAt"/>:
    /// a watch recorded while the server was being told of the earlier one stays, for the next sync.</summary>
    public void Forget(string itemId, DateTimeOffset watchedAt)
    {
        bool removed;
        lock (_gate)
        {
            removed = _entries.TryGetValue(itemId, out var entry) && entry.WatchedAt == watchedAt && _entries.Remove(itemId);
            if (removed) _version++;
        }
        if (removed) Save();
    }

    public void Save()
    {
        ProgressData data;
        lock (_gate) data = new ProgressData { Entries = _entries.Values.ToList() };
        _file.Save(data);
    }
}
