using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

/// <summary>What a text is indented with.</summary>
public static class TextIndent
{
    // As many lines as say it; the rest of a large file is not read for one Tab.
    private const int MostLines = 10_000;

    private const int WidestStep = 8;

    /// <summary>The step where nothing says another: <see cref="TextMeasure.TabSpaces"/> spaces.</summary>
    internal static readonly string Default = new(' ', TextMeasure.TabSpaces);

    /// <summary>
    /// One step of <paramref name="text"/>'s indent: <c>"\t"</c> where more of its lines start with a tab than
    /// with spaces, or else the spaces by which one line is most often indented past the one before it (2 to
    /// 8). Null where no line says: none is indented, or all that are by the same.
    /// <para>A <see cref="TextAreaElement"/> whose Tab indents asks this of its own text. Ask it of more than
    /// the area shows, a whole file around the part that is edited, and hand the area the answer
    /// (<see cref="TextAreaElement.Indent"/>).</para>
    /// </summary>
    public static string? Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int tabs = 0, spaced = 0;
        Span<int> steps = stackalloc int[WidestStep + 1];
        steps.Clear();
        int previous = -1;
        int lines = 0;
        for (int start = 0; start < text.Length && lines < MostLines; lines++)
        {
            int length = text.AsSpan(start).IndexOf('\n');
            var line = length < 0 ? text.AsSpan(start) : text.AsSpan(start, length);
            start += line.Length + 1;
            int indent = line.IndexOfAnyExcept(' ');
            // A blank line says nothing, and leaves the line after it beside the one before it.
            if (indent < 0 || line[indent] == '\r') continue;
            if (line[indent] == '\t')
            {
                tabs++;
                previous = -1;
                continue;
            }
            if (indent > 0) spaced++;
            // By one space: a comment's " * " under its "/*", or lined up by hand.
            if (previous >= 0 && Math.Abs(indent - previous) is var step and >= 2 and <= WidestStep) steps[step]++;
            previous = indent;
        }
        if (tabs > spaced) return "\t";

        int best = 0;
        for (int step = 2; step <= WidestStep; step++)
            if (steps[step] > steps[best]) best = step;
        return best == 0 ? null : new string(' ', best);
    }

    /// <summary>How wide a step is, in spaces.</summary>
    internal static int WidthOf(string step) => step == "\t" ? TextMeasure.TabSpaces : step.Length;

    internal static void Check(string? step)
    {
        if (step is null or "\t") return;
        if (step.Length == 0 || step.AsSpan().ContainsAnyExcept(' '))
            throw new ArgumentException("An indent is one tab, or spaces.", nameof(step));
    }
}
