using HultUI.Core.Elements;
using G = global::Godot;

namespace HultUI.Godot;

/// <summary>
/// A HultUI element tree on a surface in the 3D world: a screen on a wall, a keypad, a sign over a door.
///
/// <code>
/// public partial class Terminal : HultUIPanel3D
/// {
///     public Terminal()
///     {
///         LayoutSize = new Vector2(480, 320);
///         TransparentBackground = false;
///         RootFactory = () => Button.New("Open the door").OnClick(_ => Open());
///     }
/// }
/// </code>
///
/// <para>The picture goes on the node's <c>Mesh</c>, by the mesh's texture coordinates: a flat <c>QuadMesh</c>, or a curved
/// screen. Without one the panel makes a flat one, a metre wide, that faces the node's +Z. The picture shines by itself, as a
/// screen does: no light or shadow changes it. It is the node's <c>MaterialOverride</c>, which is the panel's to set.</para>
///
/// <para>The mouse and a finger work it as they do a control, through the current camera, also when the game has caught the
/// mouse for a crosshair in the middle. A control on the screen comes before a panel, and a nearer panel before one
/// behind it. A press where HultUI has nothing is the game's. A game with a pointer of its own, such as a laser in virtual
/// reality, gives the panel the point with <see cref="Point"/>.</para>
///
/// <para>The keyboard and the gamepad work the panel that has the focus: after a click in it, or
/// <see cref="GrabFocus"/>.</para>
/// </summary>
/// <remarks>Everything here hangs on signals and on hidden child nodes, so a class derived from this one can override
/// <c>_Ready</c>, <c>_Process</c>, <c>_Input</c> and the rest without calling the base.</remarks>
public partial class HultUIPanel3D : G.MeshInstance3D
{
    // Under every layer a game shows controls on, or what is on the screen would not come first.
    private const int UnderAll = -1000;

    // What the panel hangs on may reach this far through it.
    private const float Slack = 0.02f;

    private static readonly List<HultUIPanel3D> InTree = [];
    private static bool? s_physicsElsewhere;

    private readonly HultUIPanelControl _control;
    private readonly G.VisibleOnScreenNotifier3D _notifier;
    private readonly G.CanvasLayer _layer;
    private G.Vector2 _layoutSize = new(800, 450);
    private float _pixelsPerUnit = 2f;
    private G.QuadMesh? _made;
    private G.Mesh? _shapeOf;
    private PanelShape? _shape;

    public HultUIPanel3D()
    {
        _control = new HultUIPanelControl(this);
        // It says so when it goes out of view, and before it has been in view nothing: a panel is drawn once at the start,
        // so that whoever turns to it sees it at once.
        _notifier = new G.VisibleOnScreenNotifier3D();
        _notifier.ScreenEntered += () => IsOutOfView = false;
        _notifier.ScreenExited += () => IsOutOfView = true;
        AddChild(_notifier, forceReadableName: false, InternalMode.Front);

        _layer = new G.CanvasLayer { Layer = UnderAll };
        _layer.AddChild(_control);
        _layer.TreeEntered += () => G.Callable.From(DrawNoLayer).CallDeferred();
        // On the notifier, where it is alone: Godot sorts all layers beside a node that comes or goes, and complains of one that
        // is not among those it draws.
        _notifier.AddChild(_layer);

        TreeEntered += OnTreeEntered;
        TreeExiting += OnTreeExiting;
        VisibilityChanged += ShowOrHide;
        ShowOrHide();
    }

    /// <inheritdoc cref="HultUIControl.RootFactory"/>
    public Func<Element>? RootFactory
    {
        get => _control.RootFactory;
        set => _control.RootFactory = value;
    }

    /// <summary>The HultUI window this panel is, for dialogs, focus and the rest; null until it is in the scene.</summary>
    public Window? Window => _control.Window;

    /// <inheritdoc cref="HultUIControl.Mounted"/>
    public event Action? Mounted
    {
        add => _control.Mounted += value;
        remove => _control.Mounted -= value;
    }

    /// <summary>
    /// The room the tree is laid out in, in HultUI's units: 800 by 450 unless set. How large that is in the world is the
    /// mesh's to say, so give it the mesh's proportions.
    /// </summary>
    public G.Vector2 LayoutSize
    {
        get => _layoutSize;
        set
        {
            _layoutSize = value.Max(G.Vector2.One);
            if (_made is not null) _made.Size = MadeSize;
        }
    }

