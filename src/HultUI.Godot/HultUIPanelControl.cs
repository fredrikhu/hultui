using HultUI.Core.Events;
using G = global::Godot;
using HInput = HultUI.Core.Events.InputEvent;

namespace HultUI.Godot;

/// <summary>
/// The control a <see cref="HultUIPanel3D"/> has for its tree: over the whole viewport, with nothing to see, and under every
/// other control. Asked whether a point is its own, it says where the player looks through there. So Godot treats the panel as
/// one of its controls: for the mouse and its shape, a finger, the focus, the keyboard, the gamepad and screen readers.
/// </summary>
internal sealed partial class HultUIPanelControl : HultUIControl
{
    private const long ReadersEveryMs = 250;

    // Godot's own for a motion that nobody made, as UpdateMouseCursorState sends; C# has no name for it.
    private const int MadeUp = -2;

    private readonly HultUIPanel3D _panel = null!;

    // Where the pointer was last: what is dragged past the edge goes on in that triangle's plane.
    private int _triangle;
    private G.Vector2 _at;
    private HultUIPanel3D.Ray _seen;
    private bool _over;

    private G.Transform2D _place = G.Transform2D.Identity;
    private long _placeAgainAt;

    /// <summary>For Godot, which makes one of every class it knows to ask for its properties.</summary>
    public HultUIPanelControl() { }

    public HultUIPanelControl(HultUIPanel3D panel)
    {
        _panel = panel;
        // By a click or by the game: no arrow and no Tab of a menu's goes to a thing in the world.
        FocusMode = FocusModeEnum.Click;
        SetAnchorsPreset(LayoutPreset.FullRect);
        // Under Stop no motion over the panel would reach the game: see Keeps.
        MouseFilter = MouseFilterEnum.Pass;
        MouseEntered += () => (_over, _seen) = (true, default);      // and FollowPlayer says where
        MouseExited += () => _over = false;
    }

    // ──── where a panel differs from a control ────

    internal override G.Vector2 Area => _panel.LayoutSize;
    internal override float PixelsPerUnitNow => _panel.PixelsPerUnit;
    internal override bool IsOutOfView => _panel.IsOutOfView;
    internal override void AppShows(bool visible) => _panel.Visible = visible;

    internal override GodotPicture NewPicture()
    {
        var picture = new PanelPicture(HultUIApplicationHost.WorldShader(TransparentBackground));
        _panel.Wear(picture.Material);
        return picture;
    }

    internal override void BackgroundChanged()
    {
        if (Picture is { } picture) picture.Shader = HultUIApplicationHost.WorldShader(TransparentBackground);
    }

    internal override void Place(GodotPicture picture) => ((PanelPicture)picture).Show();

    internal override void LetGo()
    {
        _pointed = _held = _down = false;
        base.LetGo();
        _panel.TakeOff();
    }

    internal override void BeforeFrame(GodotCard? card)
    {
        _panel.KeepShape();
        FollowPlayer();
        base.BeforeFrame(card);
    }

    // ──── the mouse and a finger ────

    public override bool _HasPoint(G.Vector2 point) =>
        _panel.Look(point) is { } ray && _panel.Meet(ray) is { } here
        && here.Far <= _panel.Reach && HasUiAt(here.On * Area) && !_panel.IsCovered(ray, here.Far);

    // As any control's, but for the motion of a mouse the game has caught: that turns the player's head, and many a game takes
    // it in _UnhandledInput. It would stop dead at a panel, and nothing could be dragged on one.
    private protected override bool Keeps(G.InputEvent e, bool used) => e switch
    {
        G.InputEventMouseMotion => G.Input.MouseMode != G.Input.MouseModeEnum.Captured,
        G.InputEventMouseButton button when GodotInput.ToWheel(button.ButtonIndex, button.Factor) is null => true,
        G.InputEventScreenTouch or G.InputEventScreenDrag => true,
        _ => used,
    };

    internal override G.Vector2 ToArea(G.Vector2 at)
    {
        if (_panel.Look(at) is not { } ray) return _at;
        _seen = _panel.ToPanel(ray);
        return _at = Where(ray, beyond: true) ?? _at;
    }

    private G.Vector2? Where(HultUIPanel3D.Ray ray, bool beyond)
    {
        if ((_panel.Meet(ray) ?? (beyond ? _panel.MeetBeyond(_triangle, ray) : null)) is not { } here) return null;
        _triangle = here.Triangle;
        // Far out where the player looks almost along it.
        return here.On.Clamp(new G.Vector2(-4, -4), new G.Vector2(5, 5)) * Area;
    }

