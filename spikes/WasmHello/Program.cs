using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using HultUI;
using HultUI.Core.Events;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using HultUI.Samples.Fluent;
using SkiaSharp;

namespace WasmHello;

/// <summary>What the page calls. It owns the loop: <see cref="Frame"/> runs from requestAnimationFrame.</summary>
[SupportedOSPlatform("browser")]
internal static partial class Host
{
    private static readonly List<SKTypeface> Fonts = [];
    private static BrowserPlatform? _platform;
    private static Application? _app;

    private static BrowserWindow Window => _platform!.Window!;

    // Nothing to do until the page has its fonts and its WebGL context.
    private static void Main() { }

    [JSExport]
    internal static void AddFont(byte[] file)
    {
        using var stream = new MemoryStream(file);
        Fonts.Add(SkiaFontCollection.Read(stream));
    }

    /// <param name="show">"list" for the long list; anything else is the Fluent sample.</param>
    [JSExport]
    internal static void Start(int width, int height, double scale, string show)
    {
        _platform = new BrowserPlatform(Fonts) { Size = (width, height, (float)scale) };
        _app = new Application(_platform, "HultUI in a browser", width, height, WindowStyle.Borderless);
        if (show == "list") _app.SetRoot(ListPage.Make());
        else _app.SetRoot(new FluentApp(_app, _app.PrimaryWindow).Mount());
    }

    /// <summary>One frame; whether it drew.</summary>
    [JSExport]
    internal static bool Frame(double milliseconds, bool force) =>
        _app!.RunFrame(TimeSpan.FromMilliseconds(milliseconds), force);

    [JSExport]
    internal static void Resize(int width, int height, double scale) => Window.Resize(width, height, (float)scale);

    [JSExport]
    internal static void PointerMove(double x, double y, double dx, double dy, int modifiers) =>
        Window.Send(new InputEvent.MouseMoveInput((float)x, (float)y, (float)dx, (float)dy, (KeyModifiers)modifiers));

    /// <param name="button">As the browser counts: left, middle, right, back, forward. HultUI leaves 3 out.</param>
    [JSExport]
    internal static void PointerButton(double x, double y, int button, bool down, int modifiers) =>
        Window.Send(new InputEvent.MouseButtonInput((float)x, (float)y, button >= 3 ? button + 1 : button, down, (KeyModifiers)modifiers));

    [JSExport]
    internal static void PointerLeft() => Window.Send(new InputEvent.PointerLeftWindowInput());

    [JSExport]
    internal static void Wheel(double x, double y, double dx, double dy, int modifiers) =>
        Window.Send(new InputEvent.MouseWheelInput((float)x, (float)y, (float)dx, (float)dy, (KeyModifiers)modifiers));

    /// <param name="phase">0 down, 1 moved, 2 up, 3 taken by the browser.</param>
    [JSExport]
    internal static void Touch(int finger, int phase, double x, double y, int modifiers) =>
        Window.Send(new InputEvent.TouchInput(finger, phase switch
        {
            0 => TouchPhase.Down,
            1 => TouchPhase.Move,
            2 => TouchPhase.Up,
            _ => TouchPhase.Cancel,
        }, (float)x, (float)y, (KeyModifiers)modifiers));

    /// <param name="code">The key's place, as the browser names it: "KeyA".</param>
    /// <param name="key">What it types on the layout: "a", or a name such as "Enter".</param>
    [JSExport]
    internal static void Key(string code, string key, bool down, bool repeat, int modifiers) =>
        Window.Send(new InputEvent.KeyInput(BrowserKeys.ToKeyCode(code), (KeyModifiers)modifiers, down, repeat,
            LayoutKey: key.Length == 1 ? char.ToLowerInvariant(key[0]) : 0));

    [JSExport]
    internal static void TextTyped(string text) => Window.Send(new InputEvent.TextInputInput(text));

    /// <summary>What the input method is composing; empty when it is done.</summary>
    [JSExport]
    internal static void TextComposing(string text) => Window.Send(new InputEvent.TextEditingInput(text, text.Length, 0));

    [JSExport]
    internal static void Pasted(string text) => Window.PageClipboard.Pasted(text);

    [JSExport]
    internal static string Measure() => Bench.Run(Fonts);
}
