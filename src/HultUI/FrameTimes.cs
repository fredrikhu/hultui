using System.Diagnostics;
using System.Globalization;
using System.Text;
using HultUI.Core.DevTools;
using HultUI.Core.Events;

namespace HultUI;

/// <summary>
/// <c>HULTUI_FRAME_TIMES=&lt;path&gt;</c>: one CSV row per frame a window draws, with its passes
/// from <see cref="PerformanceCounters"/>, one per input event the window handles, and one per
/// input-script step that is not input (<see cref="InputScript"/>), each tagged with the script
/// step running at the time. <see cref="FrameLog"/> says how often things happen; this says what
/// each frame cost.
///
/// <para>Columns: <c>kind</c> (<c>F</c> frame, <c>I</c> input, <c>S</c> a script step's own
/// work), <c>ms</c> (when the row was written, in ms since the application was created, on the
/// platform's clock), <c>window</c> (1 for the first window the application made), <c>step</c>,
/// <c>event</c> (an input's kind), <c>total</c> (the frame's, the input's handling or the step's
/// time, in ms), the frame's <c>style</c>, <c>layout</c>, <c>render</c>, <c>flush</c>,
/// <c>present</c>, <c>overlay</c> and <c>other</c> ms, and <c>bytes</c>, what the UI thread
/// allocated in the row's span.</para>
///
/// <para>The file is written anew for each application, buffered, and flushed when the loop ends
/// and when the application is disposed. A row allocates nothing. Off, the frame loop pays a
/// null check a frame and windows a choice of input handler when made.</para>
/// </summary>
internal sealed class FrameTimes : IDisposable
{
    public const string Variable = "HULTUI_FRAME_TIMES";

    internal const string Header =
        "kind,ms,window,step,event,total,style,layout,render,flush,present,overlay,other,bytes";

    private static readonly string? EnvPath = Environment.GetEnvironmentVariable(Variable);

    private readonly TextWriter _writer;
    private readonly TimeProvider _clock;
    private readonly long _origin;
    private readonly char[] _buffer = new char[32];
    private bool _disposed;

    /// <summary>The script step running now, written with every row; empty without a script.</summary>
    internal string Step { get; set; } = "";

    internal FrameTimes(TextWriter writer, TimeProvider clock, long origin)
    {
        _writer = writer;
        _clock = clock;
        _origin = origin;
        _writer.WriteLine(Header);
    }

    /// <summary>The log <c>HULTUI_FRAME_TIMES</c> asks for, or null when it is unset or the file
    /// cannot be made (said on stderr: a diagnostic hook does not stop the application).</summary>
    internal static FrameTimes? FromEnvironment(TimeProvider clock, long origin)
    {
        if (string.IsNullOrWhiteSpace(EnvPath)) return null;
        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(EnvPath)) is { Length: > 0 } dir)
                Directory.CreateDirectory(dir);
            var writer = new StreamWriter(EnvPath, append: false, new UTF8Encoding(false), bufferSize: 64 * 1024);
            return new FrameTimes(writer, clock, origin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            Console.Error.WriteLine($"[hultui] {Variable}: cannot write \"{EnvPath}\": {ex.Message}");
            return null;
        }
    }

    /// <summary>A frame <paramref name="window"/> drew, read from its counters after the frame
    /// ended; <paramref name="bytes"/> the UI thread allocated in it.</summary>
    internal void Frame(Window window, long bytes)
    {
        if (_disposed) return;
        var p = window.Performance;
        Start('F', window);
        Write("");
        Number(p.FrameTimeMs, "0.000");
        Number(p.StyleTimeMs, "0.000");
        Number(p.LayoutTimeMs, "0.000");
        Number(p.RenderTimeMs, "0.000");
        Number(p.FlushTimeMs, "0.000");
        Number(p.PresentTimeMs, "0.000");
        Number(p.OverlayTimeMs, "0.000");
        Number(p.OtherTimeMs, "0.000");
        Number(bytes, "0");
        _writer.WriteLine();
    }

    /// <summary>An input event <paramref name="window"/> handled in <paramref name="ms"/>,
    /// allocating <paramref name="bytes"/>.</summary>
    internal void Input(Window window, InputEvent evt, double ms, long bytes)
    {
        if (_disposed) return;
        Start('I', window);
        Write(EventName(evt));
        Number(ms, "0.000");
        _writer.Write(",,,,,,,");
        Number(bytes, "0");
        _writer.WriteLine();
    }

    /// <summary>A script step's own work (an application step, a dump) took <paramref name="ms"/>.</summary>
    internal void StepRow(Window window, double ms, long bytes)
    {
        if (_disposed) return;
        Start('S', window);
        Write("");
        Number(ms, "0.000");
        _writer.Write(",,,,,,,");
        Number(bytes, "0");
        _writer.WriteLine();
    }

    internal void Flush()
    {
        if (!_disposed) _writer.Flush();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writer.Dispose();
    }

    private void Start(char kind, Window window)
    {
        _writer.Write(kind);
        double ms = (_clock.GetTimestamp() - _origin) * 1000.0 / _clock.TimestampFrequency;
        Number(ms, "0.0");
        Number(window.Number, "0");
        Write(Step);
    }

    /// <summary>A comma and a text field, quoted when it holds a comma, a quote or a line break.</summary>
    private void Write(string field)
    {
        _writer.Write(',');
        if (field.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            _writer.Write(field);
            return;
        }
        _writer.Write('"');
        _writer.Write(field.Replace("\"", "\"\""));
        _writer.Write('"');
    }

    private void Number(double value, string format)
    {
        _writer.Write(',');
        if (value.TryFormat(_buffer, out int n, format, CultureInfo.InvariantCulture))
            _writer.Write(_buffer, 0, n);
    }

    private void Number(long value, string format)
    {
        _writer.Write(',');
        if (value.TryFormat(_buffer, out int n, format, CultureInfo.InvariantCulture))
            _writer.Write(_buffer, 0, n);
    }

    private static string EventName(InputEvent evt) => evt switch
    {
        InputEvent.KeyInput { IsDown: true } => "key-down",
        InputEvent.KeyInput => "key-up",
        InputEvent.TextInputInput => "text",
        InputEvent.TextEditingInput => "text-editing",
        InputEvent.InputMethodEditInput => "input-method-edit",
        InputEvent.MouseMoveInput => "mouse-move",
        InputEvent.MouseButtonInput { IsDown: true } => "mouse-down",
        InputEvent.MouseButtonInput => "mouse-up",
        InputEvent.MouseWheelInput => "wheel",
        InputEvent.PointerLeftWindowInput => "pointer-left",
        InputEvent.TouchInput => "touch",
        InputEvent.PenInput => "pen",
        InputEvent.DropBeginInput or InputEvent.DropPositionInput or InputEvent.DropFileInput
            or InputEvent.DropTextInput or InputEvent.DropCompleteInput or InputEvent.DropCancelInput => "drop",
        _ => "other",
    };
}
