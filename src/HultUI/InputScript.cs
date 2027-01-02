using System.Globalization;
using System.Text;
using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace HultUI;

/// <summary>
/// A script of input for a window, sent through the window's own input path — hit testing,
/// dispatch, the handlers and the rebuilds they cause — as the platform would deliver it, with no
/// focus, no posted window messages and no input device. For measuring a real window from outside
/// the process: SDL drops keys, clicks and the wheel posted to a window without focus, and a
/// capture must not take the focus from whoever uses the desk.
///
/// <para>Steps are separated by commas; each may end in <c>@ms</c>, when it starts in milliseconds
/// since the application was created. Without one a step starts when the step before it has ended.
/// A step whose time has passed starts at once, after the step before it.</para>
/// <list type="bullet">
/// <item><c>key:Down*30/80</c> presses and releases a key 30 times, 80 ms apart. The key is a
/// <see cref="KeyChord"/> (<c>Ctrl+F</c>, <c>PageDown</c>); name a key whose symbol is <c>*</c>,
/// <c>/</c>, <c>,</c> or <c>@</c> (<c>Slash</c>).</item>
/// <item><c>wheel:x:y:dy*n/ms</c> turns the wheel by <c>dy</c> over the point, n times.</item>
/// <item><c>sweep:x:y0:y1*n/ms</c> moves the pointer down x from y0 to y1 in n moves.</item>
/// <item><c>move:x:y</c> moves the pointer there; <c>click:x:y*n/ms</c> moves there and clicks
/// the left button.</item>
/// <item><c>type:text/ms</c> types the text, a character every ms. It cannot hold a comma.</item>
/// <item><c>dump:path</c> writes the window's large boxes and keyed elements, with their bounds,
/// for aiming the pointer steps.</item>
/// <item><c>lose-graphics</c> takes the window's graphics from it, as a driver restart would
/// (<see cref="Window.SimulateGraphicsLoss"/>).</item>
/// <item><c>close</c> closes the window.</item>
/// <item>Anything else is the application's own step, handed to
/// <see cref="Application.InputScriptSteps"/>.</item>
/// </list>
/// Coordinates are layout units, as element bounds are. <c>*n</c> defaults to 1 and <c>/ms</c> to 0;
/// repetitions with no gap are sent in one pass of the loop.
/// </summary>
internal sealed class InputScript
{
    internal enum Kind { Key, Wheel, Sweep, Move, Click, Type, Dump, LoseGraphics, Close, App }

    /// <summary>One step as written.</summary>
    /// <param name="Text">The step as written, without its <c>@ms</c>.</param>
    /// <param name="Kind">What it does.</param>
    /// <param name="AtMs">When it starts, in ms since the application was created; null for when
    /// the step before it ends.</param>
    /// <param name="Count">How many times it repeats; for <see cref="Kind.Type"/> the characters.</param>
    /// <param name="GapMs">The milliseconds between repetitions, and after the last.</param>
    /// <param name="Numbers">The coordinates and deltas, in the order written.</param>
    /// <param name="Chord">The key of a <see cref="Kind.Key"/> step.</param>
    /// <param name="Arg">The text of a <see cref="Kind.Type"/> step, or the path of a <see cref="Kind.Dump"/>.</param>
    internal sealed record Step(string Text, Kind Kind, long? AtMs, int Count, int GapMs,
        float[] Numbers, KeyChord? Chord, string? Arg)
    {
        /// <summary>The characters a <see cref="Kind.Type"/> step types, one a repetition, whole
        /// surrogate pairs.</summary>
        internal string[] Characters { get; init; } = [];
    }

    internal IReadOnlyList<Step> Steps { get; }

    private InputScript(IReadOnlyList<Step> steps) => Steps = steps;

    /// <summary>Reads a script. </summary>
    /// <exception cref="FormatException">A step is not one this reads; the message names it.</exception>
    internal static InputScript Parse(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var steps = new List<Step>();
        foreach (var part in script.Split(','))
        {
            var text = part.Trim();
            if (text.Length == 0) continue;
            try
            {
                steps.Add(ParseStep(text));
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new FormatException($"Input script step \"{text}\": {ex.Message}", ex);
            }
        }
        if (steps.Count == 0) throw new FormatException("The input script has no steps.");
        return new InputScript(steps);
    }

