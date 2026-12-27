using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace WasmHello;

/// <summary>What the page does for HultUI (wwwroot/main.js).</summary>
[SupportedOSPlatform("browser")]
internal static partial class Page
{
    [JSImport("setCursor", "main.js")] internal static partial void SetCursor(string css);
    [JSImport("setTitle", "main.js")] internal static partial void SetTitle(string title);
    [JSImport("startText", "main.js")] internal static partial void StartText(string kind);
    [JSImport("stopText", "main.js")] internal static partial void StopText();
    [JSImport("placeText", "main.js")] internal static partial void PlaceText(double x, double y, double height);
    [JSImport("writeClipboard", "main.js")] internal static partial void WriteClipboard(string text);
}

/// <summary>The page owns the loop: nothing to pump, wait for or wake.</summary>
[SupportedOSPlatform("browser")]
internal sealed class BrowserPlatform : IWindowingPlatform
{
    private readonly SkiaTextServices _text;
    private readonly bool _inMemory;

    /// <param name="fonts">A browser gives Skia no fonts, so every family name resolves to one of these.</param>
    /// <param name="inMemory">Draw in memory and touch no page: for <see cref="Bench"/>, which also runs on a desktop.</param>
    public BrowserPlatform(IEnumerable<SKTypeface> fonts, bool inMemory = false)
    {
        _text = new SkiaTextServices(SkiaFontCollection.Pinned([.. fonts]));
        _inMemory = inMemory;
    }

    /// <summary>The canvas, in its own pixels, before the window is made.</summary>
    internal (int Width, int Height, float Scale) Size { get; set; }

    internal BrowserWindow? Window { get; private set; }

    public IPlatformWindow CreateWindow(string title, int width, int height, WindowStyle style)
    {
        if (Window is not null) throw new InvalidOperationException("The page has one canvas.");
        return Window = new BrowserWindow(_text, Size, style, _inMemory) { Title = title };
    }

    public bool PumpEvents(Action<IPlatformWindow>? onWindowClose) => true;
    public void WaitForEvents(int timeoutMs) { }
    public void Wake() { }
    public TimeProvider TimeProvider => TimeProvider.System;
    public void Dispose() => _text.Dispose();
}

/// <summary>The canvas as a HultUI window.</summary>
[SupportedOSPlatform("browser")]
internal sealed class BrowserWindow : IPlatformWindow
{
    private int _width, _height;
    private float _pageScale, _userScale = 1f;
    private string _title = "";
    private readonly bool _inMemory;

    public BrowserWindow(SkiaTextServices text, (int Width, int Height, float Scale) size, WindowStyle style, bool inMemory)
    {
        Style = style;
        _inMemory = inMemory;
        (_width, _height, _pageScale) = size;
        // The page has made its WebGL context current already.
        Surface = inMemory ? new SkiaRasterRenderSurface(text) : new SkiaGLRenderSurface(static _ => 0, text);
        TextInputHost = inMemory ? new NoTextInput() : new BrowserTextInput();
        Surface.Resize(_width, _height, DisplayScale);
    }

    internal void Resize(int width, int height, float scale)
    {
        if (width == _width && height == _height && scale == _pageScale) return;
        (_width, _height, _pageScale) = (width, height, scale);
        ApplySize();
    }

    private void ApplySize()
    {
        Surface.Resize(_width, _height, DisplayScale);
        ResizePending = true;
        // The canvas is blank once its size is set, so this frame is never held back.
        LastResizeRenderTick = long.MinValue / 2;
    }

    internal void Send(InputEvent input) => InputReceived?.Invoke(input);

    internal BrowserClipboard PageClipboard { get; } = new();

    public IRenderSurface Surface { get; }
    public float LayoutWidth => _width / DisplayScale;
    public float LayoutHeight => _height / DisplayScale;
    public float DisplayScale => _pageScale * _userScale;

    public float UserScale
    {
        get => _userScale;
        set
        {
            value = Math.Clamp(value, 0.5f, 3f);
            if (value == _userScale) return;
            _userScale = value;
            ApplySize();
        }
    }

