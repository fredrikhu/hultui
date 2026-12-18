using HultUI.Core.Storage;

namespace Aperture.Core.Downloads;

/// <summary>
/// Every download of one account on one server, in queue order, and the folder they live in:
/// <c>&lt;root&gt;/&lt;serverId&gt;/&lt;userId&gt;/</c>, with <c>downloads.json</c> beside one folder
/// per item (docs/design/OFFLINE-DOWNLOADS.md §3). Two accounts never share a folder, so one never
/// sees the other's downloads.
///
/// <para>Thread-safe: the queue's worker writes it and the UI reads it. Readers get copies
/// (<see cref="Snapshot"/>, <see cref="Find"/>), so nothing they hold changes under them.</para>
/// </summary>
public sealed class DownloadCatalog
{
    private readonly object _gate = new();
    private readonly JsonFile<DownloadCatalogData> _file;
    private readonly List<DownloadRecord> _records;

    private readonly string _account;

    public DownloadCatalog(string root, string serverId, string userId)
    {
        _account = Path.Combine(Safe(serverId), Safe(userId));
        Folder = Path.Combine(root, _account);
        _file = new JsonFile<DownloadCatalogData>(Folder, "downloads.json", DownloadJsonContext.Default.DownloadCatalogData);
        var data = _file.Load() ?? new DownloadCatalogData();
        _records = (data.Downloads ?? [])
            .Where(r => r?.Item is { Id.Length: > 0 })
            .GroupBy(r => r.ItemId, StringComparer.Ordinal).Select(g => g.First())
            .ToList();
        // A run that ended mid-download (closed, crashed, killed) left it Running: it waits again.
        foreach (var record in _records)
            if (record.State == DownloadState.Running) record.State = DownloadState.Queued;
    }

    /// <summary>This account's folder.</summary>
    public string Folder { get; }

    /// <summary>Raised, on any thread, after anything changed.</summary>
    public event Action? Changed;

    /// <summary>This account's folder under another storage root (§3): a memory card, a chosen folder.
    /// The catalogue itself stays in <see cref="Folder"/>.</summary>
    public string FolderUnder(string? root) => root is { Length: > 0 } ? Path.Combine(root, _account) : Folder;

    /// <summary>The folder of one item's files: under its own storage, else this account's folder.</summary>
    public string ItemFolder(string itemId)
    {
        string? root;
        lock (_gate) root = _records.FirstOrDefault(r => r.ItemId == itemId)?.Root;
        return Path.Combine(FolderUnder(root), Safe(itemId));
    }

    /// <summary>A file in an item's folder.</summary>
    public string PathOf(string itemId, string fileName) => Path.Combine(ItemFolder(itemId), fileName);

    /// <summary>A download's saved subtitle files that are on disk, for the player. A path that would
    /// leave the item's folder (a hand-edited <c>downloads.json</c>) is not followed.</summary>
    public IReadOnlyList<PlaybackSubtitle> SubtitlesOf(DownloadRecord record)
    {
        var folder = Path.GetFullPath(ItemFolder(record.ItemId)) + Path.DirectorySeparatorChar;
        var files = new List<PlaybackSubtitle>();
        foreach (var saved in record.Subtitles)
        {
            var path = Path.GetFullPath(PathOf(record.ItemId, saved.File));
            if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                files.Add(new PlaybackSubtitle(path, saved.Title, saved.Language));
        }
        return files;
    }

