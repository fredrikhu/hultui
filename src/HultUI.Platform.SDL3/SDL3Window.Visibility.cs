using System.Runtime.Versioning;
using HultUI.Core.Platform;
using SDL;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

// Hiding a window and showing it again, and its task bar progress (docs/design/DESKTOP-INTEGRATION.md).
public sealed unsafe partial class SDL3Window
{
    private bool _hidden;          // asked to be, by Hide
    private SDL3Window? _owner;
    private bool _followsOwner;    // it was on screen when its owner was hidden, and comes back beside it
    private bool _returning;       // Show was called; the frame that reveals the window is still to come
    private bool _raiseWhenShown;
    private string? _raiseToken;

    /// <inheritdoc/>
    public bool IsHidden => _hidden || _owner is { IsOpen: true, IsHidden: true };

    /// <inheritdoc/>
    /// <remarks>The windows it owns are hidden one by one: SDL hides a window's children up to the first
    /// that is hidden already, and leaves the rest on screen. Nothing on Android, where the only window is
    /// the app itself: SDL would call it hidden, and it would stop drawing on a screen it still covers.</remarks>
    public void Hide()
    {
        if (_window == null || _hidden || OperatingSystem.IsAndroid()) return;
        _hidden = true;
        _returning = _raiseWhenShown = false;
        _raiseToken = null;
        HideOwned();
        HideNative();
    }

    private void HideOwned()
    {
        foreach (var window in _registry.Values)
            if (ReferenceEquals(window._owner, this) && !window._hidden) window.HideWithOwner();
    }

    private void HideWithOwner()
    {
        HideOwned();
        if (!_shown) return;   // still waits for its first frame, which waits for the owner
        _followsOwner = true;
        HideNative();
    }

    private void HideNative()
    {
        _shown = false;
        SDL_HideWindow(_window);
        if (!_cloaked || !OperatingSystem.IsWindows()) return;
        // Put in place maximized and hidden before its first frame. It keeps both.
        _cloaked = false;
        WindowsPlacement.Uncloak(GetWin32Hwnd());
    }

    /// <inheritdoc/>
    public void Show()
    {
        if (_window == null || !_hidden) return;
        _hidden = false;
        _returning = true;
        _raiseWhenShown = !ShowWithoutActivation;
        // Now, not once it shows: a minimized window is not drawn, and the frame is what shows it.
        if (!IsMinimized) return;
        if (OperatingSystem.IsWindows()) KeepHidden(WindowsPlacement.OpenNow);
        else
        {
            SDL_RestoreWindow(_window);
            _focusedSinceMinimize = true;
        }
    }

    /// <summary>A raise between <see cref="Show"/> and the frame that reveals the window: there is nothing
    /// to raise yet, and a Wayland token is good once.</summary>
    private bool RaiseLater(string? activationToken)
    {
        if (!_returning) return false;
        _raiseWhenShown = true;
        _raiseToken = activationToken ?? _raiseToken;
        return true;
    }

    private void RaiseShown()
    {
        _returning = false;
        if (!_raiseWhenShown) return;
        _raiseWhenShown = false;
        var token = _raiseToken;
        _raiseToken = null;
        Raise(token);
    }

    /// <summary>
    /// Makes a change Windows can only make by showing the window (maximize, restore) on one that is
    /// hidden: cloaked meanwhile and hidden again after, so nothing of it is seen, and it is what it will
    /// be when it shows.
    /// </summary>
    /// <remarks>Shown as it is before the change. SDL keeps the state a hidden window had and gives it back
    /// the moment Windows says the window shows, which undid a change that was itself what showed it: a
    /// window maximized while hidden came back restored, and a minimized one was minimized again, never
    /// drawn and so never shown.</remarks>
    [SupportedOSPlatform("windows")]
    private void KeepHidden(Action<IntPtr> change)
    {
        var hwnd = GetWin32Hwnd();
        var live = LiveResizeFrame;
        LiveResizeFrame = null;
        WindowsPlacement.Cloak(hwnd);
        try
        {
            using var quiet = WindowsActivation.Refuse();
            WindowsPlacement.ShowAsItIs(hwnd);
            change(hwnd);
        }
        finally
        {
            SDL_HideWindow(_window);
            WindowsPlacement.Uncloak(hwnd);
            LiveResizeFrame = live;
        }
        UpdateSize();
        ResizePending = true;
    }

    [SupportedOSPlatform("windows")]
    private void PlaceHidden(WindowPlacement value, bool fit) => KeepHidden(_ => PlaceWin32(value, fit));

    [SupportedOSPlatform("windows")]
    private void ChangeFullscreenHidden(bool fullscreen) => KeepHidden(hwnd =>
    {
        // Shown it comes back open, and a minimized window's bounds are none to come back to.
        if (WindowsPlacement.IsMinimized(hwnd)) WindowsPlacement.OpenNow(hwnd);
        ChangeFullscreen(fullscreen);
    });

    /// <inheritdoc/>
    /// <remarks>SDL keeps it for a window with no task bar button (hidden, or not shown yet) and gives it to
    /// the next one. On Linux it is Unity's launcher signal, one for the application.</remarks>
    public void SetProgress(double? value)
    {
        if (_window == null) return;
        SDL_SetWindowProgressState(_window, value is null
            ? SDL_ProgressState.SDL_PROGRESS_STATE_NONE : SDL_ProgressState.SDL_PROGRESS_STATE_NORMAL);
        if (value is { } v) SDL_SetWindowProgressValue(_window, (float)v);
    }
}
