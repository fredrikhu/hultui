using System.Diagnostics;
using System.Reflection;
using Aperture;
using Aperture.Core;
using Aperture.Core.Testing;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Headless;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// A key draws a frame only when it changes something (plan 17 round 21). The root hears keys
/// passively and asks for the frame itself, but not for a cursor key that leaves the cursor where it
/// was; a pressable box (Ui.Pressable) and the rail hear keys passively and mark only what they act
/// on. An arrow at a grid's end drew a frame of the same pixels for every key: 50 Downs, 50 frames.
/// A key that moves the cursor, presses a card or opens a menu still draws its frame, and that frame
/// is what a full build draws.
/// </summary>
[Collection("ApertureProcessWide")]
public class CardKeyFrameTests
{
    [Fact]
    public void ArrowsAtAGridsEnd_DrawNothing_AndAKeyThatMovesOrPresses_DrawsAFullBuildsFrame()
    {
        Host((session, app) =>
        {
            Press(session, KeyCode.End);
            Idle(session);
            Assert.Equal(18, app.CursorIndex);
            Assert.Equal("card-m018", Focused(session));

            // The last card: Down and Right leave the cursor where it is.
            Assert.Equal(0, FramesFor(session, Enumerable.Range(0, 20).Select(i => i % 2 == 0 ? KeyCode.Down : KeyCode.Right)));
            Assert.Equal(18, app.CursorIndex);

            // The same with the keyboard on a pressable box: the rail's door, a filter chip.
            foreach (var id in new[] { "rail-films", "filter-genre" })
            {
                Find(session, id).Focus();
                Idle(session);
                Assert.Equal(0, FramesFor(session, Enumerable.Repeat(KeyCode.Down, 10)));
                Assert.Equal(id, Focused(session));
            }

            // The chip's menu, from the menu key: the frame, and the menu in it.
            session.Window.PressKey(KeyCode.Menu);
            Assert.True(FramesDrawn(session) >= 1, "the menu key drew nothing");
            Assert.Single(session.Window.OverlayContents);
            Press(session, KeyCode.Escape);
            Idle(session);
            Assert.Empty(session.Window.OverlayContents);

            // Keys that move the cursor: one frame each, the ring and the keyboard on the card reached.
            session.Window.PressKey(KeyCode.Left);
            Assert.Equal(1, FramesDrawn(session));
            Assert.Equal(17, app.CursorIndex);
            Assert.Equal("card-m017", Focused(session));
            AssertAFullBuildDrawsTheSame(session, app, "Left");

            session.Window.PressKey(KeyCode.Up);
            Assert.Equal(1, FramesDrawn(session));
            Assert.True(app.CursorIndex < 17, "Up did not move the cursor");
            Assert.Equal("card-" + app.GridItems[app.CursorIndex].Id, Focused(session));
            AssertAFullBuildDrawsTheSame(session, app, "Up");

            // A card pressed: its page.
            session.Window.PressKey(KeyCode.Enter);
            Assert.True(FramesDrawn(session) >= 1, "Enter drew nothing");
            Settle(session);
            Assert.Equal(ApertureView.Detail, app.Current.View);
            AssertAFullBuildDrawsTheSame(session, app, "Enter");
        });
    }