    /// <summary>The video of a finished download, or null when it is not finished or the file is gone.</summary>
    public string? VideoPath(string itemId)
    {
        var record = Find(itemId);
        if (record is not { State: DownloadState.Done, FileName: { } name }) return null;
        var path = PathOf(itemId, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Every download, in queue order, as copies.</summary>
    public IReadOnlyList<DownloadRecord> Snapshot()
    {
        lock (_gate) return _records.Select(r => r.Clone()).ToList();
    }

    public int Count
    {
        get { lock (_gate) return _records.Count; }
    }

    private int _stateVersion;

    /// <summary>
    /// Moves when a download is added or removed or its state changes, and not with its bytes. A page
    /// that shows states, not progress, compares it before it copies anything: a progress tick comes four
    /// times a second, and <see cref="Snapshot"/> copies every record (plan 17 round 22: 71 KB a tick at
    /// 212 records, on Home).
    /// </summary>
    internal int StateVersion => Volatile.Read(ref _stateVersion);

    private int _doneVersion;

    /// <summary>
    /// Moves when a finished download is added, removed or changed (its details, its watch state), or a download
    /// finishes or stops being finished; not with the bytes or the state of one still on its way. The Downloads
    /// page compares it before it reads the finished ones again: its build comes once a second while anything
    /// downloads, and made every finished item again from a copy of every record (plan 17 round 22).
    /// </summary>
    internal int DoneVersion => Volatile.Read(ref _doneVersion);

    /// <summary>The downloads not finished, in queue order, as copies: what the Downloads page lists as on its
    /// way, with no copy of every finished one (<see cref="Snapshot"/>).</summary>
    internal List<DownloadRecord> Unfinished()
    {
        lock (_gate)
        {
            var going = new List<DownloadRecord>();
            foreach (var record in _records)
                if (record.State != DownloadState.Done) going.Add(record.Clone());
            return going;
        }
    }

    /// <summary>One download, as a copy, or null.</summary>
    public DownloadRecord? Find(string itemId)
    {
        lock (_gate) return _records.FirstOrDefault(r => r.ItemId == itemId)?.Clone();
    }

    /// <summary>Adds a download at the end of the queue. False when the item is already there.</summary>
    public bool Add(DownloadRecord record)
    {
        lock (_gate)
        {
            if (_records.Any(r => r.ItemId == record.ItemId)) return false;
            _records.Add(record.Clone());
            _stateVersion++;
            if (record.State == DownloadState.Done) _doneVersion++;
        }
        SaveAndTell();
        return true;
    }

    /// <summary>Changes one download in place. False when it is no longer there (cancelled meanwhile).</summary>
    public bool Update(string itemId, Action<DownloadRecord> change, bool save = true)
    {
        lock (_gate)
        {
            var record = _records.FirstOrDefault(r => r.ItemId == itemId);
            if (record is null) return false;
            var state = record.State;
            change(record);
            if (record.State != state) _stateVersion++;
            if (state == DownloadState.Done || record.State == DownloadState.Done) _doneVersion++;
        }
        if (save) SaveAndTell();
        else Changed?.Invoke();
        return true;
    }

    /// <summary>Takes a download out of the list and deletes its folder. The caller makes sure
    /// nothing is writing to it.</summary>
    public bool Remove(string itemId)
    {
        // Where its files are, read before the record that says so goes.
        var folder = ItemFolder(itemId);
        bool removed;
        lock (_gate)
        {
            if (_records.Exists(r => r.ItemId == itemId && r.State == DownloadState.Done)) _doneVersion++;
            removed = _records.RemoveAll(r => r.ItemId == itemId) > 0;
            if (removed) _stateVersion++;
        }
        DeleteFolder(folder);
        if (removed) SaveAndTell();
        return removed;
    }

    /// <summary>Deletes an item's folder, whether or not the list still has it.</summary>
    public void DeleteItemFolder(string itemId) => DeleteFolder(ItemFolder(itemId));

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file a player still holds open (Windows): left for the next delete, or the next start.
        }
    }

    /// <summary>Bytes on disk across every download, finished or not.</summary>
    public long BytesOnDisk()
    {
        lock (_gate) return _records.Sum(r => r.Bytes);
    }

    /// <summary>Writes <c>downloads.json</c> now.</summary>
    public void Save()
    {
        DownloadCatalogData data;
        lock (_gate) data = new DownloadCatalogData { Downloads = _records.Select(r => r.Clone()).ToList() };
        try { Directory.CreateDirectory(Folder); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _file.Save(data);
    }

    private void SaveAndTell()
    {
        Save();
        Changed?.Invoke();
    }

    /// <summary>An id as a folder name: Jellyfin's are hex, but nothing from a server is trusted
    /// to stay inside the folder it is joined to.</summary>
    internal static string Safe(string id)
    {
        var chars = id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray();
        return chars.Length == 0 ? "_" : new string(chars);
    }
}
