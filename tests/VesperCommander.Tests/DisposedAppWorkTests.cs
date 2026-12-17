using System.Diagnostics;
using System.Reflection;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Headless;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// Work a <see cref="CommanderApp"/> started that comes back after its session is gone (the
/// connecting nudge of a listing still out, a colour walk landing, a timer) runs nowhere. Posted
/// with <c>Application.InvokeOnMainThread</c>, it ran in whichever session was current when it
/// landed, and the nudge built the disposed app there: about 1,600 nudges a run of this project
/// landed in later tests, 130 of them building a disposed app (9–21 elements each). PanStepTests
/// counts every element the process makes during a pan step, and on Linux CI it failed with 18,
/// 28, 36 or 42 made, two to four nudges landing in one step, after whichever test happened to
/// run before it (test classes run in a random order).
/// </summary>
public class DisposedAppWorkTests
{
    [Fact]
    public void ListingsStillOut_WhenTheSessionEnds_BuildNothingInTheNextSession()
    {
        var root = Path.Combine(Path.GetTempPath(), "vesper-gone-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "a.txt"), "x");
        try
        {
            var a = HeadlessSession.Create(1240, 820);
            // A short nudge, so the test need not wait out the real one (350 ms).
            var app = new CommanderApp(a.Application, a.Window.Window, root) { ConnectingDelayMs = 20 };
            a.Application.SetRoot(app.Mount());
            Call(app, "NavigateTo", 'L', root, null, false);
            Call(app, "NavigateTo", 'R', root, null, false);
            // Both listings are out: they land at the top of the session's next frame, which never
            // comes. Each pane's nudge is due 40 ms on, on the wall's clock.
            Assert.False(app.ListingsReady);
            int builds = Builds(app);
            app.Dispose();
            a.Dispose();

            using var b = HeadlessSession.Create(320, 200);
            b.Window.SetRoot(Text.New("the next test"));
            b.PumpFrame();
            ulong made = Made();
            var clock = Stopwatch.StartNew();
            b.PumpUntil(() => clock.ElapsedMilliseconds >= 400);

            Assert.Equal(builds, Builds(app));
            Assert.Equal(0UL, Made() - made);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* best-effort temp cleanup */ }
        }
    }

    private static void Call(CommanderApp app, string method, params object?[] args) =>
        typeof(CommanderApp).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, args);

    private static int Builds(CommanderApp app) =>
        (int)typeof(CommanderApp).GetField("_builds", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;

    private static readonly FieldInfo NextId = typeof(ElementId).GetField("_next", BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Elements made so far, in this process.</summary>
    private static ulong Made() => (ulong)NextId.GetValue(null)!;
}
