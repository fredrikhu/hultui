using System.Runtime.CompilerServices;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// A combo box's pending completion ends when the field leaves the window by an exit that unmounts
/// nothing and, with the focus elsewhere, blurs nothing: <c>SetRoot</c>, its overlay's close, its
/// window's close. Its busy ring kept the loop waking every frame until the source answered, and a
/// source that never answers kept the field and its tree for good. Plan 17 round 22, step 16.
/// </summary>
public sealed class ComboBoxLeavesWindowTests
{
    /// <summary>A source the test answers (or never does), honouring the token or not.</summary>
    private sealed class Source
    {
        public readonly List<CancellationToken> Tokens = [];
        public TaskCompletionSource<CompletionResult>? Pending;
        public bool IgnoresToken;

        public Task<CompletionResult> Ask(CompletionRequest request, CancellationToken ct)
        {
            Tokens.Add(ct);
            var pending = Pending = new TaskCompletionSource<CompletionResult>();
            if (!IgnoresToken) ct.Register(() => pending.TrySetCanceled(ct));
            return pending.Task;
        }
    }

    private static ComboBoxElement Combo(Source source, string text = "/us") =>
        ComboBox.New(text).CompleteWith(source.Ask);

    private static CompletionResult Items(int start, params string[] texts) =>
        new(start, texts.Select(t => new CompletionItem(t)).ToList());

    /// <summary>Passes of the application's own loop over <paramref name="seconds"/> of virtual time.</summary>
    private static int Wakes(HeadlessSession session, double seconds)
    {
        int passes = 0;
        long end = session.Time.GetTimestamp() + TimeSpan.FromSeconds(seconds).Ticks;
        session.RunLoop(() => { passes++; return session.Time.GetTimestamp() >= end; }, limit: TimeSpan.FromSeconds(seconds));
        return passes - 1;
    }

    [Fact]
    public void SetRoot_WithACompletionPending_CancelsIt_AndTheLoopGoesIdle()
    {
        using var session = HeadlessSession.Create(500, 300);
        var source = new Source();
        var combo = Combo(source);
        try
        {
            session.Window.SetRoot(Box.New().Children(combo));
            session.PumpFrame();
            combo.Focus();
            session.PumpFrame();
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame(TimeSpan.FromMilliseconds(400));
            Assert.True(combo.IsCompleting);
            Assert.True(combo.IsBusy);   // the ring turns

            session.Window.SetRoot(Box.New().Children(Text.New("elsewhere")));

            // At once, not at the ring's next tick: the window said so.
            Assert.True(source.Tokens[^1].IsCancellationRequested);
            Assert.False(combo.IsCompleting);
            Assert.False(combo.IsBusy);
            session.PumpFrame();
            Assert.False(AnimationManager.HasActiveAnimations);
            Assert.True(Wakes(session, 5) <= 1, "the loop still wakes for the ring");
        }
        finally
        {
            combo.CancelCompletion();   // a revert's ring must not tick on
        }
    }

    [Fact]
    public void AHungSource_NoLongerKeepsTheTree_AfterSetRoot()
    {
        using var session = HeadlessSession.Create(500, 300);
        var source = new Source { IgnoresToken = true };
        var (combo, tree) = ShowAndAsk(session, source);
        session.Window.SetRoot(Box.New().Children(Text.New("elsewhere")));
        session.PumpFrames(2);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(combo.IsAlive, "the hung request kept the field");
        Assert.False(tree.IsAlive, "the hung request kept the field's tree");
        GC.KeepAlive(source.Pending);   // the source still holds its task, as a hung call would
    }

    /// <summary>Shows a field in a tree, starts a request without focusing it (the focus would hold
    /// the field), and hands back only weak references.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Combo, WeakReference Tree) ShowAndAsk(HeadlessSession session, Source source)
    {
        var combo = Combo(source);
        var tree = Box.New().Children(Box.New().Children(combo));
        session.Window.SetRoot(tree);
        session.PumpFrame();
        _ = combo.CompleteAsync();
        session.PumpFrame();
        Assert.True(combo.IsCompleting);
        return (new WeakReference(combo), new WeakReference(tree));
    }

    /// <summary>A host that tells nothing when it lets go of a tree: the window does, but the field
    /// must not count on every host doing so.</summary>
    private sealed class SilentHost : IOverlayHost
    {
        public OverlayHandle ShowOverlay(Element content, float x, float y, bool dismissOnOutsideClick = true,
            bool hitTestable = true, Action? onDismissed = null, bool modal = false) => new() { Id = 1 };
        public void CloseOverlay(OverlayHandle handle) { }
        public void UpdateOverlayPosition(OverlayHandle handle, float x, float y) { }
        public Theme? ActiveTheme => Theme.Light;
    }

