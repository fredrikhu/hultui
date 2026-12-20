namespace Tempo.Core;

// A HultUI app's HULTUI_FRAME_TIMES file (docs/ENVIRONMENT.md): one row per frame a window drew,
// per input event it handled and per input-script step that is not input, each with its cost.

/// <summary>What a frame-times row is.</summary>
public enum FrameRowKind
{
    /// <summary>A frame a window drew (<c>F</c>).</summary>
    Frame,

    /// <summary>An input event a window handled (<c>I</c>).</summary>
    Input,

    /// <summary>An input-script step's own work: an application step, a dump (<c>S</c>).</summary>
    Step,
}

/// <summary>A frame's passes, in milliseconds, from HultUI's <c>PerformanceCounters</c>. Other is
/// what the frame timer saw that no pass did: accessibility, mostly.</summary>
public readonly record struct FramePasses(double Style, double Layout, double Render, double Flush, double Present, double Overlay, double Other)
{
    /// <summary>The passes with their names, in the order a frame runs them.</summary>
    public IEnumerable<(string Name, double Ms)> Named()
    {
        yield return ("style", Style);
        yield return ("layout", Layout);
        yield return ("render", Render);
        yield return ("flush", Flush);
        yield return ("present", Present);
        yield return ("overlay", Overlay);
        yield return ("other", Other);
    }
}

/// <summary>One row of a frame-times file.</summary>
/// <param name="At">When the row was written: milliseconds since the application was made.</param>
/// <param name="Window">1 for the first window the application made.</param>
/// <param name="Step">The input-script step running, empty without one.</param>
/// <param name="Event">An input's kind (<c>key-down</c>, <c>wheel</c>, …); empty for frames and steps.</param>
/// <param name="Total">The frame's time, the input's handling or the step's work, in milliseconds.</param>
/// <param name="Passes">A frame's passes; null for input and steps.</param>
/// <param name="Bytes">What the UI thread allocated in the row's span.</param>
public sealed record FrameRow(FrameRowKind Kind, double At, int Window, string Step, string Event, double Total, FramePasses? Passes, long Bytes);

/// <summary>A stretch of a frame-times file under one input-script step: from its first row to
/// its last, with what happened in it.</summary>
public sealed record ScriptStepSpan(string Step, double Start, double End, int Frames, int Inputs, double SlowestFrame);

/// <summary>A frame-times file: its rows in the order they were written, and what they add up to.
/// A class, not a record: what it adds up is kept, and a copy with other rows would keep it too.</summary>
public sealed class FrameTimeLog
{
    /// <summary>The file it was read from.</summary>
    public required string Source { get; init; }

    /// <summary>When the file was written.</summary>
    public DateTimeOffset? Time { get; init; }

    public required IReadOnlyList<FrameRow> Rows { get; init; }

    /// <summary>The frames alone, in order.</summary>
    public IReadOnlyList<FrameRow> Frames => _frames ??= Rows.Where(r => r.Kind == FrameRowKind.Frame).ToList();
    private IReadOnlyList<FrameRow>? _frames;

    /// <summary>The windows that drew or took input, in number order.</summary>
    public IReadOnlyList<int> Windows => _windows ??= Rows.Select(r => r.Window).Distinct().Order().ToList();
    private IReadOnlyList<int>? _windows;

    /// <summary>The input-script steps, in the order they ran; a step that came back later is a
    /// span of its own. Empty when the file had no script.</summary>
    public IReadOnlyList<ScriptStepSpan> Steps => _steps ??= MakeSteps(Rows);
    private IReadOnlyList<ScriptStepSpan>? _steps;

    /// <summary>The milliseconds from the first row to the last.</summary>
    public double Duration => Rows.Count == 0 ? 0 : Rows[^1].At - Rows[0].At;

    /// <summary>The frame time below which <paramref name="percent"/> % of frames came in
    /// (nearest rank): 50 for the median, 99 for the slowest one in a hundred. Null with no frames.</summary>
    public double? FramePercentile(double percent)
    {
        var sorted = _sorted ??= Frames.Select(f => f.Total).Order().ToArray();
        if (sorted.Length == 0) return null;
        int rank = (int)Math.Ceiling(Math.Clamp(percent, 0, 100) / 100 * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
    private double[]? _sorted;

    /// <summary>How many frames took longer than <paramref name="budget"/> milliseconds (16.7
    /// at 60 Hz).</summary>
    public int FramesOver(double budget) => Frames.Count(f => f.Total > budget);

    private static List<ScriptStepSpan> MakeSteps(IReadOnlyList<FrameRow> rows)
    {
        var spans = new List<ScriptStepSpan>();
        string? step = null;
        double start = 0, end = 0, slowest = 0;
        int frames = 0, inputs = 0;
        void Close()
        {
            if (step is { Length: > 0 }) spans.Add(new ScriptStepSpan(step, start, end, frames, inputs, slowest));
        }
        foreach (var r in rows)
        {
            if (r.Step != step)
            {
                Close();
                (step, start, frames, inputs, slowest) = (r.Step, r.At, 0, 0, 0);
            }
            end = r.At;
            if (r.Kind == FrameRowKind.Frame) { frames++; slowest = Math.Max(slowest, r.Total); }
            else if (r.Kind == FrameRowKind.Input) inputs++;
        }
        Close();
        return spans;
    }
}
