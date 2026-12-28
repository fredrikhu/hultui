using System.Diagnostics;
using HultUI.Core.Styling;
using G = global::Godot;

namespace HultUI.Godot;

/// <summary>
/// Owns the one HultUI <see cref="Application"/> of a game, and runs its frame once in each of Godot's.
///
/// <para>Most games touch only <see cref="Theme"/> and <see cref="IsTyping"/>: the first <see cref="HultUIControl"/> in the
/// scene starts the application, and it ends with the game. Changing scene keeps it.</para>
/// </summary>
/// <remarks>Everything here is for Godot's main thread, which is HultUI's UI thread. Work from another comes back with
/// <see cref="Application.InvokeOnMainThread"/>, or after an <c>await</c> in a handler.</remarks>
public static class HultUIApplicationHost
{
    private static readonly GodotWindowingPlatform Platform = new();
    private static readonly List<HultUIControl> Controls = [];
    private static readonly Stopwatch Clock = new();

    private static Application? _application;
    private static HultUIFrames? _frames;
    // For a control; in the 3D world, for a solid panel and a see-through one.
    private static readonly PictureShader?[] Shaders = new PictureShader?[3];
    private static G.ImageTexture? _white;
    private static GodotCard? _card;
    private static bool _cardAskedFor;
    private static Theme _theme = Theme.Dark;

    /// <summary>The running application, or null before the first <see cref="HultUIControl"/> is in the scene. It is there
    /// when <see cref="HultUIControl.RootFactory"/> runs: the place to register fonts. Its
    /// <see cref="Application.Quit"/> ends the game.</summary>
    public static Application? Application => _application;

    /// <summary>The theme of every control: <see cref="Theme.Dark"/> unless set, which can be before there is one.
    /// Its background shows only where <see cref="HultUIControl.TransparentBackground"/> is off.</summary>
    public static Theme Theme
    {
        get => _application?.Theme ?? _theme;
        set
        {
            _theme = value;
            if (_application is not null) _application.Theme = value;
        }
    }

    /// <summary>
    /// Whether to draw on the graphics card where HultUI can: in a game that Godot draws with Direct3D 12, Vulkan or OpenGL.
    /// With the first two it cannot when Godot draws on a thread of its own, with Vulkan not on a card with a single queue, as
    /// Intel's UHD Graphics 770 is, and with OpenGL not through ANGLE. True unless set, and it can be set at any time, by a
    /// setting of the game for instance, for a player whose card shows something wrong.
    ///
    /// <para>The controls look the same either way. On the card a moving one takes the game 0.2 ms a frame at any size, with
    /// OpenGL 0.4; in memory about 2 ms at 1080p and 10 at 4K. Graphics built into the processor take up to 1 ms at 1080p and
    /// 4 at 4K. It begins up to some seconds after the first control, when the shaders are made.</para>
    /// </summary>
    public static bool UseGraphicsCard { get; set; } = true;

    /// <summary>The card, once it can be drawn on.</summary>
    internal static GodotCard? Card => UseGraphicsCard && _card is { IsReady: true } ? _card : null;

    /// <summary>Whether <see cref="Card"/> may still come.</summary>
    internal static bool CardIsComing => UseGraphicsCard && _card is { IsReady: false, Failed: false };

    /// <summary>
    /// Whether the player is typing in a HultUI field. Ask it where the game polls: Godot sets
    /// <c>Input.IsActionPressed</c> before any control sees the key, so a player walks while writing a W.
    /// <code>if (!HultUIApplicationHost.IsTyping &amp;&amp; Input.IsActionPressed("walk")) …</code>
    /// </summary>
    /// <remarks>A game that takes its keys in <c>_UnhandledInput</c> does not need it: typed keys do not get there.</remarks>
    public static bool IsTyping
    {
        get
        {
            foreach (var control in Controls)
                if (control.IsTyping) return true;
            return false;
        }
    }

