using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Rendering.Skia;
using G = global::Godot;

namespace HultUI.Godot;

/// <summary>
/// A Godot control that shows a HultUI element tree over the game.
///
/// <code>
/// public partial class PauseMenu : HultUIControl
/// {
///     public PauseMenu()
///     {
///         ProcessMode = ProcessModeEnum.Always;   // Godot gives a paused control no input
///         RootFactory = () => Button.New("Resume").OnClick(_ => GetTree().Paused = false);
///     }
/// }
/// </code>
///
/// <para>It is a control like any other: containers size it, <c>Visible</c>, <c>Modulate</c> and a camera act on it, and
/// it has its place in Godot's focus order. What HultUI draws nothing on is the game's, picture and clicks both. One that
/// fills the screen for the whole UI is better than many small ones: a menu or a dialog cannot leave its control.</para>
///
/// <para>A gamepad plays it by the project's <c>ui_</c> actions, as it does Godot's controls. The D-pad and the left stick
/// move the focus. A and B are Enter and Escape, unless the project has buttons of its own for <c>ui_accept</c> and
/// <c>ui_cancel</c>. The game says where the player begins, as with a menu of Godot's: call <c>GrabFocus</c> when it shows
/// the control.</para>
///
/// <para>The tree is built when the control first enters the scene. It is kept, with what the player typed in it, while
/// the control is out of the scene, and let go of when the control is freed.</para>
/// </summary>
/// <remarks>Everything here hangs on signals and on a hidden child node, so a class derived from this one can override
/// <c>_Ready</c>, <c>_Process</c>, <c>_Input</c> and the rest without calling the base.</remarks>
public partial class HultUIControl : G.Control
{
    private readonly HultUIControlEvents _events;
    private Window? _window;
    private GodotPlatformWindow? _platform;
    private GodotPicture? _picture;
    private Func<Element>? _rootFactory;
    private float _userScale = 1f;
    private bool _transparentBackground = true;
    private bool _showing;      // this class hides or shows the window, not the app

    public HultUIControl()
    {
        FocusMode = FocusModeEnum.All;
        _events = new HultUIControlEvents(this);
        AddChild(_events, forceReadableName: false, InternalMode.Front);
        TreeEntered += OnTreeEntered;
        TreeExiting += OnTreeExiting;
        VisibilityChanged += ShowOrHide;
        FocusEntered += OnFocusEntered;
        FocusExited += OnFocusExited;
        MouseEntered += OnMouseEntered;
        MouseExited += OnMouseExited;
        GuiInput += OnGuiInput;
    }

    /// <summary>Builds the element tree to show. Set it in the constructor, in <c>_EnterTree</c> or in <c>_Ready</c>;
    /// without it the control is empty.</summary>
    /// <remarks>A factory rather than an element, so the tree is built when there is an application for it, on Godot's main
    /// thread.</remarks>
    public Func<Element>? RootFactory
    {
        get => _rootFactory;
        set
        {
            _rootFactory = value;
            if (IsInsideTree()) Mount();
        }
    }

    /// <summary>The HultUI window this control is, for dialogs, focus and the rest; null until it is in the scene.</summary>
    /// <remarks>Its <see cref="Window.ArrowKeysMoveFocus"/> is the control's to set: on while the player uses the
    /// gamepad.</remarks>
    public Window? Window => _window;

    /// <summary>Raised when the tree is built and <see cref="Window"/> is there.</summary>
    public event Action? Mounted;

    /// <summary>
    /// Whether the game shows, and takes the clicks, where HultUI draws nothing. True unless set; false paints the
    /// theme's background over the whole control, which then takes every click in it.
    /// </summary>
    public bool TransparentBackground
    {
        get => _transparentBackground;
        set
        {
            _transparentBackground = value;
            if (_window is not null) _window.IsSeeThrough = value;
            BackgroundChanged();
        }
    }

    /// <summary>The player's own zoom, from 0.5 to 3: larger draws the tree bigger and fits less in the control.</summary>
    public float UserScale
    {
        get => _userScale;
        set
        {
            _userScale = ClampUserScale(value);
            if (_platform is not null) _platform.UserScale = _userScale;
        }
    }

    internal static float ClampUserScale(float value) => float.IsNaN(value) ? 1f : Math.Clamp(value, 0.5f, 3f);

