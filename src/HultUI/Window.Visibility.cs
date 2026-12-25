using HultUI.Core.Elements;

namespace HultUI;

// Hiding a window and showing it again, and its task bar progress (docs/design/DESKTOP-INTEGRATION.md).
public sealed partial class Window
{
    /// <summary>
    /// True from <see cref="Hide"/> until the window is shown again, and while its <see cref="Owner"/> is
    /// hidden. A new window that waits for its first frame is not hidden: that frame shows it.
    /// </summary>
    public bool IsHidden => PlatformWindow.IsHidden;

    /// <summary>
    /// Takes the window off the screen and the task bar until <see cref="Show()"/>, with the windows it
    /// owns. It stays open, with everything in it: a dialog waits, a draft is kept, and
    /// <see cref="Application.Run"/> goes on.
    /// </summary>
    /// <remarks>
    /// <para>A hidden window draws nothing, and while every window of the application is hidden its
    /// animations wait too. Menus, lists and tooltips close. Called before the window's first frame, it
    /// keeps the window from appearing at all: how an app starts in the tray.</para>
    /// <para>Leave a way back: a <see cref="TrayIcon"/> where <see cref="TrayIcon.IsSupported"/>, or
    /// <see cref="SingleInstance"/>, whose <see cref="Raise(string?)"/> shows the window again. Android's
    /// one window and a control in a WinForms form cannot be hidden: nothing happens there, and
    /// <see cref="IsHidden"/> stays false.</para>
    /// <code>
    /// window.CloseRequested += request =>
    /// {
    ///     if (!TrayIcon.IsSupported) return;
    ///     request.Cancel();
    ///     window.Hide();
    /// };
    /// </code>
    /// </remarks>
    public void Hide()
    {
        if (!IsOpen) return;
        CloseLightPopups();
        PlatformWindow.Hide();
    }

    /// <summary>
    /// Shows a hidden window again and brings it to the front with the keyboard, as it was when it was
    /// hidden: maximized, or full screen. One that was minimized comes back open. It is drawn before it
    /// appears. On a window that is not hidden this is <see cref="Raise()"/>. With
    /// <see cref="ShowWithoutActivation"/> the keyboard stays where it is, and a window that is not hidden
    /// stays where it is too.
    /// </summary>
    public void Show()
    {
        if (!IsOpen) return;
        if (PlatformWindow.IsHidden) ShowHidden();
        else if (!ShowWithoutActivation) Raise();
    }

    /// <summary>Brings the window to the front, for example when a second launch is folded in. A hidden
    /// window is shown first.</summary>
    public void Raise() => Raise(null);

    /// <summary>Brings the window to the front with a token from another program's launch — a second
    /// launch's <see cref="SecondLaunch.ActivationToken"/>. On Wayland it is the only way a window the
    /// person is not using may come forward; null, or elsewhere, it is <see cref="Raise()"/>. A hidden
    /// window is shown first.</summary>
    public void Raise(string? activationToken)
    {
        if (IsOpen && PlatformWindow.IsHidden) ShowHidden();
        if (activationToken is null) PlatformWindow.Raise();
        else PlatformWindow.Raise(activationToken);
    }

    /// <summary>
    /// How far along a long piece of work is, from 0 to 1, shown on the window's task bar button; null, the
    /// default, for none. Values outside are taken to the nearest end. Show it in the window too
    /// (<see cref="Core.Builders.ProgressBar"/>): not every desktop has it, and a screen reader reads it on the
    /// task bar button only, and not as it changes.
    /// </summary>
    /// <remarks>Windows. On Linux, desktops that follow Unity's launcher protocol show it (Plasma, docks), for
    /// the application as a whole: the last value set by any window, found by the app id
    /// (<see cref="Application.SetAppMetadata"/>). Elsewhere it is kept and shown nowhere.</remarks>
    /// <exception cref="ArgumentException">The value is not a number.</exception>
    public double? Progress
    {
        get => _progress;
        set
        {
            if (value is { } given)
            {
                if (double.IsNaN(given)) throw new ArgumentException("A progress is a number from 0 to 1, or null for none.", nameof(value));
                value = Math.Clamp(given, 0, 1);
            }
            if (_progress == value) return;
            _progress = value;
            if (IsOpen) PlatformWindow.SetProgress(value);
        }
    }
    private double? _progress;

    /// <summary>Minimized or hidden: no frame of the window would be seen, so none is drawn.</summary>
    internal bool IsOutOfSight => PlatformWindow.IsMinimized || PlatformWindow.IsHidden;

    /// <summary>The next frame draws the window and reveals it (<c>EnsureShown</c>).</summary>
    private void ShowHidden()
    {
        PlatformWindow.Show();
        DrawAgain();
    }

    // The windows it owns come back with it, each with a frame of its own.
    private void DrawAgain()
    {
        // What left while nobody saw it does not fade away now.
        EndPictures(static (_, _) => true);
        _root?.MarkPaintDirty();
        foreach (var owned in _owned)
            if (owned.IsOpen && !owned.IsHidden) owned.DrawAgain();
    }

    private void CloseLightPopups()
    {
        HideTooltip();
        DismissPopups();
        // Animations wait while every window is hidden: what is fading away would wait with them.
        EndPictures(static (_, _) => true);
        foreach (var owned in _owned.ToArray())
            if (owned.IsOpen) owned.CloseLightPopups();
    }
}
