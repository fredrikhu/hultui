using System.Globalization;
using System.Text;

// Namespace intentionally does not start with "HultUI." — nesting under HultUI
// would bring the HultUI.Text namespace into scope and shadow the Text builder.
namespace ChecklistSample;

/// <summary>An item on the list: its id, what it says, an optional time of day, and whether it's
/// done.</summary>
/// <param name="Id">Names the item for its reminder's tag and its widget check box. Never reused.</param>
/// <param name="Text">What the item says, on one line.</param>
/// <param name="Time">When its reminder comes, today. Null: no reminder.</param>
/// <param name="Done">Ticked.</param>
public sealed record ChecklistItem(string Id, string Text, TimeOnly? Time, bool Done)
{
    /// <summary>The item as a list shows it: "12:30  Walk", or the text alone.</summary>
    public string Label => Time is { } time ? $"{time:HH:mm}  {Text}" : Text;
}

/// <summary>
/// The list, kept in one text file. The app and Android's receivers, which run with the app closed,
/// read and write the same file, so it is the truth: every change reads it, changes it and writes it
/// back (<see cref="Change"/>), and nothing keeps its own copy for long.
/// </summary>
/// <remarks>
/// <para><b>One line per item:</b> <c>id|done|time|text</c>, with done as 0 or 1 and time as HH:mm or
/// <c>-</c>. The text is last, so it may hold a <c>|</c>. A line that doesn't read is skipped.</para>
/// <para><b>A write is whole or nothing:</b> the new list goes to a file beside it, which then
/// replaces the old one, so a process ended mid-write leaves the old list.</para>
/// <para>Changes in one process take turns. Two processes never change it at once here: on Android the
/// receivers run in the app's process, and on Windows a press with the app closed starts the app.</para>
/// </remarks>
public sealed class ChecklistStore
{
    private readonly Lock _gate = new();

    /// <param name="path">The file. Its folder is made when the list is first written.</param>
    public ChecklistStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = path;
    }

    /// <summary>The file the list is kept in.</summary>
    public string FilePath { get; }

    /// <summary>
    /// The store this process uses: set at startup, by the desktop's Program.cs and by Android's
    /// <c>[Application]</c>, which runs first in a receiver's process too. <see cref="TodayWidget"/> and
    /// the notification hook find the list here, since Android makes them with no arguments.
    /// </summary>
    public static ChecklistStore Default
    {
        get => s_default ?? throw new InvalidOperationException(
            "ChecklistStore.Default isn't set: the app sets it at startup, before anything reads the list.");
        set => s_default = value ?? throw new ArgumentNullException(nameof(value));
    }
    private static ChecklistStore? s_default;

    /// <summary>The list a first start gets: three timed items.</summary>
    public static IReadOnlyList<ChecklistItem> Seed { get; } =
    [
        new("1", "Water the plants", new TimeOnly(9, 0), false),
        new("2", "Walk", new TimeOnly(12, 30), false),
        new("3", "Read", new TimeOnly(21, 0), false),
    ];

    /// <summary>The list as the file has it. No file yet: <see cref="Seed"/>, written to the file.</summary>
    public IReadOnlyList<ChecklistItem> Load()
    {
        lock (_gate) return LoadLocked();
    }

    /// <summary>
    /// Reads the list, lets <paramref name="change"/> change it, and writes it back if it says it
    /// changed something. Returns the list as it is afterwards.
    /// </summary>
    /// <param name="change">Changes the list in place; returns whether it changed anything.</param>
    public IReadOnlyList<ChecklistItem> Change(Func<List<ChecklistItem>, bool> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var items = LoadLocked().ToList();
            if (change(items)) Write(items);
            return items;
        }
    }

    /// <summary>Replaces the whole list.</summary>
    public void Save(IEnumerable<ChecklistItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        lock (_gate) Write(items);
    }

    /// <summary>An id no item has had: one more than the largest number in use.</summary>
    public static string NextId(IEnumerable<ChecklistItem> items) =>
        (items.Select(i => int.TryParse(i.Id, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0)
            .DefaultIfEmpty(0).Max() + 1).ToString(CultureInfo.InvariantCulture);

    private IReadOnlyList<ChecklistItem> LoadLocked()
    {
        if (!File.Exists(FilePath))
        {
            Write(Seed);
            return Seed;
        }
        var items = new List<ChecklistItem>();
        foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
            if (Parse(line) is { } item) items.Add(item);
        return items;
    }

    private void Write(IEnumerable<ChecklistItem> items)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(FilePath));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        var text = new StringBuilder();
        foreach (var item in items) text.Append(Format(item)).Append('\n');
        string temporary = FilePath + ".new";
        File.WriteAllText(temporary, text.ToString(), new UTF8Encoding(false));
        File.Move(temporary, FilePath, overwrite: true);
    }

    /// <summary>One item as a line of the file.</summary>
    public static string Format(ChecklistItem item) =>
        $"{item.Id}|{(item.Done ? 1 : 0)}|{(item.Time is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "-")}|{OneLine(item.Text)}";

    /// <summary>A line of the file as an item; null when it doesn't read.</summary>
    public static ChecklistItem? Parse(string line)
    {
        var parts = line.Split('|', 4);
        if (parts.Length != 4 || parts[0].Length == 0 || parts[1] is not ("0" or "1")) return null;
        TimeOnly? time = null;
        if (parts[2] != "-")
        {
            if (!TimeOnly.TryParseExact(parts[2], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                return null;
            time = t;
        }
        return new ChecklistItem(parts[0], parts[3], time, parts[1] == "1");
    }

    /// <summary>The text on one line: each run of spaces, tabs and line breaks becomes one space, and
    /// the ends are trimmed. The file keeps an item to one line.</summary>
    public static string OneLine(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
