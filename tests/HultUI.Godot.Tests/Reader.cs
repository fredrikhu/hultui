using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Godot.Accessibility;
using HultUI.Headless;
using G = global::Godot;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace HultUI.Godot.Tests;

/// <summary>A window with no display, and a reader that has it through the bridge, as in a game: HultUI's frame, then
/// Godot's.</summary>
internal sealed class Reader : IDisposable
{
    public HeadlessSession Session { get; }
    public FakeGodot Godot { get; }
    public GodotAccessibilityBridge Bridge { get; }
    public float Scale { get; set; } = 1;
    private long _now;

    public Reader(Element root, int width = 400, int height = 300, bool listens = true, bool onLinux = false)
    {
        Godot = new FakeGodot { ThroughAtSpi = onLinux };
        Session = HeadlessSession.Create(width, height);
        Session.Window.SetRoot(root);
        Session.PumpFrame();
        Bridge = new GodotAccessibilityBridge(Godot, Session.Window.InstallActionRouter(), Session.Window.Window.ForgetAccessibilityTree);
        Session.Window.InstallAccessibilityBridge(Bridge);
        if (!listens) return;
        // Godot asks a node that enters the scene.
        Godot.QueueUpdate();
        Frame();
        Frame();
    }

    /// <summary>Long enough for what HultUI holds back while things move.</summary>
    public void Frame(int ms = 200)
    {
        _now += ms;
        Bridge.Tick(_now, G.Transform2D.Identity.Scaled(new G.Vector2(Scale, Scale)));
        Session.PumpFrame(TimeSpan.FromMilliseconds(ms));
        if (Godot.IsListening) Godot.Flush(Bridge);
    }

    public string Read() => Godot.Read();

    /// <summary>Where a reader draws its frame around an element, in the control.</summary>
    public Rect BoxOf(string says)
    {
        var rid = Godot.Find(says).Rid;
        var box = Godot.Tree[rid].Node!.Bounds;
        for (G.Rid? at = rid; at is { } a; at = ParentOf(a))
        {
            var told = Godot.Tree[a];
            box = box.Translate(-(told.Node?.Scroll.X ?? 0), -(told.Node?.Scroll.Y ?? 0));
            box = new Rect(box.X * told.Scale, box.Y * told.Scale, box.Width * told.Scale, box.Height * told.Scale);
        }
        return box;
    }

    private G.Rid? ParentOf(G.Rid rid)
    {
        foreach (var (parent, told) in Godot.Tree)
            if (told.Children.Contains(rid)) return parent;
        return null;
    }

    public void Dispose()
    {
        // Whether anybody reads is the process's.
        Bridge.Stop();
        Session.Dispose();
    }
}