    /// <summary>The frame on screen is what a build from nothing draws: the grid's cards forgotten and
    /// its rows made again, and the app and every part built.</summary>
    private static void AssertAFullBuildDrawsTheSame(HeadlessSession session, ApertureApp app, string after)
    {
        var keyed = Pixels(session);
        var cards = typeof(ApertureApp).GetField("_gridCards", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;
        cards.GetType().GetMethod("Clear")!.Invoke(cards, null);
        if (Descendants(Root(session)).OfType<VirtualListElement<ApertureApp.GridRowItem>>().FirstOrDefault() is { } grid)
            grid.InvalidateRows();
        typeof(ApertureApp).GetMethod("MarkDirty", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
            Type.EmptyTypes)!.Invoke(app, null);
        session.PumpFrames(3);
        Assert.True(keyed.AsSpan().SequenceEqual(Pixels(session)), $"the frame after {after} is not what a full build draws");
        Idle(session);
    }

    private static byte[] Pixels(HeadlessSession session)
    {
        using var image = session.Window.CapturePixels();
        using var pixels = image.PeekPixels();
        return pixels.GetPixelSpan().ToArray();
    }

    /// <summary>Frames drawn for the keys, each pressed and then sixteen pumps of 16 ms.</summary>
    private static int FramesFor(HeadlessSession session, IEnumerable<KeyCode> keys)
    {
        int frames = 0;
        foreach (var key in keys)
        {
            session.Window.PressKey(key);
            frames += FramesDrawn(session);
        }
        return frames;
    }

    /// <summary>Frames drawn over sixteen pumps of 16 ms.</summary>
    private static int FramesDrawn(HeadlessSession session)
    {
        int frames = 0;
        for (int i = 0; i < 16; i++)
            if (session.PumpFrame(TimeSpan.FromMilliseconds(16))) frames++;
        return frames;
    }

    /// <summary>Pumps until three sixteen-pump stretches in a row draw nothing: longer than the half
    /// second after which the tooltip of what has the keyboard opens.</summary>
    private static void Idle(HeadlessSession session)
    {
        for (int i = 0, quiet = 0; i < 50; i++)
        {
            quiet = FramesDrawn(session) == 0 ? quiet + 1 : 0;
            if (quiet == 3) return;
        }
        Assert.Fail("the window never went idle");
    }

    private static void Press(HeadlessSession session, KeyCode key)
    {
        session.Window.PressKey(key);
        session.PumpFrames(3);
    }

    private static string? Focused(HeadlessSession session) => session.Window.Window.FocusedElement?.AutomationId;

    private static Element Find(HeadlessSession session, string id) => Descendants(Root(session)).First(e => e.AutomationId == id);

    // ── Hosting ──────────────────────────────────────────────────────────

    /// <summary>A library of 19 films, as a real library of 18–19 holds, on its grid, with the pointer
    /// out of the window (a hover look or a tooltip is the pointer's, not the keys').</summary>
    private static void Host(Action<HeadlessSession, ApertureApp> body)
    {
        var library = new FakeMediaLibrary().AddLibrary("movies", "Films", LibraryKind.Movies);
        for (int i = 0; i < 19; i++)
            library.AddMovie($"m{i:000}", $"Film number {i:000}", "movies", 1950 + i % 70, 80 + i % 60);

        using var session = HeadlessSession.Create(1440, 900);
        var settingsPath = Path.Combine(Path.GetTempPath(), "aperture-tests", Guid.NewGuid().ToString("N"), "settings.json");
        ApertureApp? app = null;
        try
        {
            var settings = new ApertureSettings(new InMemoryCredentialStore(), settingsPath);
            app = new ApertureApp(session.Application, session.Window.Window, settings, library,
                posterHttp: new HttpClient(new NoArtwork()));
            session.Application.SetRoot(app.Mount());
            session.PumpUntil(() => session.Window.FindByAutomationId("rail-films") is not null, TimeSpan.FromSeconds(10));
            session.Window.FindByAutomationId("rail-films")!.Click();
            session.PumpUntil(() => Cards(session).Count == 19, TimeSpan.FromSeconds(10));
            Settle(session);
            session.Window.MouseLeaveWindow();
            Idle(session);
            body(session, app);
        }
        finally
        {
            app?.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(settingsPath)!, true); } catch (IOException) { }
        }
    }

    private static void Settle(HeadlessSession session)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalMilliseconds < 300) { session.PumpFrame(); Thread.Sleep(5); }
        session.PumpFrames(2);
    }

    private static List<BoxElement> Cards(HeadlessSession session) =>
        Descendants(Root(session)).OfType<BoxElement>()
            .Where(e => e.AutomationId?.StartsWith("card-", StringComparison.Ordinal) == true)
            .ToList();

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }

    private static Element Root(HeadlessSession session) =>
        (Element)typeof(HultUI.Window).GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(session.Window.Window)!;

    private sealed class NoArtwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }
}