    /// <summary>
    /// How many pixels of the picture one unit is, from 0.25 to 8; 2 unless set. More keeps text sharp for a player who
    /// stands close, and takes more memory: 800 by 450 units at 2 take 15 MB on the graphics card, and 22 with Vulkan.
    /// </summary>
    public float PixelsPerUnit
    {
        get => _pixelsPerUnit;
        set => _pixelsPerUnit = float.IsNaN(value) ? 2f : Math.Clamp(value, 0.25f, 8f);
    }

    /// <summary>
    /// Whether the world shows, and takes the clicks, where HultUI draws nothing. True unless set; false paints the theme's
    /// background over the whole mesh, and is the better one for a screen: Godot then draws it as a solid thing.
    /// </summary>
    public bool TransparentBackground
    {
        get => _control.TransparentBackground;
        set => _control.TransparentBackground = value;
    }

    /// <summary>The player's own zoom, from 0.5 to 3: larger draws the tree bigger and fits less on the panel.</summary>
    public float UserScale
    {
        get => _control.UserScale;
        set => _control.UserScale = value;
    }

    /// <summary>How far from the camera the mouse and a finger work the panel, in metres: any distance unless set. 0 is never,
    /// for a game that does it all with <see cref="Point"/>.</summary>
    public float Reach { get; set; } = float.PositiveInfinity;

    /// <summary>The physics layers whose bodies the mouse and a finger do not go through: the first unless set, and 0 for
    /// none. A wall without a body hides a panel from the player and not from the mouse.</summary>
    /// <remarks>Not looked at in a project that runs its 3D physics on a separate thread, where a control cannot ask.</remarks>
    public uint CollisionMask { get; set; } = 1;

    /// <summary>Whether the keyboard and the gamepad work this panel.</summary>
    public bool HasFocus() => _control.HasFocus();

    /// <summary>Gives the panel the keyboard and the gamepad, from whatever control has them.</summary>
    public void GrabFocus() => _control.GrabFocus();

    /// <summary>Gives them back to the game.</summary>
    public void ReleaseFocus() => _control.ReleaseFocus();

    // ──── a pointer of the game's ────

    /// <summary>Where on the panel a ray of the world's comes upon its front, in HultUI's units; null where it does not. While
    /// <see cref="Point"/> has something held it goes on past the edge, as a slider's knob is dragged. What may be in the way is
    /// the game's to know: <see cref="Reach"/> and <see cref="CollisionMask"/> are for the mouse.</summary>
    public G.Vector2? PointOn(G.Vector3 from, G.Vector3 direction) => IsInsideTree() ? _control.PointOn(new Ray(from, direction)) : null;

    /// <summary>
    /// A pointer of the game's own is at <paramref name="at"/>, or on no part of the panel. Call it in each frame, for the
    /// one panel or none that the pointer is on:
    /// <code>
    /// var at = panel.PointOn(hand.GlobalPosition, -hand.GlobalBasis.Z);
    /// if (panel.Point(at, pressed: trigger > 0.5f)) ShowDot(at);
    /// </code>
    /// </summary>
    /// <param name="at">In HultUI's units, as <see cref="PointOn"/> gives it.</param>
    /// <param name="pressed">Whether the pointer's button is down. It counts for the panel if it went down on it, and what it
    /// pressed is not clicked if it goes up elsewhere.</param>
    /// <returns>Whether HultUI has something there, or something held: the press is not the game's then.</returns>
    /// <remarks>For what else a pointer does, such as turning a wheel, there is <see cref="Window.SendInput"/>.</remarks>
    public bool Point(G.Vector2? at, bool pressed) => _control.PointAt(at, pressed);

    // ──── in the scene ────

    // The layer is there for the order of the input. Godot goes through each in every frame it draws: fifty empty ones take it
    // 0.7 ms in Compatibility. Deferred, for it sorts them first.
    private void DrawNoLayer()
    {
        if (IsInstanceValid(_layer) && _layer.IsInsideTree())
            G.RenderingServer.ViewportRemoveCanvas(_layer.GetViewport().GetViewportRid(), _layer.GetCanvas());
    }

    private void OnTreeEntered()
    {
        InTree.Add(this);
        ShowOrHide();
    }

    private void OnTreeExiting()
    {
        InTree.Remove(this);
        ForgetShape();
        ShowOrHide();
    }

    private void ShowOrHide() => _control.Visible = IsInsideTree() ? IsVisibleInTree() : Visible;

