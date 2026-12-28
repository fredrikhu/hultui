using System.Diagnostics;
using Godot;
using Theme = HultUI.Core.Styling.Theme;

namespace GodotHello;

/// <summary>The one HultUI application of the game, and the node that runs its frame once in each of Godot's.</summary>
public partial class HultUIHost : Node
{
    private static readonly GodotPlatform Platform = new();
    private static readonly List<HultUIControl> Controls = [];
    private static HultUI.Application? _application;
    private static HultUIHost? _node;

    /// <summary>Theme.Dark over a see-through ground: what HultUI does not draw on is the game.</summary>
    public static Theme GameTheme { get; } = new()
    {
        TextColor = Theme.Dark.TextColor,
        Background = HultUI.Core.Primitives.Color.Transparent,
        Surface = Theme.Dark.Surface,
        SurfaceVariant = Theme.Dark.SurfaceVariant,
        Primary = Theme.Dark.Primary,
        Secondary = Theme.Dark.Secondary,
        SecondaryText = Theme.Dark.SecondaryText,
        Border = Theme.Dark.Border,
        Danger = Theme.Dark.Danger,
        FocusRing = Theme.Dark.FocusRing,
    };

    public static HultUI.Application Application => _application ?? throw new InvalidOperationException("No control yet.");

    /// <summary>Every frame draws, changed or not. For measuring only.</summary>
    public static bool ForceRender { get; set; }

    /// <summary>Draws, but hands nothing to Godot. For measuring only.</summary>
    public static bool SkipUpload { get; set; }

    public static double LastFrameMs { get; private set; }
    /// <summary>What each of the first frames that drew took, and the slowest since it was last set to 0.</summary>
    public static List<double> FirstFrames { get; } = [];
    public static double SlowestFrameMs { get; set; }

    public static bool LastFrameDrew { get; private set; }
    public static int ControlCount => Controls.Count;

    internal static (HultUI.Window, GodotPlatformWindow) Mount(HultUIControl control)
    {
        Platform.Pending = control;
        var (w, h, _) = control.PixelSize();
        HultUI.Window window;
        if (_application is null)
        {
            _application = new HultUI.Application(Platform, control.Name, w, h) { Theme = GameTheme };
            window = _application.PrimaryWindow;
        }
        else window = _application.CreateWindow(control.Name, w, h);
        Controls.Add(control);
        if (_node is null)
        {
            // Last in the frame, so what the game changes in its own _Process shows in the same one.
            _node = new HultUIHost { Name = "HultUIHost", ProcessPriority = int.MaxValue, ProcessMode = ProcessModeEnum.Always };
            control.GetTree().Root.CallDeferred(Node.MethodName.AddChild, _node);
        }
        OpenGLCard.Shared?.EndAll();
        return (window, Platform.LastCreated!);
    }

    internal static void Unmount(HultUIControl control) => Controls.Remove(control);

    public override void _Process(double delta)
    {
        Direct3DSurface.FreeOld();
        OpenGLCard.Shared?.NewFrame();
        if (_application is not { } app) return;
        for (int i = 0; i < Controls.Count; i++) Controls[i].BeforeFrame();
        long start = Stopwatch.GetTimestamp();
        LastFrameDrew = app.RunFrame(TimeSpan.FromSeconds(delta), ForceRender);
        OpenGLCard.Shared?.EndAll();
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (LastFrameDrew && FirstFrames.Count < 6) FirstFrames.Add(LastFrameMs);
        SlowestFrameMs = Math.Max(SlowestFrameMs, LastFrameMs);
        if (SkipUpload) return;
        for (int i = 0; i < Controls.Count; i++) Controls[i].AfterFrame();
    }

    // The node goes with the game (it is a child of the root, not of a scene), and the application with it.
    public override void _ExitTree()
    {
        _application?.Dispose();
        _application = null;
        _node = null;
    }
}