    [Fact]
    public void TheBusyDelay_AfterTheFieldLeft_StartsNoRing_AndEndsTheRequest()
    {
        using var session = HeadlessSession.Create(500, 300);
        var source = new Source();
        var combo = Combo(source);
        var root = Box.New().Children(combo);
        try
        {
            root.OverlayHost = new SilentHost();
            _ = combo.CompleteAsync();
            Assert.True(combo.IsCompleting);
            root.OverlayHost = null;   // let go of, as SetRoot lets go of a root it replaces

            session.PumpFrame(TimeSpan.FromMilliseconds(349));
            session.PumpFrame(TimeSpan.FromMilliseconds(2));

            Assert.False(combo.IsBusy);
            Assert.False(combo.IsCompleting);
            Assert.True(source.Tokens[^1].IsCancellationRequested);
        }
        finally
        {
            combo.CancelCompletion();
        }
    }

    [Fact]
    public void TheRing_StopsAtItsFirstTickAfterTheFieldLeft()
    {
        using var session = HeadlessSession.Create(500, 300);
        var source = new Source();
        var combo = Combo(source);
        var root = Box.New().Children(combo);
        try
        {
            root.OverlayHost = new SilentHost();
            _ = combo.CompleteAsync();
            session.PumpFrame(TimeSpan.FromMilliseconds(400));
            session.PumpFrame();
            Assert.True(combo.IsBusy);

            root.OverlayHost = null;
            session.PumpFrame();

            Assert.False(combo.IsBusy);
            Assert.False(combo.IsCompleting);
            Assert.True(source.Tokens[^1].IsCancellationRequested);
        }
        finally
        {
            combo.CancelCompletion();
        }
    }

    [Fact]
    public void ClosingTheOverlayItIsIn_EndsAPendingCompletion_WithTheFocusElsewhere()
    {
        using var session = HeadlessSession.Create(500, 300);
        var source = new Source();
        var combo = Combo(source);
        try
        {
            session.Window.SetRoot(Box.New().Children(Text.New("page")));
            var handle = session.Window.Window.ShowOverlay(Box.New().Children(combo), 20, 20, dismissOnOutsideClick: false);
            session.PumpFrame();
            _ = combo.CompleteAsync();
            Assert.True(combo.IsCompleting);

            session.Window.Window.CloseOverlay(handle);

            Assert.True(source.Tokens[^1].IsCancellationRequested);
            Assert.False(combo.IsCompleting);
        }
        finally
        {
            combo.CancelCompletion();
        }
    }

    [Fact]
    public void ClosingItsWindow_EndsAPendingCompletion()
    {
        using var session = HeadlessSession.Create(500, 300);
        var source = new Source();
        var combo = Combo(source);
        try
        {
            var second = session.CreateWindow("second", 400, 300);
            second.SetRoot(Box.New().Children(combo));
            session.PumpFrame();
            combo.Focus();
            session.PumpFrame();
            _ = combo.CompleteAsync();
            session.PumpFrame(TimeSpan.FromMilliseconds(400));
            Assert.True(combo.IsBusy);

            second.Window.Close();
            session.PumpFrame();   // the closed window is disposed at the end of the frame

            Assert.True(source.Tokens[^1].IsCancellationRequested);
            Assert.False(combo.IsCompleting);
            Assert.False(combo.IsBusy);
            session.PumpFrame();
            Assert.False(AnimationManager.HasActiveAnimations);
        }
        finally
        {
            combo.CancelCompletion();
        }
    }

    [Fact]
    public void AnAnswerInTheWindow_IsStillApplied_AndListed_ThoughAnOverlayCameAndWent()
    {
        using var session = HeadlessSession.Create(500, 300);
        var source = new Source();
        var combo = Combo(source, "d");
        try
        {
            session.Window.SetRoot(Box.New().Children(combo));
            session.PumpFrame();
            combo.Focus();
            session.PumpFrame();
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame(TimeSpan.FromMilliseconds(400));
            Assert.True(combo.IsBusy);

            // An overlay's close asks the window what it still shows: the field, still.
            var tip = session.Window.Window.ShowOverlay(Text.New("tip"), 0, 0);
            session.PumpFrame();
            session.Window.Window.CloseOverlay(tip);
            session.PumpFrame();
            Assert.True(combo.IsCompleting);
            Assert.False(source.Tokens[^1].IsCancellationRequested);

            source.Pending!.SetResult(Items(0, "docs/", "downloads/"));
            session.PumpFrame();
            Assert.Equal("do", combo.Text);
            Assert.False(combo.IsBusy);

            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame();
            Assert.Equal(ComboListKind.Completions, combo.OpenList);

            // Typing still cancels a newer request, as before.
            session.Window.PressKey(KeyCode.Escape);
            session.Window.TypeText("w");
            session.PumpFrame();
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame();
            Assert.True(combo.IsCompleting);
            session.Window.TypeText("n");
            session.PumpFrame();
            Assert.True(source.Tokens[^1].IsCancellationRequested);
            Assert.False(combo.IsCompleting);
        }
        finally
        {
            combo.CancelCompletion();
        }
    }
}
