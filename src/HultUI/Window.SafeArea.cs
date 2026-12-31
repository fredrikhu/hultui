using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace HultUI;

// The parts of the window the system covers (docs/design/ANDROID-PLATFORM.md, docs/design/SOFT-KEYBOARD.md):
// its bars and cutouts, and the soft keyboard. The root and the overlays are laid out clear of them.
public sealed partial class Window
{
    // ──── Safe area (docs/design/ANDROID-PLATFORM.md §3) ────

    private Thickness _safeArea;
    private bool _laysOutInSafeArea = true;

    /// <summary>
    /// The window's edges the system covers (the status bar, the gesture bar, a display cutout),
    /// in layout units. Zero on the desktop. On Android, which draws apps edge to edge, it is
    /// what keeps content clear of the bars: see <see cref="LaysOutInSafeArea"/>.
    /// </summary>
    public Thickness SafeArea => _safeArea;

    /// <summary>Raised on the UI thread when <see cref="SafeArea"/> changes: a rotation, the bars
    /// shown or hidden. The new layout follows in the next frame.</summary>
    public event Action? SafeAreaChanged;

    /// <summary>
    /// Whether the root is laid out inside <see cref="SafeArea"/> (true, the default), with the
    /// window's background behind the system's bars, or across the whole window, for an app that
    /// draws behind the bars itself (a full-bleed video, a hero image) and pads its own controls by
    /// <see cref="SafeArea"/>. Overlays (menus, dialogs, toasts) stay inside the safe area either
    /// way. Makes no difference where the safe area is zero.
    /// </summary>
    public bool LaysOutInSafeArea
    {
        get => _laysOutInSafeArea;
        set
        {
            if (value == _laysOutInSafeArea) return;
            _laysOutInSafeArea = value;
            _root?.MarkLayoutDirty();
            _root?.MarkPaintDirty();
        }
    }

    // ──── Soft keyboard (docs/design/SOFT-KEYBOARD.md §3) ────

    private float _keyboardInset;
    private bool _laysOutAboveKeyboard = true;
    /// <summary>The focused field is to be scrolled above the keyboard after the next layout: the
    /// keyboard grew, or the focus moved while it was up.</summary>
    private bool _revealAboveKeyboard;

    /// <summary>
    /// How far up from the window's bottom edge the soft keyboard reaches, in layout units: 0 while
    /// it is hidden, and always on the desktop. Measured from the window's edge, not the safe area's,
    /// so it includes a navigation bar under the keyboard. See <see cref="LaysOutAboveKeyboard"/>.
    /// </summary>
    public float KeyboardInset => _keyboardInset;

    /// <summary>Raised on the UI thread when <see cref="KeyboardInset"/> changes: the keyboard shown,
    /// hidden, or resized. Android reports the end of its slide, not each step. The new layout
    /// follows in the next frame.</summary>
    public event Action? KeyboardInsetChanged;

    /// <summary>
    /// Whether the root is laid out above the soft keyboard (true, the default), so whatever
    /// scrolls can still be scrolled to above it and the focused field is kept in view, or across
    /// the space under it, for an app that moves its own bottom bar by <see cref="KeyboardInset"/>.
    /// The window scrolls the focused field above the keyboard either way, and overlays (menus,
    /// dialogs) always stay above it.
    /// </summary>
    public bool LaysOutAboveKeyboard
    {
        get => _laysOutAboveKeyboard;
        set
        {
            if (value == _laysOutAboveKeyboard) return;
            _laysOutAboveKeyboard = value;
            _root?.MarkLayoutDirty();
            _root?.MarkPaintDirty();
        }
    }

    /// <summary>The height overlays are laid out and kept in: the window's, less the keyboard.</summary>
    private float OverlayAreaHeight => Math.Max(0, PlatformWindow.LayoutHeight - _keyboardInset);

    /// <summary>Where the root is laid out, in window space: the safe area, or the whole window;
    /// above the keyboard while one is up.</summary>
    internal Rect RootArea
    {
        get
        {
            float w = PlatformWindow.LayoutWidth, h = PlatformWindow.LayoutHeight;
            var s = _laysOutInSafeArea ? _safeArea : default;
            float bottom = _laysOutAboveKeyboard ? Math.Max(s.Bottom, _keyboardInset) : s.Bottom;
            if (s == default && bottom == 0) return new Rect(0, 0, w, h);
            return new Rect(s.Left, s.Top, Math.Max(0, w - s.Horizontal), Math.Max(0, h - s.Top - bottom));
        }
    }