    // Godot looks what is under the mouse when the mouse moves. Here the player or the panel can move, and the mouse not.
    private void FollowPlayer()
    {
        if (Window is not { } window || !IsVisibleInTree() || (IsOutOfView && !_over)) return;
        var viewport = GetViewport();
        // Caught, it is in the middle: Godot says so with each event, and not on every system when it is asked.
        bool caught = G.Input.MouseMode == G.Input.MouseModeEnum.Captured && viewport is G.Window;
        var mouse = caught ? viewport.GetVisibleRect().GetCenter() : viewport.GetMousePosition();
        if (_panel.Look(mouse) is not { } ray || _panel.ToPanel(ray) is var seen && seen == _seen) return;
        _seen = seen;
        bool held = G.Input.GetMouseButtonMask() != 0;
        if (!held && _HasPoint(mouse) != _over)
        {
            // Both are a motion of no length, for all who listen to the mouse.
            if (!caught) viewport.UpdateMouseCursorState();
            else viewport.PushInput(new G.InputEventMouseMotion { Position = mouse, GlobalPosition = mouse, Device = MadeUp }, inLocalCoords: true);
        }
        // Godot tells a control of such a one that the mouse is over it now, and not where.
        if (!_over || Window != window) return;
        var at = InLayout(ToArea(mouse));
        window.SendInput(new HInput.MouseMoveInput(at.X, at.Y, 0, 0, KeyModifiers.None));
    }

    // ──── a pointer of the game's ────

    // It is on the panel; it holds something here; its button is down.
    private bool _pointed, _held, _down;

    /// <inheritdoc cref="HultUIPanel3D.PointOn"/>
    internal G.Vector2? PointOn(HultUIPanel3D.Ray ray) => Where(ray, beyond: _held);

    /// <inheritdoc cref="HultUIPanel3D.Point"/>
    internal bool PointAt(G.Vector2? at, bool pressed)
    {
        bool began = pressed && !_down, ended = !pressed && _down;
        _down = pressed;
        if (Window is not { } window) return false;
        bool on = at is { } here && HasUiAt(here);

        // Held down since before it came here, it is busy elsewhere.
        if (at is { } to && (_held || (on && (began || !pressed))))
        {
            if (!_pointed || to != _at) Send(new HInput.MouseMoveInput(InLayout(to).X, InLayout(to).Y, 0, 0, KeyModifiers.None));
            _pointed = true;
            _at = to;
        }
        else if (_pointed)
        {
            _pointed = false;
            Send(new HInput.PointerLeftWindowInput());
        }

        if (began && on)
        {
            _held = true;
            GamepadInUse(false);
            Send(Button(pressed: true));
            if (Window == window) FollowPress();
        }
        // As a click beside a chat field gives the keys back to the game.
        else if (began && HasFocus()) ReleaseFocus();
        else if (ended && _held)
        {
            _held = false;
            // On no part of the panel: as when the system takes a finger's press away, with no click.
            using var scope = PointerContext.Enter(0, PointerType.Mouse, primary: true, cancelling: at is null);
            Send(Button(pressed: false));
        }
        return on || _held;

        // Not to a window that a handler has closed.
        void Send(HInput input)
        {
            if (Window == window) window.SendInput(input);
        }

        HInput.MouseButtonInput Button(bool pressed) => new(InLayout(_at).X, InLayout(_at).Y, 0, pressed, KeyModifiers.None);
    }

    // ──── for the input method and screen readers ────

    internal override G.Rect2 ToViewport(G.Rect2 part)
    {
        G.Rect2? around = null;
        foreach (var corner in (ReadOnlySpan<G.Vector2>)[part.Position, part.End, new(part.Position.X, part.End.Y), new(part.End.X, part.Position.Y)])
            if (_panel.OnScreen((corner / Area).Clamp(G.Vector2.Zero, G.Vector2.One)) is { } at)
                around = around?.Expand(at) ?? new G.Rect2(at, G.Vector2.Zero);
        return around ?? new G.Rect2(Size / 2, G.Vector2.Zero);
    }

    /// <summary>A reader knows of no third dimension: the panel as three of its corners are seen.</summary>
    internal override G.Transform2D FromArea
    {
        get
        {
            // The player walks about, and each new place is a new update for the reader.
            if (!IsRead || Environment.TickCount64 < _placeAgainAt) return _place;
            _placeAgainAt = Environment.TickCount64 + ReadersEveryMs;
            if (_panel.OnScreen(G.Vector2.Zero) is { } corner && _panel.OnScreen(G.Vector2.Right) is { } right
                && _panel.OnScreen(G.Vector2.Down) is { } bottom)
                _place = new G.Transform2D((right - corner) / Area.X, (bottom - corner) / Area.Y, corner);
            return _place;
        }
    }
}
