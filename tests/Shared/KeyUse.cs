using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Headless;

namespace HultUI.Testing;

/// <summary>
/// Holds a control to docs/design/HOST-INPUT.md §3.2: a key it acts on is one <see cref="Window.SendInput"/>
/// says was used. A control that acts on a key and sets neither <c>Handled</c> nor <c>StopPropagation</c>
/// leaves the key to a game round it as well, which nothing else in the framework shows.
/// </summary>
internal static class KeyUse
{
    private static readonly KeyCode[] Keys =
        [.. Enum.GetValues<KeyCode>().Where(k => k is not (KeyCode.Unknown or KeyCode.F11 or KeyCode.F12))];   // DevTools'

    /// <summary>The keys that change what the control draws and are not said to be used, each on a new one that
    /// has the focus.</summary>
    /// <param name="make">Makes the control, new for each key.</param>
    /// <param name="ready">Gives the control the focus, where the first Tab stop is not what to test.</param>
    /// <param name="done">Ends what <paramref name="make"/> began, after each key.</param>
    /// <param name="used">How many keys were used, so a test can tell a control that heard none.</param>
    public static List<string> Unmarked(Func<Element> make, out int used, Action<HeadlessSession, Element>? ready = null, Action? done = null)
    {
        var unmarked = new List<string>();
        used = 0;
        foreach (var modifiers in new[] { KeyModifiers.None, KeyModifiers.Shift, KeyModifiers.Ctrl })
        {
            foreach (var key in Keys)
            {
                using var session = HeadlessSession.Create(500, 400);
                using var end = new End(done);
                var control = make();
                session.Window.SetRoot(Box.New().Width(Dimension.Percent(100)).Height(Dimension.Percent(100)).Children(control));
                session.PumpFrame();
                var window = session.Window.Window;
                if (ready is null) window.FocusEdge(first: true);
                else ready(session, control);
                // A key nothing uses first: the focus ring shows from any key on.
                window.SendInput(new InputEvent.KeyInput(KeyCode.F24, KeyModifiers.None, IsDown: true, IsRepeat: false));
                for (int i = 0; session.PumpFrame(TimeSpan.Zero); i++)
                    if (i == 20) throw new InvalidOperationException($"{control.GetType().Name} never stops drawing.");

                using var before = session.Window.CapturePixels();
                if (window.SendInput(new InputEvent.KeyInput(key, modifiers, IsDown: true, IsRepeat: false)))
                {
                    used++;
                    continue;
                }
                // A frame alone says little: one is drawn whenever a handler of an app's ran. Time for what
                // the key started to show (a scroll that glides), and less than a caret's blink.
                if (!session.PumpFrame(TimeSpan.Zero)) continue;
                session.PumpFrames(12);
                using var after = session.Window.CapturePixels();
                using var was = before.PeekPixels();
                using var now = after.PeekPixels();
                if (!was.GetPixelSpan().SequenceEqual(now.GetPixelSpan()))
                    unmarked.Add(modifiers == KeyModifiers.None ? $"{key}" : $"{modifiers}+{key}");
            }
        }
        return unmarked;
    }

    private readonly struct End(Action? done) : IDisposable
    {
        public void Dispose() => done?.Invoke();
    }
}
