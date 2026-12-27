using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;

namespace GodotHello;

/// <summary>HultUI's windowing layer with Godot as the owner of the loop and of every window.</summary>
internal sealed class GodotPlatform : IWindowingPlatform
{
    private SkiaTextServices? _text;

    /// <summary>The control the next window belongs to (HultUI.WinForms hands it over the same way).</summary>
    public HultUIControl? Pending { get; set; }

    public GodotPlatformWindow? LastCreated { get; private set; }

    public IPlatformWindow CreateWindow(string title, int width, int height, WindowStyle style)
    {
        var control = Pending ?? throw new InvalidOperationException("A HultUI window in Godot belongs to a HultUIControl.");
        Pending = null;
        return LastCreated = new GodotPlatformWindow(control, _text ??= new SkiaTextServices()) { Title = title };
    }

    public bool PumpEvents(Action<IPlatformWindow>? onWindowClose) => true;
    public void WaitForEvents(int timeoutMs) { }
    public void Wake() { }
    public TimeProvider TimeProvider => TimeProvider.System;

    public void Dispose()
    {
        _text?.Dispose();
        _text = null;
    }
}

/// <summary>One control's surface: Skia draws into memory, and the control hands the bytes to Godot.</summary>
internal sealed class GodotPlatformWindow : IPlatformWindow
{
    private readonly HultUIControl _control;

    public GodotPlatformWindow(HultUIControl control, SkiaTextServices text)
    {
        _control = control;
        if (control.Route == UploadRoute.Gpu) Painter = CardSurface.Create(text);
        Raster = new SkiaRasterRenderSurface(text);
        var (w, h, scale) = control.PixelSize();
        PixelWidth = w;
        PixelHeight = h;
        DisplayScale = scale;
        Surface.Resize(w, h, scale);
        TextInputHost = new GodotTextInput(control);
    }

    /// <summary>Draws where there is no <see cref="Painter"/>.</summary>
    public SkiaRasterRenderSurface Raster { get; }

    /// <summary>Paints with the graphics card, where the route asks for it and Godot runs on Direct3D 12 or OpenGL.</summary>
    public CardSurface? Painter { get; }

    /// <summary>How opaque the picture is at a pixel. With the graphics card this waits for it to answer.</summary>
    public unsafe byte AlphaAt(int x, int y)
    {
        x = Math.Clamp(x, 0, PixelWidth - 1);
        y = Math.Clamp(y, 0, PixelHeight - 1);
        if (Painter is not null) return Painter.ReadPixels(x, y, 1, 1)[3];
        return Raster.PeekPixels(out nint pixels, out int stride) ? ((byte*)pixels)[y * stride + x * 4 + 3] : (byte)0;
    }

    /// <summary>The whole picture as BGRA, whoever drew it. For the probes.</summary>
    public unsafe byte[] ReadPicture()
    {
        if (Painter is null)
        {
            Raster.PeekPixels(out nint pixels, out int stride);
            return new ReadOnlySpan<byte>((void*)pixels, stride * PixelHeight).ToArray();
        }
        byte[] read = Painter.ReadPixels(0, 0, PixelWidth, PixelHeight);
        for (int i = 0; i < read.Length; i += 4) (read[i], read[i + 2]) = (read[i + 2], read[i]);
        return read;
    }

    public int PixelWidth { get; private set; }
    public int PixelHeight { get; private set; }

    /// <summary>Drawn since the control last uploaded.</summary>
    public bool Drawn { get; set; }

    public bool Resize(int w, int h, float scale)
    {
        if (w == PixelWidth && h == PixelHeight && MathF.Abs(scale - DisplayScale) < 0.001f) return false;
        PixelWidth = w;
        PixelHeight = h;
        DisplayScale = scale;
        if (Painter is not null) _control.BeforePainterResize();
        Surface.Resize(w, h, scale);
        ResizePending = true;
        return true;
    }

    public void Send(InputEvent e) => InputReceived?.Invoke(e);
    public event Action<InputEvent>? InputReceived;

