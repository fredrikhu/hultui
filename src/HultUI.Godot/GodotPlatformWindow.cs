using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;

namespace HultUI.Godot;

/// <summary>One control's surface: Skia draws into memory, and the control hands what changed to Godot.</summary>
/// <remarks>It is not an <see cref="IWin32WindowHandle"/> on purpose. The handle would be Godot's window, whose messages
/// HultUI's screen reader bridge would then answer in place of Godot's own.</remarks>
internal sealed class GodotPlatformWindow : IPlatformWindow
{
    private readonly HultUIControl _control;
    private float _godotScale;
    private float _userScale;
    private bool _disposed;

    public GodotPlatformWindow(HultUIControl control, SkiaTextServices text, WindowStyle style)
    {
        _control = control;
        Style = style;
        _userScale = control.UserScale;
        Raster = new SkiaRasterRenderSurface(text);
        TextInput = new GodotTextInput(control);
        (PixelWidth, PixelHeight, _godotScale) = control.PixelSize();
        Raster.Resize(PixelWidth, PixelHeight, DisplayScale);
    }

    internal SkiaRasterRenderSurface Raster { get; }

    internal GodotTextInput TextInput { get; }

    internal int PixelWidth { get; private set; }

    internal int PixelHeight { get; private set; }

    /// <summary>Set by a frame, cleared by the control when it has handed the picture over.</summary>
    internal bool Drawn { get; set; }

    /// <summary>Takes the control's size in pixels of Godot's picture, and how many of them one of its units is.</summary>
    internal void Resize(int width, int height, float scale)
    {
        if (_disposed || (width == PixelWidth && height == PixelHeight && MathF.Abs(scale - _godotScale) < 0.0001f)) return;
        PixelWidth = width;
        PixelHeight = height;
        _godotScale = scale;
        Raster.Resize(width, height, DisplayScale);
        ResizePending = true;
    }

    // ──── IPlatformWindow ────

    public IRenderSurface Surface => Raster;
    public float LayoutWidth => PixelWidth / DisplayScale;
    public float LayoutHeight => PixelHeight / DisplayScale;
    public float DisplayScale => _godotScale * _userScale;

    /// <inheritdoc/>
    public float UserScale
    {
        get => _userScale;
        set
        {
            value = HultUIControl.ClampUserScale(value);
            if (MathF.Abs(value - _userScale) < 0.0001f || _disposed) return;
            _userScale = value;
            Raster.Resize(PixelWidth, PixelHeight, DisplayScale);
            ResizePending = true;
        }
    }

    /// <summary>Not known, and not needed: Godot's own loop paces the frames.</summary>
    public float RefreshRate => 0f;

    public string? WindowSystem => "godot";
    public WindowStyle Style { get; }
    public bool IsOpen { get; private set; } = true;
    public bool IsMaximized => false;

    /// <summary>Kept, and shown nowhere: a control has no caption.</summary>
    public string Title { get; set; } = "";

    /// <summary>Nobody can see the control: it, or something it is in, is invisible, or it is not in the scene.</summary>
    public bool IsHidden { get; private set; }

    public void Hide()
    {
        IsHidden = true;
        _control.HiddenByHultUI();
    }

    public void Show()
    {
        _control.ShownByHultUI();
        IsHidden = !_control.CanBeSeen;
    }

    public IClipboard Clipboard { get; } = new GodotClipboard();
    public IFileDialogs FileDialogs => _dialogs ??= new GodotFileDialogs(_control);
    private GodotFileDialogs? _dialogs;
    public ITextInputHost TextInputHost => TextInput;

    /// <summary>Never raised: the control sends its input through <see cref="Window.SendInput"/>, which says whether it
    /// was used.</summary>
    public event Action<InputEvent>? InputReceived { add { } remove { } }

    public bool ResizePending { get; set; }
    public long LastResizeRenderTick { get; set; }
    public bool ActivatedPending { get; set; }
    public bool DeactivatedPending { get; set; }
    public Action? LiveResizeFrame { get; set; }

    public void SwapBuffers() => Drawn = true;
    public void SetCursor(CursorType cursor) => _control.ShowCursor(cursor);

    /// <summary>Nothing: what it returns is printed for each window, and a game's output is the game's.</summary>
    public string? DescribeGraphics() => null;


    public void Close()
    {
        // Closed again, its control may have another window by now.
        if (!IsOpen) return;
        IsOpen = false;
        _control.LetGo();
    }

    // Godot owns the window, and what it looks like is the game's to decide.
    public void MakeCurrent() { }
    public void EnsureShown() { }
    public void Minimize() { }
    public void Maximize() { }
    public void Restore() { }
    public void Raise() { }
    public void SetMinimumSize(int layoutWidth, int layoutHeight) { }
    public void SetIcon(int width, int height, ReadOnlySpan<byte> rgbaPixels) { }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsOpen = false;
        Raster.Dispose();
    }
}