    private void LayOutRoot()
    {
        var area = RootArea;
        _layoutEngine.PerformLayout(_root!, area.X, area.Y, area.Width, area.Height);
    }

    private void OnPlatformSafeAreaChanged()
    {
        var source = (ISafeAreaSource)PlatformWindow;
        var now = source.SafeArea;
        float keyboard = source.KeyboardInset;
        bool safeAreaChanged = now != _safeArea, keyboardChanged = keyboard != _keyboardInset;
        if (!safeAreaChanged && !keyboardChanged) return;
        if (keyboardChanged && keyboard > _keyboardInset) _revealAboveKeyboard = true;
        // The keyboard went away with text input still armed: the system put it away
        // (ResolveTextInput).
        if (keyboardChanged && keyboard <= 0 && _keyboardInset > 0 && _armedTextInput is not null)
        {
            _keyboardPutAway = true;
            _textInputOpenFor = null;   // on a D-pad, OK opens it again
        }
        _safeArea = now;
        _keyboardInset = keyboard;
        if (_root is not null)
        {
            _root.MarkLayoutDirty();
            _root.MarkPaintDirty();
        }
        // The overlays are kept inside the safe area and above the keyboard: laid out and placed
        // again, as at a new size of the window.
        for (int i = 0; i < _overlays.Count; i++)
        {
            _overlays[i].Content.MarkLayoutDirty();
            _overlays[i].WindowResized = true;
            _overlays[i].RevealFocus = true;
        }
        if (safeAreaChanged) UnhandledExceptions.Call(SafeAreaChanged);
        if (keyboardChanged) UnhandledExceptions.Call(KeyboardInsetChanged);
    }

    /// <summary>How much of the bottom of <paramref name="view"/> the soft keyboard covers: 0 with none up, and
    /// where the root is laid out above it (the default).</summary>
    private float CoveredByKeyboard(ScrollViewElement view) => _keyboardInset <= 0 ? 0
        : Math.Clamp(view.WindowContentBox.Bottom - (PlatformWindow.LayoutHeight - _keyboardInset), 0,
            view.Layout.AbsoluteContentBox.Height);

    /// <summary>
    /// Scrolls the focused element above the keyboard in each scroll view it is in, innermost
    /// first, with the part of each view the keyboard covers taken out of its viewport. Where the
    /// root is laid out above the keyboard (the default) no view reaches under it, and this is a
    /// plain scroll into view. A field taller than what is left shows its top, or its caret, where it can say.
    /// </summary>
    private void RevealFocusAboveKeyboard()
    {
        if (_keyboardInset <= 0 || FocusedElement is not { Layout: var layout } focused) return;
        float keyboardTop = PlatformWindow.LayoutHeight - _keyboardInset;
        var box = layout.AbsoluteBorderBox;
        // Layout is unscrolled: the inner views' offsets, as the walk passes them, are where the
        // field sits in each outer view's content.
        float innerOffset = 0;
        for (var parent = focused.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is not ScrollViewElement view) continue;
            var content = view.Layout.AbsoluteContentBox;
            float hidden = Math.Max(0, view.WindowContentBox.Bottom - keyboardTop);
            float shown = content.Height - hidden;
            if (box.Height > shown && focused is IFollowedCaret field && field.CaretToFollow() is { } caret) box = caret;
            if (shown > 0 && !view.InHeader(focused))
                view.ScrollRangeIntoView(box.Y - innerOffset - content.Y, Math.Min(box.Height, shown) + hidden);
            innerOffset += view.ScrollOffsetY;
        }
    }

    /// <summary>An overlay's place moved inside the safe area and above the keyboard, when there is
    /// either and the overlay fits; otherwise as given, so nothing changes on the desktop.</summary>
    private (float X, float Y) InsideSafeArea(float x, float y, float width, float height)
    {
        if (_safeArea == default && _keyboardInset == 0) return (x, y);
        var s = _safeArea;
        float right = PlatformWindow.LayoutWidth - s.Right, bottom = PlatformWindow.LayoutHeight - Math.Max(s.Bottom, _keyboardInset);
        if (width <= right - s.Left) x = Math.Clamp(x, s.Left, right - width);
        if (height <= bottom - s.Top) y = Math.Clamp(y, s.Top, bottom - height);
        return (x, y);
    }
}
