using HultUI.Core.Platform;

namespace HultUI.Platform.SDL3;

/// <summary>
/// The desktop's preferences SDL does not read: less motion, more contrast, the size of text. One
/// reader per system, made with what to call, from any thread, when there may be something to
/// <see cref="Update"/>.
/// </summary>
internal interface IDesktopPreferences : IDisposable
{
    bool ReducedMotion { get; }
    ContrastPreference Contrast { get; }
    float TextScale { get; }

    /// <summary>Starts to follow the desktop, once; from the UI thread. A property read before it is
    /// right as well.</summary>
    void Start();

    /// <summary>Takes in what the desktop changed since the last call, on the UI thread: true when a
    /// value is another than it was. Until then the properties keep what they said.</summary>
    bool Update();

    static IDesktopPreferences? Create(Action changed) =>
        OperatingSystem.IsWindows() ? new WindowsDesktopPreferences(changed)
        : OperatingSystem.IsLinux() ? new LinuxDesktopPreferences(changed)
        : OperatingSystem.IsAndroid() ? new PushedDesktopPreferences(changed)
        : null;
}

/// <summary>
/// The preferences as someone else reads them: Android's, which its activity hands over
/// (HultUI.Platform.Android), from Android's own UI thread.
/// </summary>
internal sealed class PushedDesktopPreferences(Action changed) : IDesktopPreferences
{
    private sealed record Values(bool ReducedMotion, bool HighContrast, float TextScale);

    // Swapped whole, so the UI thread never sees half of a change.
    private static volatile Values s_pushed = new(false, false, 1f);
    private static Action? s_changed;

    private Values _values = s_pushed;

    public static void Push(bool reducedMotion, bool highContrast, float textScale)
    {
        s_pushed = new(reducedMotion, highContrast, textScale);
        Volatile.Read(ref s_changed)?.Invoke();
    }

    public bool ReducedMotion => _values.ReducedMotion;
    public ContrastPreference Contrast => new(_values.HighContrast);
    public float TextScale => _values.TextScale;

    public void Start() => Volatile.Write(ref s_changed, changed);

    public bool Update()
    {
        var now = s_pushed;
        if (ReferenceEquals(now, _values)) return false;
        (var before, _values) = (_values, now);
        return now != before;
    }

    public void Dispose() => Interlocked.CompareExchange(ref s_changed, null, changed);
}