    private static Step ParseStep(string text)
    {
        long? at = null;
        if (TrailingNumber(text, '@') is var (head, atMs))
        {
            at = atMs;
            text = head;
        }

        int colon = text.IndexOf(':');
        string name = colon < 0 ? text : text[..colon];
        var kind = name switch
        {
            "key" => Kind.Key,
            "wheel" => Kind.Wheel,
            "sweep" => Kind.Sweep,
            "move" => Kind.Move,
            "click" => Kind.Click,
            "type" => Kind.Type,
            "dump" => Kind.Dump,
            "lose-graphics" when colon < 0 => Kind.LoseGraphics,
            "close" when colon < 0 => Kind.Close,
            _ => Kind.App,
        };
        if (kind is Kind.App or Kind.Close or Kind.LoseGraphics)
            return new Step(text, kind, at, 1, 0, [], null, null);
        if (kind == Kind.Dump)
        {
            var path = text[(colon + 1)..];
            if (path.Length == 0) throw new FormatException("dump needs a path.");
            return new Step(text, kind, at, 1, 0, [], null, path);
        }

        string rest = text[(colon + 1)..];
        int gap = 0;
        if (TrailingNumber(rest, '/') is var (beforeGap, gapMs))
        {
            gap = checked((int)gapMs);
            rest = beforeGap;
        }
        if (kind == Kind.Type)
        {
            if (rest.Length == 0) throw new FormatException("type needs text.");
            var chars = new List<string>();
            foreach (var rune in rest.EnumerateRunes()) chars.Add(rune.ToString());
            return new Step(text, kind, at, chars.Count, gap, [], null, rest) { Characters = [.. chars] };
        }

        int count = 1;
        if (TrailingNumber(rest, '*') is var (beforeCount, n))
        {
            if (n < 1) throw new FormatException("the count after * is at least 1.");
            count = checked((int)n);
            rest = beforeCount;
        }
        if (kind == Kind.Key)
        {
            var chord = KeyChord.Parse(rest);
            if (chord is not { IsCharacter: false } key)
                throw new FormatException($"\"{rest}\" is not a key.");
            return new Step(text, kind, at, count, gap, [], key, null);
        }

        int wanted = kind switch { Kind.Wheel or Kind.Sweep => 3, _ => 2 };
        var args = rest.Split(':');
        if (args.Length != wanted)
            throw new FormatException($"{name} takes {wanted} numbers separated by colons.");
        var numbers = new float[wanted];
        for (int i = 0; i < wanted; i++)
            if (!float.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])
                || !float.IsFinite(numbers[i]))
                throw new FormatException($"\"{args[i]}\" is not a number.");
        if (kind == Kind.Move && count != 1) throw new FormatException("move does not repeat; sweep does.");
        return new Step(text, kind, at, count, gap, numbers, null, null);
    }

    /// <summary>The text before the last <paramref name="separator"/> and the whole number after
    /// it, when what follows it is digits only.</summary>
    private static (string Head, long Number)? TrailingNumber(string text, char separator)
    {
        int at = text.LastIndexOf(separator);
        if (at < 0 || at == text.Length - 1) return null;
        for (int i = at + 1; i < text.Length; i++)
            if (text[i] is < '0' or > '9') return null;
        return (text[..at], long.Parse(text.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture));
    }

    // ──── Running, on the UI thread, inside the loop's passes ────

    private int _step;
    private int _rep;
    private long _origin;
    private long _frequency;
    private bool _begun;

    /// <summary>When the next repetition is due, on the platform's clock.</summary>
    internal long DueAt { get; private set; }

    /// <summary>The window it drives: the primary window when it began.</summary>
    internal Window? Target { get; private set; }

    internal bool Done => _step >= Steps.Count;

    /// <summary>Starts the clock: <paramref name="origin"/> is when the application was created,
    /// on <paramref name="clock"/>.</summary>
    internal void Schedule(TimeProvider clock, long origin)
    {
        _origin = origin;
        _frequency = clock.TimestampFrequency;
        DueAt = StartOf(Steps[0], clock.GetTimestamp());
    }

    private long StartOf(Step step, long earliest) =>
        step.AtMs is { } at ? Math.Max(earliest, _origin + at * _frequency / 1000) : earliest;

    /// <summary>Sends what is due at <paramref name="now"/>. A gap counts from when a repetition was
    /// sent, so repetitions with one are never sent in the same pass, and the window draws its frame
    /// between them as it would between a person's; repetitions with none all go in this pass.</summary>
    internal void RunDue(Application app, long now)
    {
        if (!_begun)
        {
            _begun = true;
            Target = app.PrimaryWindow;
            foreach (var s in Steps)
                if (s.Kind == Kind.App && app.InputScriptSteps is null)
                    throw new InvalidOperationException(
                        $"Input script step \"{s.Text}\" is not one the framework knows, and the application set no Application.InputScriptSteps for its own.");
        }

        while (!Done && now >= DueAt)
        {
            var window = Target!;
            if (!window.IsOpen)
            {
                _step = Steps.Count;
                return;
            }
            var step = Steps[_step];
            if (_rep == 0) Begin(app, window, step);
            RunRepetition(app, window, step, _rep);

            long gap = step.GapMs * _frequency / 1000;
            if (++_rep >= step.Count)
            {
                _step++;
                _rep = 0;
                if (!Done) DueAt = StartOf(Steps[_step], now + gap);
            }
            else
            {
                DueAt = now + gap;
            }
        }
    }

    private static void Begin(Application app, Window window, Step step)
    {
        window.Tracer.Annotate("ScriptStep", step.Text);
        if (app.FrameTimes is { } log) log.Step = step.Text;
    }

    private void RunRepetition(Application app, Window window, Step step, int n)
    {
        var f = step.Numbers;
        switch (step.Kind)
        {
            case Kind.Key:
                var chord = step.Chord!.Value;
                window.InjectInput(new InputEvent.KeyInput(chord.Key, chord.Modifiers, IsDown: true, IsRepeat: false));
                window.InjectInput(new InputEvent.KeyInput(chord.Key, chord.Modifiers, IsDown: false, IsRepeat: false));
                break;
            case Kind.Wheel:
                window.InjectInput(new InputEvent.MouseWheelInput(f[0], f[1], 0f, f[2], KeyModifiers.None));
                break;
            case Kind.Sweep:
                float stepY = step.Count > 1 ? (f[2] - f[1]) / (step.Count - 1) : 0f;
                window.InjectInput(new InputEvent.MouseMoveInput(f[0], f[1] + stepY * n, 0f, n == 0 ? 0f : stepY,
                    KeyModifiers.None));
                break;
            case Kind.Move:
                window.InjectInput(new InputEvent.MouseMoveInput(f[0], f[1], 0f, 0f, KeyModifiers.None));
                break;
            case Kind.Click:
                window.InjectInput(new InputEvent.MouseMoveInput(f[0], f[1], 0f, 0f, KeyModifiers.None));
                window.InjectInput(new InputEvent.MouseButtonInput(f[0], f[1], 0, IsDown: true, KeyModifiers.None));
                window.InjectInput(new InputEvent.MouseButtonInput(f[0], f[1], 0, IsDown: false, KeyModifiers.None));
                break;
            case Kind.Type:
                window.InjectInput(new InputEvent.TextInputInput(step.Characters[n]));
                break;
            case Kind.Dump:
                Timed(app, window, step, () => Dump(window, step.Arg!));
                break;
            case Kind.LoseGraphics:
                window.SimulateGraphicsLoss();
                break;
            case Kind.Close:
                window.Close();
                break;
            case Kind.App:
                Timed(app, window, step, () => app.InputScriptSteps!(step.Text));
                break;
        }
    }

    /// <summary>Runs an action that is not input, with a row for it in the frame-times log.</summary>
    private static void Timed(Application app, Window window, Step step, Action action)
    {
        if (app.FrameTimes is not { } log)
        {
            action();
            return;
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        action();
        log.StepRow(window, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
            GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>Writes the window's boxes worth aiming at — at least 150 × 60, or keyed — with
    /// their type, key, name and bounds in the window, indented by depth; open overlays after.</summary>
    internal static void Dump(Window window, string path)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        using var w = new StreamWriter(path, append: false, new UTF8Encoding(false));
        void Walk(Element e, int depth)
        {
            var b = e.WindowBorderBox;
            if (b.Width * b.Height >= 150 * 60 || e.Key is not null)
                w.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{new string(' ', depth)}{e.GetType().Name} key={e.Key} name={e.Name} [{b.X:0},{b.Y:0} {b.Width:0}x{b.Height:0}] children={e.Children.Count}"));
            foreach (var c in e.Children) Walk(c, depth + 1);
        }
        if (window.Root is { } root) Walk(root, 0);
        foreach (var overlay in window.OverlayContents)
        {
            w.WriteLine("overlay");
            Walk(overlay, 1);
        }
    }
}