    internal GodotPlatformWindow? PlatformWindow => _platform;
    internal GodotPicture? Picture => _picture;

    // ──── life time ────

    private void OnTreeEntered()
    {
        WatchFocus(true);
        Mount();
        ShowOrHide();
    }

    private void OnTreeExiting()
    {
        WatchFocus(false);
        ForgetReaders();
        Show(false);
    }

    private void Mount()
    {
        // In the editor only a [Tool] script runs, and there the scene is being drawn, not played.
        if (_window is not null || _rootFactory is null || G.Engine.IsEditorHint()) return;
        (_window, _platform) = HultUIApplicationHost.Mount(this);
        try
        {
            _window.IsSeeThrough = _transparentBackground;
            // A desktop holds back a window being dragged larger. A panel that grows here is one of the game's animations.
            _window.ResizeThrottleMs = 0;
            _picture = NewPicture();
            _window.SetRoot(_rootFactory());
        }
        catch
        {
            Unmount();
            throw;
        }
        ShowOrHide();
        Mounted?.Invoke();
    }

    internal void Unmount()
    {
        if (_window is not { } window) return;
        var platform = _platform;
        // Calls LetGo. The application takes a closed window out in its next frame.
        window.Close();
        platform?.Dispose();
    }

    /// <summary>The window is closing, by <see cref="Unmount"/> or by the app (<see cref="Window.Close"/>): the control is
    /// empty then, until it enters the scene again or is given a <see cref="RootFactory"/>.</summary>
    internal virtual void LetGo()
    {
        ShowMouse();
        SetInputMethod(false);
        ForgetReaders();
        _readers = null;
        _window = null;
        _platform = null;
        HultUIApplicationHost.Unmount(this);
        _picture?.Dispose();
        _picture = null;
    }