    public float RefreshRate => 0f;
    public string? WindowSystem => "browser";
    public WindowStyle Style { get; }
    public bool IsOpen { get; private set; } = true;
    public bool IsMaximized => false;

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            if (!_inMemory) Page.SetTitle(value);
        }
    }

    public IClipboard Clipboard => PageClipboard;
    public IFileDialogs FileDialogs { get; } = new NoFileDialogs();
    public ITextInputHost TextInputHost { get; }

    public event Action<InputEvent>? InputReceived;

    public bool ResizePending { get; set; }
    public long LastResizeRenderTick { get; set; }
    public bool ActivatedPending { get; set; }
    public bool DeactivatedPending { get; set; }
    public Action? LiveResizeFrame { get; set; }

    public void SetCursor(CursorType cursor)
    {
        if (!_inMemory) Page.SetCursor(Css(cursor));
    }

    private static string Css(CursorType cursor) => cursor switch
    {
        CursorType.Pointer => "pointer",
        CursorType.Text => "text",
        CursorType.Crosshair => "crosshair",
        CursorType.Move => "move",
        CursorType.ResizeNS => "ns-resize",
        CursorType.ResizeEW => "ew-resize",
        CursorType.ResizeNESW => "nesw-resize",
        CursorType.ResizeNWSE => "nwse-resize",
        CursorType.ColResize => "col-resize",
        CursorType.RowResize => "row-resize",
        CursorType.NotAllowed => "not-allowed",
        CursorType.Wait => "wait",
        CursorType.Progress => "progress",
        CursorType.None => "none",
        _ => "default",
    };

    // The browser shows what was drawn when the frame callback returns.
    public void SwapBuffers() { }
    public void MakeCurrent() { }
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
        Surface.Dispose();
    }
}

/// <summary>
/// HultUI reads the clipboard at once; a page may only do so later, and after asking. Ctrl+V needs neither: the
/// page's paste event carries the text, so the page puts it here and then sends the key (main.js).
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class BrowserClipboard : IClipboard
{
    private string? _text;

    /// <summary>What a paste event brought.</summary>
    internal void Pasted(string text) => _text = text;

    public string? GetText() => _text;

    public void SetText(string text)
    {
        _text = text;
        Page.WriteClipboard(text);
    }

    public bool HasFormat(string mimeType) => mimeType == ClipboardFormats.PlainText && _text is not null;

    public byte[]? GetData(string mimeType) =>
        HasFormat(mimeType) ? System.Text.Encoding.UTF8.GetBytes(_text!) : null;

    public void SetData(IReadOnlyDictionary<string, byte[]> data)
    {
        if (data.TryGetValue(ClipboardFormats.PlainText, out var text)) SetText(System.Text.Encoding.UTF8.GetString(text));
    }

    public void Clear() => SetText("");
}

/// <summary>A hidden text field of the page has the keyboard while a HultUI field does, which is what brings the
/// input method and, on a phone, the on-screen keyboard.</summary>
[SupportedOSPlatform("browser")]
internal sealed class BrowserTextInput : ITextInputHost
{
    public void StartTextInput() => StartTextInput(TextInputKind.Text);
    public void StartTextInput(TextInputKind kind) => Page.StartText(kind.ToString());
    public void StopTextInput() => Page.StopText();
    public void SetInputArea(Rect caretRect, int cursorOffset) =>
        Page.PlaceText(caretRect.X + cursorOffset, caretRect.Y, caretRect.Height);
    public void ClearComposition() { }
}

internal sealed class NoTextInput : ITextInputHost
{
    public void StartTextInput() { }
    public void StopTextInput() { }
    public void SetInputArea(Rect caretRect, int cursorOffset) { }
    public void ClearComposition() { }
}

internal sealed class NoFileDialogs : IFileDialogs
{
    public bool IsAvailable => false;

    public Task<string?> OpenFolderAsync(string? initialDirectory, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);

    public Task<string?> OpenFileAsync(string? initialDirectory, IReadOnlyList<FileDialogFilter>? filters,
        CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<string>> OpenFilesAsync(string? initialDirectory, IReadOnlyList<FileDialogFilter>? filters,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<string?> SaveFileAsync(string suggestedFileName, string? initialDirectory,
        IReadOnlyList<FileDialogFilter>? filters, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}
