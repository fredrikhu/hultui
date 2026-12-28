using HultUI.Core.Platform;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace HultUI.Godot;

/// <summary>
/// HultUI's windowing layer with Godot as the owner of the loop and of every window: there is nothing to pump or to
/// wait for, and a HultUI window is a <see cref="HultUIControl"/>.
/// </summary>
internal sealed class GodotWindowingPlatform : IWindowingPlatform, IAppFonts
{
    // One for every control: fonts are found once, and measured text is kept once.
    private SkiaTextServices? _text;
    private readonly List<SKTypeface> _appFonts = [];
    private GodotPlatformWindow? _lastCreated;

    /// <summary>The control the next window belongs to: <c>Application.CreateWindow</c> has no way to say.</summary>
    internal HultUIControl? PendingControl { get; set; }

    /// <summary>The window <see cref="CreateWindow"/> made last, once.</summary>
    internal GodotPlatformWindow TakeLastCreated()
    {
        var created = _lastCreated ?? throw new InvalidOperationException("No window was created.");
        _lastCreated = null;
        return created;
    }

    public IPlatformWindow CreateWindow(string title, int width, int height, WindowStyle style)
    {
        var control = PendingControl ?? throw new InvalidOperationException(
            "In Godot a HultUI window is a HultUIControl: add one to the scene instead of calling Application.CreateWindow. "
            + "The element inspector, which opens a window of its own, is not available.");
        PendingControl = null;
        return _lastCreated = new GodotPlatformWindow(control, TextServices(), style) { Title = title };
    }

    private SkiaTextServices TextServices()
    {
        if (_text is not null) return _text;
        _text = new SkiaTextServices();
        foreach (var face in _appFonts) _text.Register(face);
        return _text;
    }

    /// <inheritdoc/>
    public void RegisterFont(Stream font)
    {
        var face = SkiaFontCollection.Read(font);
        _appFonts.Add(face);
        _text?.Register(face);
    }

    public bool PumpEvents(Action<IPlatformWindow>? onWindowClose) => true;

    public void WaitForEvents(int timeoutMs) { }

    /// <summary>Nothing to wake: Godot runs a frame every time it draws one of its own.</summary>
    public void Wake() { }

    public TimeProvider TimeProvider => TimeProvider.System;

    public void Dispose()
    {
        _text?.Dispose();
        _text = null;
    }
}