    /// <summary>Godot calls it as the node is freed.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) Unmount();
        base.Dispose(disposing);
    }

    // ──── seen or not ────

    internal bool CanBeSeen => IsInsideTree() && IsVisibleInTree();

    private void ShowOrHide() => Show(CanBeSeen);

    // A control nobody sees is not drawn. Its menus close, as a window's do that goes away.
    private void Show(bool show)
    {
        if (_window is not { } window || _platform is not { } platform || platform.IsHidden != show) return;
        _showing = true;
        if (show) window.Show();
        else window.Hide();
        _showing = false;
    }

    /// <summary>The app called <see cref="Window.Hide"/>: the control goes.</summary>
    internal void HiddenByHultUI()
    {
        if (!_showing) AppShows(false);
    }

    /// <summary>The app called <see cref="Window.Show"/>.</summary>
    internal void ShownByHultUI()
    {
        if (!_showing) AppShows(true);
    }

    // ──── where a panel in the 3D world differs (HultUIPanelControl) ────

    internal virtual void AppShows(bool visible) => Visible = visible;

    /// <summary>How large the tree's room is, in units: the control's own.</summary>
    internal virtual G.Vector2 Area => Size;

    /// <summary>Where a point of the control is in that room.</summary>
    internal virtual G.Vector2 ToArea(G.Vector2 at) => at;

    /// <summary>A part of that room in the viewport's units, or what is around it there.</summary>
    internal virtual G.Rect2 ToViewport(G.Rect2 part) => GetGlobalTransformWithCanvas() * part;

    /// <summary>From that room to the control, for screen readers.</summary>
    internal virtual G.Transform2D FromArea => G.Transform2D.Identity;

    /// <summary>Nobody sees it at the moment, and it is to be as it is when somebody does: nothing is drawn.</summary>
    internal virtual bool IsOutOfView => false;

    internal virtual GodotPicture NewPicture() => new ControlPicture(this, HultUIApplicationHost.CanvasShader, HultUIApplicationHost.White);

    internal virtual void BackgroundChanged() { }

    // ──── picture ────

    /// <summary>From this control's units to pixels of the picture Godot draws: every parent, the camera and the stretch.</summary>
    /// <remarks>Not <c>Viewport.GetFinalTransform</c>: in the stretch mode "viewport" that also counts the enlarging of the
    /// finished picture, and the texture would be larger than what it is drawn into.</remarks>
    private G.Transform2D ToPixels()
    {
        var viewport = GetViewport();
        var canvas = viewport.GetStretchTransform() * viewport.GlobalCanvasTransform * GetCanvasTransform();
        // Not GetGlobalTransform: Godot draws a control on a whole unit of what it is in, so a picture between two of them
        // would be a pixel off, and keeps that to itself (Control::_update_canvas_item_transform).
        bool snaps = viewport.GuiSnapControlsToPixels;
        var toCanvas = G.Transform2D.Identity;
        for (G.CanvasItem? item = this; item is not null; item = item.TopLevel ? null : item.GetParent() as G.CanvasItem)
        {
            var own = item.GetTransform();
            if (snaps && item is G.Control control && Math.Abs(Math.Sin(control.Rotation * 4f)) < 0.00001f)
                own.Origin = Whole(own.Origin);
            toCanvas = own * toCanvas;
        }
        return canvas * toCanvas;
    }

    /// <summary>The nearest whole one; of two as near the larger, as Godot rounds.</summary>
    private static G.Vector2 Whole(G.Vector2 at) => (at + new G.Vector2(0.5f, 0.5f)).Floor();

    /// <summary>The pixel of Godot's picture that HultUI's first is on.</summary>
    internal G.Vector2I PictureAt => (G.Vector2I)Whole(ToPixels().Origin);

    /// <summary>The control's size in those pixels, and how many of them one of its units is: text is as sharp as
    /// Godot's own.</summary>
    internal (int Width, int Height, float Scale) PixelSize()
    {
        // At least one pixel, of a control no container has sized yet or that is scaled to nothing.
        float scale = Math.Max(PixelsPerUnitNow, 0.01f);
        return (Pixels(Area.X * scale), Pixels(Area.Y * scale), scale);

        static int Pixels(float length) => Math.Clamp(G.Mathf.RoundToInt(length), 1, 16384);
    }

    internal virtual float PixelsPerUnitNow => ToPixels().X.Length();

    internal virtual void BeforeFrame(GodotCard? card)
    {
        _readers?.Tick(Environment.TickCount64, FromArea.ScaledLocal(new G.Vector2(_userScale, _userScale)));
        if (_platform is not { IsHidden: false } platform) return;
        platform.DrawOn(card);
        var (width, height, scale) = PixelSize();
        platform.Resize(width, height, scale);
    }

    internal void AfterFrame()
    {
        if (_platform is not { IsHidden: false } platform || _picture is not { } picture) return;
        KeepOneFocus();
        if (platform.Drawn || picture.OnceMore) HandOver(platform, picture);
        Place(picture);
    }

    internal virtual void Place(GodotPicture shown)
    {
        var picture = (ControlPicture)shown;
        // With HDR 2D on, Forward+ and Mobile hold linear light in the picture. Compatibility never does.
        picture.LinearTarget = GetViewport().UseHdr2D && G.RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility";
        // One texel on one pixel: the rectangle starts on a whole pixel and is as large as the picture. In every
        // frame, for a control or a camera that moves.
        var toPixels = ToPixels();
        if (toPixels.Determinant() == 0) return;
        var from = Whole(toPixels.Origin);
        var back = toPixels.AffineInverse();
        var corner = back * from;
        picture.Place(new G.Rect2(corner, back * (from + picture.Size) - corner), SelfModulate);
    }

    private void HandOver(GodotPlatformWindow platform, GodotPicture picture)
    {
        if (platform is { Card: { } card, Surface: SkiaCardRenderSurface painted })
        {
            // A minimized game draws no frame, and would keep every copy asked of it until it does.
            if (!GetWindow().CanDraw()) return;
            try
            {
                if (platform.Drawn) picture.Show(painted, card);
                else picture.ShowOnceMore(painted);
            }
            catch (InvalidOperationException e)
            {
                // The next frame is drawn in memory.
                card.GiveUp(e);
            }
        }
        else if (platform.Surface is SkiaRasterRenderSurface drawn) picture.Show(drawn);
        platform.Drawn = false;
    }

    /// <summary>From a point of the control to HultUI's units, which the player's zoom makes larger.</summary>
    private Point ToLayout(G.Vector2 at) => InLayout(ToArea(at));

    private protected Point InLayout(G.Vector2 inArea) => new(inArea.X / _userScale, inArea.Y / _userScale);
}