    /// <summary>No camera sees it, and one has.</summary>
    internal bool IsOutOfView { get; private set; }

    private G.Vector2 MadeSize => new(1, _layoutSize.Y / _layoutSize.X);

    /// <summary>There is a picture, and <paramref name="material"/> shows it.</summary>
    internal void Wear(G.Material material)
    {
        if (Mesh is null) Mesh = _made = new G.QuadMesh { Size = MadeSize };
        MaterialOverride = material;
        // Now and not at the first click: a mesh of the game's is read back from the graphics card.
        _ = Shape;
    }

    /// <summary>There is none any more: the game's mesh is as it was.</summary>
    internal void TakeOff()
    {
        MaterialOverride = null;
        if (_made is null) return;
        if (Mesh == _made) Mesh = null;
        _made = null;
    }

    // ──── where things are ────

    internal HultUIPanelControl Control => _control;

    /// <summary>In the world. <paramref name="Along"/> is a metre long, but for one the game gives.</summary>
    internal readonly record struct Ray(G.Vector3 From, G.Vector3 Along);

    private PanelShape? Shape
    {
        get
        {
            var mesh = Mesh;
            if (mesh != _shapeOf)
            {
                ForgetShape();
                _shapeOf = mesh;
                if (mesh is not null) mesh.Changed += MeshChanged;
            }
            if (_shape is null && mesh is not null)
            {
                _shape = PanelShape.Of(mesh);
                _notifier.Aabb = mesh.GetAabb();
            }
            return _shape;
        }
    }

    private void MeshChanged() => _shape = null;

    private void ForgetShape()
    {
        if (_shapeOf is not null && IsInstanceValid(_shapeOf)) _shapeOf.Changed -= MeshChanged;
        _shapeOf = null;
        _shape = null;
    }

    /// <summary>Once a frame.</summary>
    internal void KeepShape() => _ = Shape;

    // As it is drawn: between two steps of the physics, where the project has that on.
    private G.Transform3D Place => GetGlobalTransformInterpolated();

    private G.Camera3D? Camera =>
        GetViewport().GetCamera3D() is { } camera && (camera.CullMask & Layers) != 0 ? camera : null;

    /// <summary>What the player looks along through a point of the viewport.</summary>
    internal Ray? Look(G.Vector2 through) =>
        Camera is { } camera ? new Ray(camera.ProjectRayOrigin(through), camera.ProjectRayNormal(through)) : null;

    /// <summary>The same as the panel has it: another when either of them moves.</summary>
    internal Ray ToPanel(Ray ray)
    {
        var place = Place;
        if (place.Basis.Determinant() == 0) return default;     // scaled to nothing, which no ray meets
        var back = place.AffineInverse();
        return new Ray(back * ray.From, back.Basis * ray.Along);
    }

    internal PanelShape.Meeting? Meet(Ray ray)
    {
        var here = ToPanel(ray);
        return Shape?.Meet(here.From, here.Along);
    }

    internal PanelShape.Meeting? MeetBeyond(int triangle, Ray ray)
    {
        var here = ToPanel(ray);
        return Shape?.MeetBeyond(triangle, here.From, here.Along);
    }

    /// <summary>Whether something is between the player and the point that far along the ray.</summary>
    internal bool IsCovered(Ray ray, float far)
    {
        var world = GetWorld3D();
        foreach (var other in InTree)
            if (other != this && other.Meet(ray) is { } nearer && nearer.Far < far && other.GetWorld3D() == world
                && other._control.HasUiAt(nearer.On * other._layoutSize))
                return true;

        s_physicsElsewhere ??= G.ProjectSettings.GetSetting("physics/3d/run_on_separate_thread").AsBool();
        if (CollisionMask == 0 || s_physicsElsewhere == true || far <= Slack) return false;
        using var asked = G.PhysicsRayQueryParameters3D.Create(ray.From, ray.From + ray.Along * (far - Slack), CollisionMask);
        using var found = new G.PhysicsIntersectRayResult3D();
        return world.DirectSpaceState.IntersectRayInto(asked, found);
    }

    /// <summary>Where the player sees a point of the picture, in the viewport's units; null behind the camera.</summary>
    internal G.Vector2? OnScreen(G.Vector2 on)
    {
        if (Camera is not { } camera || Shape?.At(on) is not { } at) return null;
        at = Place * at;
        return camera.IsPositionBehind(at) ? null : camera.UnprojectPosition(at);
    }
}
