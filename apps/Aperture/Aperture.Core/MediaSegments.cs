namespace Aperture.Core;

/// <summary>What a stretch of a film or an episode is, when it is not the story.</summary>
public enum SegmentKind { Intro, Recap, Commercial, Preview, Credits }

/// <summary>A stretch of what plays that a viewer may want to skip.</summary>
public sealed record MediaSegment(SegmentKind Kind, TimeSpan Start, TimeSpan End);

/// <summary>
/// Where the intro, the recap, the credits and the preview are. A server says so itself when it has a plugin
/// that marks them (<see cref="IMediaLibrary.GetSegmentsAsync"/>); most have none. What many files do have is
/// chapters named for them, "Opening" or "ED", so without the server's marks those are read
/// (<see cref="FromChapters"/>).
///
/// <para>A name alone is not enough. In a library of 1,178 episodes, a chapter called "Intro" was as a rule a
/// minute long and a few times the whole episode, and a film's "Ending" is its last act. So each kind has a
/// length it does not pass, and the ones that end an episode are not looked for at its start.</para>
/// </summary>
public static class MediaSegments
{
    /// <summary>Shorter than this is not worth a press, and is as often a stray mark.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(5);

    private static readonly HashSet<string> Intros = new(StringComparer.OrdinalIgnoreCase)
    {
        "intro", "op", "ncop", "opening", "opening credits", "opening titles", "opening theme", "opening song",
        "opening sequence", "title sequence", "main titles", "theme song",
    };

    private static readonly HashSet<string> Recaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "recap", "previously", "previously on",
    };

    private static readonly HashSet<string> Previews = new(StringComparer.OrdinalIgnoreCase)
    {
        "preview", "next", "next time", "next episode", "next episode preview", "episode preview",
    };

    /// <summary>Credits, whatever they end.</summary>
    private static readonly HashSet<string> Credits = new(StringComparer.OrdinalIgnoreCase)
    {
        "credits", "end credits", "ending credits", "closing credits", "end titles", "closing titles",
    };

    /// <summary>The credits of an episode. In a film these name the last act as often.</summary>
    private static readonly HashSet<string> EpisodeCredits = new(StringComparer.OrdinalIgnoreCase)
    {
        "ed", "nced", "ending", "ending theme", "ending song", "closing", "outro",
    };

    /// <summary>
    /// The segments an item's chapters name, in order. A chapter ends where the next one starts, and the last
    /// at <paramref name="length"/>, without which the last says nothing.
    /// </summary>
    public static IReadOnlyList<MediaSegment> FromChapters(IReadOnlyList<MediaChapter> chapters, TimeSpan? length, MediaKind kind)
    {
        if (chapters.Count == 0) return [];
        var found = new List<MediaSegment>();
        for (int i = 0; i < chapters.Count; i++)
        {
            var start = chapters[i].Start;
            if ((i + 1 < chapters.Count ? chapters[i + 1].Start : length) is not { } end) continue;
            if (KindOf(chapters[i].Name, start, end, length, kind) is { } what) found.Add(new MediaSegment(what, start, end));
        }
        return Tidy(found);
    }

    /// <summary>In order, without those too short to skip, and with one kind's neighbours as one: a mark
    /// between two halves of the credits is no reason to press twice.</summary>
    public static IReadOnlyList<MediaSegment> Tidy(IEnumerable<MediaSegment> segments)
    {
        var tidy = new List<MediaSegment>();
        foreach (var segment in segments.Where(s => s.Start >= TimeSpan.Zero && s.End > s.Start).OrderBy(s => s.Start))
        {
            if (tidy is [.., var last] && last.Kind == segment.Kind && segment.Start - last.End < TimeSpan.FromSeconds(1))
                tidy[^1] = last with { End = segment.End > last.End ? segment.End : last.End };
            else tidy.Add(segment);
        }
        tidy.RemoveAll(s => s.End - s.Start < Shortest);
        return tidy;
    }

    private static SegmentKind? KindOf(string name, TimeSpan start, TimeSpan end, TimeSpan? length, MediaKind item)
    {
        var (what, longest) = Plain(name) switch
        {
            var n when Intros.Contains(n) => ((SegmentKind?)SegmentKind.Intro, 3),
            var n when Recaps.Contains(n) => (SegmentKind.Recap, 5),
            var n when Previews.Contains(n) => (SegmentKind.Preview, 3),
            var n when Credits.Contains(n) => (SegmentKind.Credits, 20),
            var n when item == MediaKind.Episode && EpisodeCredits.Contains(n) => (SegmentKind.Credits, 6),
            _ => (null, 0),
        };
        if (what is null || end - start > TimeSpan.FromMinutes(longest)) return null;
        // What ends an item is not in its first third. In the middle it can be: two episodes in one file.
        if (what is SegmentKind.Credits or SegmentKind.Preview && length is { } whole && start < whole / 3) return null;
        return what;
    }

    /// <summary>A chapter's name without its number: "7. Opening Credits" and "Opening 2" are what they say.</summary>
    private static string Plain(string name)
    {
        var plain = name.AsSpan().Trim();
        int digits = 0;
        while (digits < plain.Length && char.IsAsciiDigit(plain[digits])) digits++;
        if (digits > 0) plain = plain[digits..].TrimStart(" .:-)");
        return plain.TrimEnd("0123456789").Trim().ToString();
    }
}
