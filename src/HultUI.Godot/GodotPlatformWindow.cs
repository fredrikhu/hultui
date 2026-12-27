using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;

namespace HultUI.Godot;

/// <summary>One control's surface: Skia draws on the graphics card or in memory, and the control hands the picture to
/// Godot.</summary>
/// <remarks>It is not an <see cref="IWin32WindowHandle"/> on purpose. The handle would be Godot's window, whose messages
/// HultUI's screen reader bridge would then answer in place of Godot's own.</remarks>
internal sealed class GodotPlatformWindow : IPlatformWindow
{
    private readonly HultUIControl _control;
    private readonly SkiaTextServices _text;
    private float _godotScale;
    private float _userScale;
    private bool _disposed;

    public GodotPlatformWindow(HultUIControl control, SkiaTextServices text, WindowStyle style)
    {
        _control = control;
        _text = text;
        Style = style;
        _userScale = control.UserScale;
        Surface = new SkiaRasterRenderSurface(text);
        TextInput = new GodotTextInput(control);
        (PixelWidth, PixelHeight, _godotScale) = control.PixelSize();
        Surface.Resize(PixelWidth, PixelHeight, DisplayScale);
    }

    internal HultUIControl Control => _control;

    /// <summary>The card it is drawn on, or null: in memory.</summary>
    internal GodotCard? Card { get; private set; }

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
        ResizeSurface();
    }

    private void ResizeSurface()
    {
        try
        {
            Surface.Resize(PixelWidth, PixelHeight, DisplayScale);
        }
        catch (Exception e) when (Card is not null)
        {
            Card.GiveUp(e);
            DrawOn(null);
        }
        ResizePending = true;
    }

    /// <summary>Draws on <paramref name="card"/> from the next frame on, or in memory. That frame draws everything.</summary>
    internal void DrawOn(GodotCard? card)
    {
        if (_disposed || card == Card) return;
        IRenderSurface next;
        try
        {
            next = card is null ? new SkiaRasterRenderSurface(_text) : card.NewSurface(_text);
        }
        catch (Exception e) when (card is not null)
        {
            card.GiveUp(e);
            return;
        }
        Card = card;
        Surface.Dispose();
        Surface = next;
        ResizeSurface();
    }

    // ──── IPlatformWindow ────

    public IRenderSurface Surface { get; private set; }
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
            ResizeSurface();
        }
    }

    /// <summary>Not known, and not needed: Godot's own loop paces the frames.</summary>
    public float RefreshRate => 0f;

    public string? WindowSystem => "godot";
    public WindowStyle Style { get; }
    public bool IsOpen { get; private set; } = true;
    public bool IsMaximized => false;

    /// <summary>As good as: nothing is drawn until it is back in view, and its menus stay open.</summary>
    public bool IsMinimized => _control.IsOutOfView;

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
        Surface.Dispose();
    }
}