    internal static PictureShader CanvasShader => Shaders[0] ??= new PictureShader(PictureShader.Canvas);

    internal static PictureShader WorldShader(bool seeThrough) =>
        Shaders[seeThrough ? 2 : 1] ??= new PictureShader(PictureShader.InWorld(seeThrough));

    internal static G.ImageTexture White
    {
        get
        {
            if (_white is not null) return _white;
            using var white = G.Image.CreateEmpty(1, 1, false, G.Image.Format.Rgba8);
            white.Fill(G.Colors.White);
            return _white = G.ImageTexture.CreateFromImage(white);
        }
    }

    /// <summary>A window for <paramref name="control"/>, and the application if this is the first.</summary>
    internal static (Window Window, GodotPlatformWindow PlatformWindow) Mount(HultUIControl control)
    {
        var (width, height, _) = control.PixelSize();
        string title = control.Name;
        Platform.PendingControl = control;
        Window window;
        if (_application is null)
        {
            AccessibilityBridgeFactory.Platform = static window => (window.PlatformWindow as GodotPlatformWindow)?.Control.ShowToReaders(window);
            // The game's players are not developers: F11, F12 and Ctrl+Shift+I are the game's unless it asks for them.
            _application = new Application(Platform, title, width, height)
            {
                Theme = _theme, DevToolsHotkeysEnabled = false,
                // Between two scenes there may be no control.
                ExitMode = ExitMode.OnQuit,
            };
            window = _application.PrimaryWindow;
            Clock.Restart();
        }
        else
        {
            window = _application.CreateWindow(title, width, height);
        }
        Controls.Add(control);
        if (_frames is null)
        {
            _frames = new HultUIFrames();
            // The root is busy while a scene enters it.
            control.GetTree().Root.CallDeferred(G.Node.MethodName.AddChild, _frames);
        }
        return (window, Platform.TakeLastCreated());
    }

    internal static void Unmount(HultUIControl control) => Controls.Remove(control);

    internal static void RunFrame()
    {
        if (_application is not { } application) return;
        if (UseGraphicsCard && !_cardAskedFor)
        {
            _cardAskedFor = true;
            _card = GodotCard.Open();
        }
        _card?.Tidy();
        var card = Card;
        // By index: what runs in a frame may add a control to the scene, or free one.
        for (int i = 0; i < Controls.Count; i++) Controls[i].BeforeFrame(card);
        // Real time and not Godot's: with Engine.TimeScale at 0, the usual pause, a menu still has to move.
        var elapsed = Clock.Elapsed;
        Clock.Restart();
        for (int i = 0; i < Controls.Count; i++) Controls[i].RepeatGamepad(elapsed);
        try { application.RunFrame(elapsed); }
        finally { _card?.HandBack(); }
        for (int i = 0; i < Controls.Count; i++) Controls[i].AfterFrame();
        if (!application.IsRunning) _frames?.GetTree().Quit();
    }

    /// <summary>The game ends.</summary>
    internal static void Stop()
    {
        foreach (var control in Controls.ToArray()) control.Unmount();
        _application?.Dispose();
        _application = null;
        _card?.Dispose();
        _card = null;
        _cardAskedFor = false;
        foreach (var shader in Shaders) shader?.Dispose();
        Array.Clear(Shaders);
        _white?.Dispose();
        _white = null;
        _frames = null;
    }
}

/// <summary>The node that runs HultUI's frame. A child of the root and not of a scene, so it stays when the scene
/// changes and goes when the game ends.</summary>
internal sealed partial class HultUIFrames : G.Node
{
    public HultUIFrames()
    {
        Name = "HultUI";
        // Last, so what the game changes in its own _Process shows in the same frame; and also while the game is
        // paused, or a pause menu would stand still.
        ProcessPriority = int.MaxValue;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Process(double delta) => HultUIApplicationHost.RunFrame();

    public override void _ExitTree() => HultUIApplicationHost.Stop();
}