    public IRenderSurface Surface => Painter is null ? Raster : Painter;
    public float LayoutWidth => PixelWidth / (DisplayScale * UserScale);
    public float LayoutHeight => PixelHeight / (DisplayScale * UserScale);
    public float DisplayScale { get; private set; }
    public float UserScale { get; set; } = 1f;
    public float RefreshRate => 0f;
    public string? WindowSystem => "godot";
    public WindowStyle Style => WindowStyle.Default;
    public bool IsOpen { get; private set; } = true;
    public bool IsMaximized => false;
    public string Title { get; set; } = "";
    public IClipboard Clipboard { get; } = new GodotClipboard();
    public IFileDialogs FileDialogs { get; } = new NoFileDialogs();
    public ITextInputHost TextInputHost { get; }
    public GodotTextInput TextInput => (GodotTextInput)TextInputHost;
    public bool ResizePending { get; set; }
    public long LastResizeRenderTick { get; set; }
    public bool ActivatedPending { get; set; }
    public Action? LiveResizeFrame { get; set; }

    public void SwapBuffers() => Drawn = true;
    public void SetCursor(CursorType cursor) => _control.ShowCursor(cursor);
    public void MakeCurrent() => Painter?.Begin();
    public void EnsureShown() { }
    public void Close() => IsOpen = false;
    public void Minimize() { }
    public void Maximize() { }
    public void Restore() { }
    public void Raise() { }
    public void SetMinimumSize(int layoutWidth, int layoutHeight) { }
    public void SetIcon(int width, int height, ReadOnlySpan<byte> rgbaPixels) { }

    public void Dispose()
    {
        IsOpen = false;
        Painter?.Dispose();
        Raster.Dispose();
    }
}

/// <summary>Where the caret is and whether text is being typed, for Godot's IME calls.</summary>
internal sealed class GodotTextInput(HultUIControl control) : ITextInputHost
{
    /// <summary>A text field has the keyboard: a key that types belongs to HultUI.</summary>
    public bool Active { get; private set; }

    public void StartTextInput()
    {
        Active = true;
        control.SetIme(true);
    }

    public void StopTextInput()
    {
        Active = false;
        control.SetIme(false);
    }

    public void SetInputArea(Rect caretRect, int cursorOffset) => control.SetImeCaret(caretRect);
    public void ClearComposition() { }
}

internal sealed class GodotClipboard : IClipboard
{
    public string? GetText() => Godot.DisplayServer.ClipboardHas() ? Godot.DisplayServer.ClipboardGet() : null;
    public void SetText(string text) => Godot.DisplayServer.ClipboardSet(text);
    public bool HasFormat(string mimeType) => mimeType == ClipboardFormats.PlainText && Godot.DisplayServer.ClipboardHas();
    public byte[]? GetData(string mimeType) =>
        HasFormat(mimeType) ? System.Text.Encoding.UTF8.GetBytes(Godot.DisplayServer.ClipboardGet()) : null;

    public void SetData(IReadOnlyDictionary<string, byte[]> data)
    {
        if (data.TryGetValue(ClipboardFormats.PlainText, out var text)) SetText(System.Text.Encoding.UTF8.GetString(text));
    }

    public void Clear() => Godot.DisplayServer.ClipboardSet("");
}

/// <summary>The spike opens no files; DisplayServer.FileDialogShow is phase 2's.</summary>
internal sealed class NoFileDialogs : IFileDialogs
{
    public bool IsAvailable => false;
    public Task<string?> OpenFolderAsync(string? i, CancellationToken c) => Task.FromResult<string?>(null);
    public Task<string?> OpenFileAsync(string? i, IReadOnlyList<FileDialogFilter>? f, CancellationToken c) => Task.FromResult<string?>(null);
    public Task<IReadOnlyList<string>> OpenFilesAsync(string? i, IReadOnlyList<FileDialogFilter>? f, CancellationToken c) =>
        Task.FromResult<IReadOnlyList<string>>([]);
    public Task<string?> SaveFileAsync(string s, string? i, IReadOnlyList<FileDialogFilter>? f, CancellationToken c) =>
        Task.FromResult<string?>(null);
}
