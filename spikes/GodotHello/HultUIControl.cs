using System.Diagnostics;
using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Styling;
using HWindow = HultUI.Window;
using GInput = Godot.InputEvent;
using HInput = HultUI.Core.Events.InputEvent;

namespace GodotHello;

/// <summary>A HultUI tree as a Godot control. Set <see cref="RootFactory"/> before it enters the scene.</summary>
public partial class HultUIControl : Control
{
    private HWindow? _window;
    private GodotPlatformWindow? _platform;
    private UiTexture? _texture;
    private bool _reachedRoot;
    private readonly HashSet<KeyCode> _taken = [];
    private Vector2 _lastMouse;

    public Func<HultUIControl, Element>? RootFactory { get; set; }
    public UploadRoute Route { get; set; } = UploadRoute.Image;
    public HWindow Window => _window ?? throw new InvalidOperationException("Not in the scene yet.");

    /// <summary>What the last upload cost on this thread, in milliseconds.</summary>
    public double LastUploadMs { get; private set; }
    public long LastUploadBytes => _texture?.LastBytes ?? 0;
    public int Uploads { get; private set; }
    public UploadRoute RouteInUse => _texture?.Route ?? Route;
    internal GodotPlatformWindow Platform => _platform!;

    public HultUIControl()
    {
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public override void _EnterTree()
    {
        if (_window is not null || RootFactory is null) return;
        (_window, _platform) = HultUIHost.Mount(this);
        // The last stop of an event: a key that gets here with nobody having used it is the game's.
        var root = Box.New().Width(HultUI.Core.Primitives.Dimension.Percent(100)).Height(HultUI.Core.Primitives.Dimension.Percent(100)).Children(RootFactory(this));
        root.OnKeyDown(e => { if (!e.Handled) _reachedRoot = true; });
        _window.SetRoot(root);
        // Asked for the graphics card where there is none to have: the route that works everywhere.
        if (Route == UploadRoute.Gpu && _platform.Painter is null) Route = UploadRoute.Image;
        _texture = new UiTexture(Route);
        Material = _texture.Material;
    }

    public override void _ExitTree()
    {
        if (_window is null) return;
        _window.Close();
        _texture?.ForgetPainted();
        _platform!.Dispose();
        HultUIHost.Unmount(this);
        Material = null;
        _texture?.Dispose();
        _texture = null;
        _window = null;
        _platform = null;
    }

    // ---- picture ----

    /// <summary>From this control's units to pixels of the picture Godot draws: every parent, the camera and the
    /// stretch. Not Viewport.GetFinalTransform: in the stretch mode "viewport" that also counts the enlarging of the
    /// finished picture, and the texture would be larger than what it is drawn into.</summary>
    private Transform2D ToPixels() =>
        GetViewport().GetStretchTransform() * GetViewport().GlobalCanvasTransform * GetGlobalTransformWithCanvas();

    /// <summary>With HDR 2D on, Forward+ and Mobile hold linear light in the picture. Compatibility never does.</summary>
    internal static bool BlendsInLinearLight(Viewport viewport) =>
        viewport.UseHdr2D && RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility";

    internal (int Width, int Height, float Scale) PixelSize()
    {
        var t = ToPixels();
        float scale = Math.Max(t.X.Length(), 0.01f);
        return (Math.Max(1, Mathf.RoundToInt(Size.X * scale)), Math.Max(1, Mathf.RoundToInt(Size.Y * scale)), scale);
    }

    internal void BeforeFrame()
    {
        if (_platform is null) return;
        var (w, h, scale) = PixelSize();
        if (_platform.Resize(w, h, scale)) QueueRedraw();
    }

    internal void BeforePainterResize() => _texture?.ForgetPainted();

    internal unsafe void AfterFrame()
    {
        KeepOneFocus();
        if (_platform?.Painter is { } painter && _texture is not null)
        {
            painter.Tidy();
            _texture.LinearTarget = BlendsInLinearLight(GetViewport());
            if (_texture.Show(painter.Texture)) QueueRedraw();
            if (!_platform.Drawn) return;
            _platform.Drawn = false;
            long from = Stopwatch.GetTimestamp();
            painter.HandOver();
            LastUploadMs = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            Uploads++;
            return;
        }
        if (_platform is not { Drawn: true } || _texture is null) return;
        _platform.Drawn = false;
        long start = Stopwatch.GetTimestamp();
        var raster = _platform.Raster;
        raster.PeekPixels(out nint pixels, out int stride);
        if (stride != raster.PixelWidth * 4) throw new InvalidOperationException($"Padded rows ({stride}).");
        _texture.LinearTarget = BlendsInLinearLight(GetViewport());
        if (_texture.Upload(new ReadOnlySpan<byte>((void*)pixels, stride * raster.PixelHeight), raster.PixelWidth, raster.PixelHeight))
            QueueRedraw();
        LastUploadMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Uploads++;
    }

    // HultUI can take its focus on its own: a dialog that finishes closing gives it back to what had it before.
    // Godot has one focus for the whole game, so the two are made to agree: with nobody holding Godot's, this
    // control takes it; with another control holding it, HultUI lets go.
    private void KeepOneFocus()
    {
        if (_window?.FocusedElement is null || HasFocus()) return;
        if (GetViewport().GuiGetFocusOwner() is null) GrabFocus();
        else _window.ClearFocus();
    }

    public override void _Draw()
    {
        if (_texture?.Texture is not { } texture || _platform is null) return;
        // One texel on one pixel: the rectangle starts on a whole pixel and is as large as the texture.
        var t = ToPixels();
        var origin = (t * Vector2.Zero).Round();
        var end = origin + new Vector2(_platform.PixelWidth, _platform.PixelHeight);
        var back = t.AffineInverse();
        var from = back * origin;
        DrawTextureRect(texture, new Rect2(from, back * end - from), false);
    }

    // ---- pointer ----

    /// <summary>
    /// Is there UI here? Read from the picture: a pixel HultUI drew nothing on belongs to the game. It sees
    /// popups, dialogs and rounded corners, which no public call on HultUI's tree does today (plan 26 §3.1).
    /// </summary>
    public override bool _HasPoint(Vector2 point)
    {
        if (_platform is null || !new Rect2(Vector2.Zero, Size).HasPoint(point)) return false;
        return _platform.AlphaAt((int)(point.X * _platform.DisplayScale), (int)(point.Y * _platform.DisplayScale)) > PassThroughAlpha;
    }

    /// <summary>Above this a pixel is UI. Not 0, or a panel's soft shadow would take clicks.</summary>
    private const byte PassThroughAlpha = 96;

    public override void _GuiInput(GInput e)
    {
        if (_platform is null) return;
        switch (e)
        {
            // Godot repeats a touch as a mouse (device -1); HultUI gets the touch itself.
            case InputEventMouse { Device: -1 }:
                break;

            case InputEventMouseButton { ButtonIndex: >= MouseButton.WheelUp and <= MouseButton.WheelRight } wheel:
                if (!wheel.Pressed) break;
                float step = wheel.Factor > 0 ? wheel.Factor : 1f;
                var (dx, dy) = wheel.ButtonIndex switch
                {
                    MouseButton.WheelUp => (0f, step),
                    MouseButton.WheelDown => (0f, -step),
                    MouseButton.WheelLeft => (-step, 0f),
                    _ => (step, 0f),
                };
                _platform.Send(new HInput.MouseWheelInput(wheel.Position.X, wheel.Position.Y, dx, dy, Modifiers(wheel)));
                AcceptEvent();
                break;

            case InputEventMouseButton button when GodotKeys.ToButton(button.ButtonIndex) is >= 0 and var index:
                Pad(false);
                _platform.Send(new HInput.MouseButtonInput(button.Position.X, button.Position.Y, index, button.Pressed, Modifiers(button)));
                AcceptEvent();
                break;

            case InputEventMouseMotion motion:
                var delta = motion.Position - _lastMouse;
                _lastMouse = motion.Position;
                _platform.Send(new HInput.MouseMoveInput(motion.Position.X, motion.Position.Y, delta.X, delta.Y, Modifiers(motion)));
                break;

            case InputEventScreenTouch touch:
                _platform.Send(new HInput.TouchInput(touch.Index,
                    touch.Pressed ? TouchPhase.Down : touch.Canceled ? TouchPhase.Cancel : TouchPhase.Up,
                    touch.Position.X, touch.Position.Y, KeyModifiers.None));
                AcceptEvent();
                break;

            case InputEventScreenDrag drag:
                _platform.Send(new HInput.TouchInput(drag.Index, TouchPhase.Move, drag.Position.X, drag.Position.Y, KeyModifiers.None));
                AcceptEvent();
                break;

            case InputEventKey key:
                if (key.Pressed) Pad(false);
                string? text = TextOf(key);
                if (Key(GodotKeys.ToKeyCode(key.PhysicalKeycode, key.Location == KeyLocation.Right), Modifiers(key), key.Pressed, key.Echo,
                        text, (int)key.Keycode is >= 'A' and <= 'Z' and var letter ? letter + 32 : 0))
                    AcceptEvent();
                break;

            case InputEventJoypadButton pad:
                if (pad.Pressed) Pad(true);
                if (Key(GodotKeys.ToKeyCode(pad.ButtonIndex), KeyModifiers.None, pad.Pressed, repeat: false, text: null, layoutKey: 0))
                    AcceptEvent();
                break;
        }
    }

    // On, HultUI keeps something focused at all times (a TV has nothing else to navigate by), which would fight
    // Godot over the focus; so only while the gamepad is what the player uses, and this control has the focus.
    private void Pad(bool inUse) => _window!.ArrowKeysMoveFocus = inUse;

    private static KeyModifiers Modifiers(InputEventWithModifiers e) => GodotKeys.ToModifiers(e.GetModifiersMask());

    // ---- keys ----

    private static string? TextOf(InputEventKey key)
    {
        if (!key.Pressed || key.Unicode < 32 || key.Unicode == 127) return null;
        // Ctrl+Alt together is AltGr, which types; Ctrl or Meta alone is a shortcut.
        if ((key.CtrlPressed && !key.AltPressed) || key.MetaPressed) return null;
        return char.ConvertFromUtf32((int)key.Unicode);
    }

    /// <summary>Sends one key and says whether HultUI used it, from what it can see outside (plan 26 §3.2).</summary>
    private bool Key(KeyCode code, KeyModifiers modifiers, bool down, bool repeat, string? text, int layoutKey)
    {
        // A key only an input method made: text without a key.
        if (code == KeyCode.Unknown)
        {
            if (text is null) return false;
            _platform!.Send(new HInput.TextInputInput(text));
            return _platform.TextInput.Active;
        }

        if (!down)
        {
            _platform!.Send(new HInput.KeyInput(code, modifiers, false, false, 0, layoutKey));
            return _taken.Remove(code);
        }

        if (code == KeyCode.Tab && (modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0)
        {
            bool moved = _window!.MoveFocus(forward: (modifiers & KeyModifiers.Shift) == 0, wrap: false);
            if (moved) _taken.Add(code);
            return moved;   // false: the end of the tree, and Godot goes on to its next control
        }

        var focusBefore = _window!.FocusedElement;
        _reachedRoot = false;
        _platform!.Send(new HInput.KeyInput(code, modifiers, true, repeat, 0, layoutKey, ModifierKeys.None, text));
        bool used = !_reachedRoot || _window.FocusedElement != focusBefore;
        if (text is not null)
        {
            _platform.Send(new HInput.TextInputInput(text));
            used |= _platform.TextInput.Active;
        }
        if (used) _taken.Add(code);
        return used;
    }

    // ---- what Godot tells the control ----

    public override void _Notification(int what)
    {
        if (_window is null || _platform is null) return;
        switch ((long)what)
        {
            case NotificationMouseExit:
                _platform.Send(new HInput.PointerLeftWindowInput());
                break;
            case NotificationFocusEnter:
                // By keyboard or gamepad: land on the end it came from. By mouse: the press picks the element.
                if (_window.FocusedElement is null && !Input.IsMouseButtonPressed(MouseButton.Left))
                    _window.FocusEdge(first: !Input.IsKeyPressed(Godot.Key.Shift));
                break;
            case NotificationFocusExit:
                Pad(false);
                _window.ClearFocus();
                break;
            case MainLoop.NotificationOsImeUpdate when _platform.TextInput.Active:
                var selection = DisplayServer.ImeGetSelection();
                _platform.Send(new HInput.TextEditingInput(DisplayServer.ImeGetText(), selection.X, selection.Y));
                break;
        }
    }

    // ---- what HultUI asks of Godot ----

    internal void ShowCursor(CursorType cursor) => MouseDefaultCursorShape = cursor switch
    {
        CursorType.Pointer => CursorShape.PointingHand,
        CursorType.Text => CursorShape.Ibeam,
        CursorType.Crosshair => CursorShape.Cross,
        CursorType.Move => CursorShape.Move,
        CursorType.ResizeNS => CursorShape.Vsize,
        CursorType.ResizeEW => CursorShape.Hsize,
        CursorType.ResizeNESW => CursorShape.Bdiagsize,
        CursorType.ResizeNWSE => CursorShape.Fdiagsize,
        CursorType.ColResize => CursorShape.Hsplit,
        CursorType.RowResize => CursorShape.Vsplit,
        CursorType.NotAllowed => CursorShape.Forbidden,
        CursorType.Wait => CursorShape.Wait,
        CursorType.Progress => CursorShape.Busy,
        _ => CursorShape.Arrow,
    };

    internal void SetIme(bool active)
    {
        if (IsInsideTree() && DisplayServer.HasFeature(DisplayServer.Feature.Ime))
            DisplayServer.WindowSetImeActive(active, GetWindow().GetWindowId());
    }

    internal void SetImeCaret(HultUI.Core.Primitives.Rect caret)
    {
        if (!IsInsideTree() || !DisplayServer.HasFeature(DisplayServer.Feature.Ime)) return;
        var at = GetViewport().GetFinalTransform() * GetGlobalTransformWithCanvas() * new Vector2(caret.X, caret.Y + caret.Height);
        DisplayServer.WindowSetImePosition((Vector2I)at.Round(), GetWindow().GetWindowId());
    }
}
