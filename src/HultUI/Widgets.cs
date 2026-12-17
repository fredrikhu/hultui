using HultUI.Core.Widgets;

namespace HultUI;

/// <summary>
/// Home-screen widgets (docs/design/WIDGETS.md): updating the ones placed, asking the launcher to place
/// one, and the presses a running app gets. Android only, registered by <c>HultUI.Platform.Android</c>;
/// elsewhere every call does nothing, so shared code calls it freely. What a widget shows is a
/// <see cref="WidgetContent"/>; the app's Android head declares a receiver for it.
/// </summary>
/// <example>
/// <code>
/// // After the data the widget shows changes:
/// Widgets.Update&lt;TodayWidget&gt;();
///
/// // In the running app:
/// Widgets.Pressed += press => { if (press.Name == "toggle") Toggle(press.Argument!, press.Checked == true); };
/// Widgets.Opened += press => ShowPage(press.Name);
/// </code>
/// </example>
public static class Widgets
{
    private static readonly Lock s_gate = new();
    private static IWidgetPlatform? s_platform;
    private static WidgetPresses s_presses = new(() => Application.Current);

    /// <summary>
    /// Updates every placed widget that shows <typeparamref name="T"/>: builds its trees from what the app
    /// saved and hands them to the launcher. Call it after every change the widget shows. Runs on the
    /// caller's thread and takes a few milliseconds; nothing happens where no widget of it is placed.
    /// Failures are logged, not thrown: a widget that couldn't update must not take the app down.
    /// </summary>
    public static void Update<T>() where T : WidgetContent, new() => Platform?.Update(typeof(T), static () => new T());

    /// <summary>
    /// Asks the launcher to place a widget of <typeparamref name="T"/>: Android shows its own dialog
    /// (Android 8 and later, where the launcher can). False where it can't, or off Android. A
    /// settings page's "Add to home screen".
    /// </summary>
    public static bool RequestPin<T>() where T : WidgetContent, new() => Platform?.RequestPin(typeof(T)) ?? false;

    /// <summary>
    /// A press on a background action (<see cref="WidgetAction.Background"/>) with this app running in
    /// the process: raised on the UI thread. The app does its work and calls <see cref="Update{T}"/>.
    /// While nothing is subscribed, a press runs <see cref="WidgetContent.OnAction"/> in the receiver
    /// instead, as it does with the app closed.
    /// </summary>
    public static event Action<WidgetPress>? Pressed
    {
        add => Presses.Pressed.Add(value);
        remove => Presses.Pressed.Remove(value);
    }

    /// <summary>
    /// A press on an action that opens the app (<see cref="WidgetAction.Open"/>): raised on the UI thread
    /// once the app is in front, and held until a handler subscribes, so one that started the app arrives.
    /// </summary>
    public static event Action<WidgetPress>? Opened
    {
        add => Presses.Opened.Add(value);
        remove => Presses.Opened.Remove(value);
    }

    /// <summary>The platform's widgets, or null where there are none.</summary>
    internal static IWidgetPlatform? Platform
    {
        get
        {
            lock (s_gate) return s_platform;
        }
    }

    private static WidgetPresses Presses
    {
        get
        {
            lock (s_gate) return s_presses;
        }
    }

    /// <summary>Android's widgets, or a headless fake's; null for none. Returns the one replaced.</summary>
    internal static IWidgetPlatform? UsePlatform(IWidgetPlatform? platform)
    {
        lock (s_gate)
        {
            var previous = s_platform;
            s_platform = platform;
            return previous;
        }
    }

    /// <summary>Where presses go: a headless session's application, while its fake runs. Returns the one
    /// replaced.</summary>
    internal static WidgetPresses UsePresses(WidgetPresses presses)
    {
        lock (s_gate)
        {
            var previous = s_presses;
            s_presses = presses;
            return previous;
        }
    }

    /// <summary>Whether a running app listens to <see cref="Pressed"/>; if not, the receiver runs the
    /// content's <see cref="WidgetContent.OnAction"/>.</summary>
    internal static bool IsPressedHandled => Presses.Pressed.HasHandlers;

    /// <summary>A background press for the running app: from any thread, raised on the UI thread.</summary>
    internal static void OnPressed(WidgetPress press) => Presses.Pressed.Raise(press, null, forward: false);

    /// <summary>A press that opened the app: from any thread, held until a handler subscribes, then raised
    /// on the UI thread. The intent that carried it already brought the window forward.</summary>
    internal static void OnOpened(WidgetPress press) => Presses.Opened.Raise(press, null, forward: false);

    /// <summary>An application has started: presses held for it can be delivered now.</summary>
    internal static void ApplicationStarted()
    {
        var presses = Presses;
        presses.Pressed.Deliver();
        presses.Opened.Deliver();
    }
}

/// <summary>What <see cref="Widgets"/> asks of a platform.</summary>
internal interface IWidgetPlatform
{
    /// <summary>Updates every placed widget of <paramref name="content"/>, a <see cref="WidgetContent"/>
    /// that <paramref name="make"/> makes.</summary>
    void Update(Type content, Func<WidgetContent> make);

    /// <summary>Asks the launcher to place one; false where it can't.</summary>
    bool RequestPin(Type content);
}

/// <summary>The presses on their way to <see cref="Widgets.Pressed"/> and <see cref="Widgets.Opened"/>,
/// raised in <c>target</c>'s application.</summary>
internal sealed class WidgetPresses(Func<Application?> target)
{
    public HeldActivations<WidgetPress> Pressed { get; } = new(target, bringForward: false);

    public HeldActivations<WidgetPress> Opened { get; } = new(target, bringForward: false);
}
