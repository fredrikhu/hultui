using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <c>Application.UnhandledException</c> (plan 25, A1): what an app's code throws is told with where
/// it came from; handled, the loop goes on with the state <see cref="UnhandledExceptionSource"/>
/// describes; not handled, it leaves <c>Run()</c>, as it does with nobody listening.
/// </summary>
/// <remarks>The three sources that never end the application are here for the reader's action and in
/// <c>WindowsHiddenExceptionTests</c> (HultUI.Platform.SDL3.Tests) for OLE and the size loop.</remarks>
public sealed class UnhandledExceptionTests
{
    private sealed class Boom(string what = "boom") : Exception(what);

    private static readonly SKColor Red = new(255, 0, 0), Green = new(0, 128, 0);

    /// <summary>A session, what its application was told, and whether it handles it.</summary>
    private sealed class Rig : IDisposable
    {
        public HeadlessSession Session { get; } = HeadlessSession.Create(300, 200);
        public List<UnhandledExceptionReport> Told { get; } = [];
        public Application App => Session.Application;
        public HeadlessWindow Window => Session.Window;
        public Action<UnhandledExceptionReport>? Then;

        public Rig(bool handle = true)
        {
            App.UnhandledException += e =>
            {
                Told.Add(e);
                Then?.Invoke(e);
                e.Handled = handle;
            };
        }

        public Rig Show(Element root)
        {
            Window.SetRoot(root);
            Session.PumpFrame();
            return this;
        }

        public UnhandledExceptionReport One(UnhandledExceptionSource source, Element? element = null)
        {
            var one = Assert.Single(Told);
            Assert.IsType<Boom>(one.Exception);
            Assert.Equal(source, one.Source);
            Assert.Same(element, one.Element);
            Assert.Contains(nameof(UnhandledExceptionTests), one.Exception.StackTrace);
            return one;
        }

        public SKColor PixelAt(int x, int y)
        {
            using var image = Window.CapturePixels();
            using var bitmap = SKBitmap.FromImage(image);
            return bitmap.GetPixel(x, y);
        }

        /// <summary>Runs the real loop, with <paramref name="act"/> in its first wait.</summary>
        public void Run(Action act)
        {
            bool acted = false;
            int passes = 0;
            Session.RunLoop(() => acted && ++passes > 5, TimeSpan.FromMilliseconds(5),
                () => { if (!acted) { acted = true; act(); } });
        }

        public void Dispose() => Session.Dispose();
    }

    /// <summary>Builds "Revision n" and its child component, unless told to throw.</summary>
    private sealed class Page : Component
    {
        public Signal<int> Rev { get; } = new(0);
        public Predicate<int> Fails { get; set; } = _ => false;
        public Inner Child { get; } = new();
        public int Builds { get; private set; }

        public override Element Build()
        {
            Builds++;
            int rev = Rev.Value;
            // The child is already placed in the tree that is lost.
            var child = Child.Mount();
            if (Fails(rev)) throw new Boom("build");
            return Flex.Column().Children(Text.New($"Revision {rev}"), child);
        }
    }

    private sealed class Inner : Component
    {
        public Signal<int> Count { get; } = new(0);
        public override Element Build() => Text.New($"Count {Count.Value}");
    }

    private sealed class Notice : Component
    {
        public Signal<string> Message { get; } = new("");
        public override Element Build() => Text.New(Message.Value);
    }

    private static CanvasElement Fill(Func<SKColor> color, Func<bool>? fails = null, Action? drawn = null) =>
        Canvas.New(c =>
        {
            drawn?.Invoke();
            c.DrawRect(new Rect(0, 0, 40, 100), Of(color()));
            if (fails?.Invoke() == true) throw new Boom("draw");
            c.DrawRect(new Rect(40, 0, 60, 100), Of(color()));
        }).Width(100).Height(100);

    private static Color Of(SKColor c) => new(c.Red, c.Green, c.Blue);

    // ──── Event handlers ────

    [Fact]
    public void AHandlerThatThrows_Handled_KeepsWhatItWrote_AndSkipsTheRestOfTheRoute()
    {
        using var rig = new Rig();
        var page = new Page();
        int outer = 0;
        var button = Button.New("Save").OnClick(_ =>
        {
            page.Rev.Value++;
            throw new Boom();
        });
        rig.Show(Flex.Column().OnClick(_ => outer++).Children(page.Mount(), button));

        rig.Window.Click(button);
        rig.One(UnhandledExceptionSource.EventHandler, button);
        Assert.Equal(0, outer);
        Assert.True(rig.Session.PumpFrame(), "what the handler wrote is drawn");
        Assert.NotNull(rig.Window.FindByText("Revision 1"));

        // The dispatch closed its batch: a write builds at once again. And the next click runs.
        page.Rev.Value = 5;
        Assert.Equal(3, page.Builds);
        rig.Window.Click(button);
        Assert.Equal(2, rig.Told.Count);
        Assert.Equal(6, page.Rev.Value);
    }

    [Fact]
    public void AHandlerThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        var button = Button.New("Save").OnClick(_ => throw new Boom());
        rig.Show(button);

        Assert.Throws<Boom>(() => rig.Run(() => rig.Window.Click(button)));
        rig.One(UnhandledExceptionSource.EventHandler, button);
    }

    [Fact]
    public void WithNobodyListening_WhatAHandlerThrows_LeavesRun_AsItAlwaysHas()
    {
        using var rig = new Rig();
        using var other = HeadlessSession.Create(300, 200);
        var button = Button.New("Save").OnClick(_ => throw new Boom());
        other.Window.SetRoot(button);
        other.PumpFrame();

        // The listener is the other application's.
        Assert.Throws<Boom>(() => other.Window.Click(button));
        Assert.Empty(rig.Told);
    }

    [Fact]
    public void AListenerTakenAway_IsToldNothing()
    {
        using var session = HeadlessSession.Create(300, 200);
        int told = 0;
        Action<UnhandledExceptionReport> listen = e => { told++; e.Handled = true; };
        session.Application.UnhandledException += listen;
        var button = Button.New("Save").OnClick(_ => throw new Boom());
        session.Window.SetRoot(button);
        session.PumpFrame();

        session.Window.Click(button);
        Assert.Equal(1, told);
        session.Application.UnhandledException -= listen;
        Assert.Throws<Boom>(() => session.Window.Click(button));
        Assert.Equal(1, told);
    }

    [Fact]
    public void AWindowEventThatThrows_IsToldWithNoElement_AndHoldsNothingUp()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        var window = rig.Window.Window;
        bool resized = false;
        window.Activated += () => throw new Boom();
        window.Resized += () => resized = true;
        window.PlatformWindow.LastResizeRenderTick = 0;

        rig.Window.Activate();
        Application.InvokeOnMainThread(() => rig.Window.SetClientSize(280, 180));
        rig.Session.PumpFrames(3);
        rig.One(UnhandledExceptionSource.EventHandler);
        Assert.True(resized);
    }

    [Fact]
    public void AWindowEventThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        rig.Show(Box.New());
        rig.Window.Window.Activated += () => throw new Boom();
        Assert.Throws<Boom>(() => rig.Run(rig.Window.Activate));
        rig.One(UnhandledExceptionSource.EventHandler);
    }

    [Fact]
    public void ACloseRequestedHandlerThatThrows_LeavesTheWindowOpen()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        bool fails = true;
        rig.Window.Window.CloseRequested += _ => { if (fails) throw new Boom(); };

        rig.Window.AskToClose();
        rig.Session.PumpFrame();
        rig.One(UnhandledExceptionSource.EventHandler);
        Assert.True(rig.Window.Window.IsOpen);

        fails = false;
        rig.Window.AskToClose();
        rig.Session.PumpFrame();
        Assert.False(rig.Window.Window.IsOpen);
    }

    [Fact]
    public void AnOverlaysDismissCallbackThatThrows_DoesNotKeepTheOthersOpen()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        int dismissed = 0;
        IOverlayHost host = rig.Window.Window;
        host.ShowOverlay(Box.New().Width(20).Height(20), 10, 10, onDismissed: () => dismissed++);
        host.ShowOverlay(Box.New().Width(20).Height(20), 50, 10, onDismissed: () => throw new Boom());
        rig.Session.PumpFrame();

        rig.Window.Deactivate();
        rig.Session.PumpFrame();
        rig.One(UnhandledExceptionSource.EventHandler);
        Assert.Equal(1, dismissed);
        Assert.Empty(rig.Window.OverlayContents);
    }

    [Fact]
    public void AMenuItemsActionThatThrows_IsAnEventHandler()
    {
        using var rig = new Rig();
        var page = new Page();
        rig.Show(Flex.Column().Children(page.Mount()));
        rig.Window.Window.OpenContextMenu(
            [new ContextMenuItem { Label = "Delete", Action = () => { page.Rev.Value = 1; throw new Boom(); } }], new Point(20, 20));
        rig.Session.PumpFrame();

        rig.Window.PressKey(KeyCode.Down);
        rig.Window.PressKey(KeyCode.Enter);
        rig.Session.PumpFrame();
        Assert.IsType<Boom>(Assert.Single(rig.Told).Exception);
        Assert.Equal(UnhandledExceptionSource.EventHandler, rig.Told[0].Source);
        Assert.NotNull(rig.Window.FindByText("Revision 1"));
        Assert.Empty(rig.Window.OverlayContents);
    }

    // ──── Builds ────

    [Fact]
    public void ABuildThatThrows_Handled_KeepsThePreviousContent_AndTheNextChangeTriesAgain()
    {
        using var rig = new Rig();
        var page = new Page { Fails = rev => rev == 1 };
        var host = page.Mount();
        rig.Show(Flex.Column().Children(host));
        var child = page.Child.Mount();

        page.Rev.Value = 1;
        rig.Session.PumpFrame();
        rig.One(UnhandledExceptionSource.Build, host);
        Assert.NotNull(rig.Window.FindByText("Revision 0"));
        // The child component the lost tree had taken is back, and still live.
        page.Child.Count.Value = 7;
        rig.Session.PumpFrame();
        Assert.True(child.IsHosted);
        Assert.NotNull(rig.Window.FindByText("Count 7"));

        page.Rev.Value = 2;
        rig.Session.PumpFrame();
        Assert.NotNull(rig.Window.FindByText("Revision 2"));
        Assert.Single(rig.Told);
    }

    [Fact]
    public void ABuildThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        var page = new Page { Fails = rev => rev == 1 };
        var host = page.Mount();
        rig.Show(Flex.Column().Children(host));
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() => page.Rev.Value = 1)));
        rig.One(UnhandledExceptionSource.Build, host);
    }

    [Fact]
    public void AFirstBuildThatThrows_Handled_IsAnEmptyBox_UntilTheNextChange()
    {
        using var rig = new Rig();
        var page = new Page { Fails = rev => rev == 0 };
        var host = page.Mount();
        rig.One(UnhandledExceptionSource.Build, host);
        rig.Show(Flex.Column().Children(host, Text.New("Beside")));
        Assert.Empty(host.Children);
        Assert.NotNull(rig.Window.FindByText("Beside"));

        page.Rev.Value = 1;
        rig.Session.PumpFrame();
        Assert.NotNull(rig.Window.FindByText("Revision 1"));
        Assert.Single(rig.Told);
    }

    /// <summary>A page that shows a child component once <see cref="Open"/> is set.</summary>
    private sealed class Opener(Func<Component> child) : Component
    {
        public Signal<bool> Open { get; } = new(false);
        public Signal<string> Error { get; } = new("");

        public override Element Build() => Flex.Column().Children(
            Text.New($"Error: {Error.Value}"),
            Open.Value ? child().Mount() : Text.New("Closed"));
    }

    [Fact]
    public void AFirstBuildThatThrowsInsideAnotherBuild_IsToldWhenThatIsOver_SoTheAnswerShows()
    {
        using var rig = new Rig();
        var page = new Page { Fails = rev => rev == 0 };
        var opener = new Opener(() => page);
        rig.Then = e => opener.Error.Value = e.Exception.Message;
        rig.Show(opener.Mount());

        opener.Open.Value = true;
        rig.One(UnhandledExceptionSource.Build, page.Host);
        rig.Session.PumpFrame();
        // The build that placed the broken page read Error, and was running when it threw.
        Assert.NotNull(rig.Window.FindByText("Error: build"));
        Assert.Null(rig.Window.FindByText("Closed"));
    }

    [Fact]
    public void AFirstBuildInsideAnotherBuild_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        var opener = new Opener(() => new Page { Fails = _ => true });
        rig.Show(opener.Mount());
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() => opener.Open.Value = true)));
        Assert.Equal(UnhandledExceptionSource.Build, Assert.Single(rig.Told).Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARowTemplateThatThrows_Handled_LeavesAnEmptyRow_AndARebuildTriesAgain(bool keepsRows)
    {
        using var rig = new Rig();
        bool fails = true;
        Element Row(string item) => item == "b" && fails ? throw new Boom("row") : Text.New(item);
        var rebuild = new Signal<int>(0);
        VirtualListElement<string>? list = null;
        var page = new Built(() =>
        {
            _ = rebuild.Value;
            var made = new VirtualListElement<string>().Items(["a", "b", "c"]).ItemHeight(20).Width(200).Height(100);
            made = keepsRows ? made.RenderWith((item, _) => Row(item)) : made.RenderWith(Row);
            list ??= made;
            return made;
        });
        rig.Show(page.Mount());

        rig.One(UnhandledExceptionSource.Build, list);
        Assert.Equal(["a", "c"], Texts(list!));
        rig.Session.PumpFrames(3);
        Assert.Single(rig.Told);

        fails = false;
        rebuild.Value++;
        rig.Session.PumpFrame();
        Assert.Equal(["a", "b", "c"], Texts(list!).Order());
    }

    [Fact]
    public void ARowTemplateThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        Element Row(string item) => throw new Boom("row");
        rig.Window.SetRoot(new VirtualListElement<string>().Items(["a"]).ItemHeight(20).Width(200).Height(100).RenderWith(Row));
        Assert.Throws<Boom>(() => rig.Run(() => { }));
        Assert.Equal(UnhandledExceptionSource.Build, Assert.Single(rig.Told).Source);
    }

    private static IEnumerable<string> Texts(Element element) =>
        element.Children.SelectMany(child => child is TextElement text ? [text.Content] : Texts(child));

    private sealed class Built(Func<Element> build) : Component
    {
        public override Element Build() => build();
    }

    // ──── Mounting ────

    private sealed class Mounting : Component
    {
        public bool MountFails { get; set; }
        public bool UnmountFails { get; set; }
        public int Mounts { get; private set; }
        public Signal<int> Rev { get; } = new(0);
        public override Element Build() => Text.New($"Mounted {Rev.Value}");

        protected internal override void OnMount()
        {
            Mounts++;
            if (MountFails) throw new Boom("mount");
        }

        protected internal override void OnUnmount()
        {
            if (UnmountFails) throw new Boom("unmount");
        }
    }

    [Fact]
    public void AMountThatThrows_Handled_IsAnEmptyBox_UntilItIsPutInAgain()
    {
        using var rig = new Rig();
        var part = new Mounting { MountFails = true };
        var host = part.Mount();
        var column = Flex.Column().Children(Text.New("Beside"), host);
        rig.Show(column);

        rig.One(UnhandledExceptionSource.Mount, host);
        Assert.NotNull(rig.Window.FindByText("Beside"));
        Assert.Empty(host.Children);
        part.Rev.Value = 1;
        Assert.Empty(host.Children);

        part.MountFails = false;
        column.RemoveChild(host);
        column.AddChild(host);
        rig.Session.PumpFrame();
        Assert.NotNull(rig.Window.FindByText("Mounted 1"));
        Assert.Equal(2, part.Mounts);
        Assert.Single(rig.Told);
    }

    [Fact]
    public void AMountThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        var opener = new Opener(() => new Mounting { MountFails = true });
        rig.Show(opener.Mount());
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() => opener.Open.Value = true)));
        Assert.Equal(UnhandledExceptionSource.Mount, Assert.Single(rig.Told).Source);
    }

    [Fact]
    public void AnUnmountThatThrows_Handled_IsGoneAllTheSame()
    {
        using var rig = new Rig();
        var part = new Mounting { UnmountFails = true };
        var host = part.Mount();
        var opener = new Opener(() => part);
        opener.Open.Value = true;
        rig.Show(opener.Mount());
        Assert.NotNull(rig.Window.FindByText("Mounted 0"));

        opener.Open.Value = false;
        rig.Session.PumpFrame();
        rig.One(UnhandledExceptionSource.Mount, host);
        Assert.NotNull(rig.Window.FindByText("Closed"));
        Assert.Null(rig.Window.FindByText("Mounted 0"));
        Assert.Null(part.Host);
    }

    // ──── Effects ────

    [Fact]
    public void AnEffectThatThrows_Handled_IsStillSubscribed_AndTheOthersRun()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        var count = new Signal<int>(0);
        var seen = new List<int>();
        int others = 0;
        using var effect = new Effect(() =>
        {
            int now = count.Value;
            if (now == 1) throw new Boom();
            seen.Add(now);
        });
        using var other = new Effect(() => { _ = count.Value; others++; });

        count.Value = 1;
        rig.One(UnhandledExceptionSource.Effect);
        Assert.Equal(2, others);
        count.Value = 2;
        Assert.Equal([0, 2], seen);
        Assert.Single(rig.Told);
    }

    [Fact]
    public void AComputedThatThrows_IsToldWhereItWasRead_AndRunsAgain()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        var count = new Signal<int>(0);
        var half = new Computed<int>(() => count.Value % 2 == 0 ? count.Value / 2 : throw new Boom("odd"));
        var seen = new List<int>();
        using var effect = new Effect(() => seen.Add(half.Value));

        count.Value = 1;
        rig.One(UnhandledExceptionSource.Effect);
        count.Value = 4;
        Assert.Equal([0, 2], seen);

        var label = Button.New("x").OnClick(e => { count.Value = 3; seen.Add(half.Value); });
        rig.Show(label);
        rig.Told.Clear();
        rig.Window.Click(label);
        // The click's read, and the effect's when the click's writes were flushed.
        Assert.Equal([UnhandledExceptionSource.EventHandler, UnhandledExceptionSource.Effect], rig.Told.Select(t => t.Source));
    }

    [Fact]
    public void AnEffectThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        rig.Show(Box.New());
        var count = new Signal<int>(0);
        using var effect = new Effect(() => { if (count.Value == 1) throw new Boom(); });
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() => count.Value = 1)));
        rig.One(UnhandledExceptionSource.Effect);
    }

    [Fact]
    public void EffectsThatSetEachOtherOffForEver_AreToldOnce_AndTheAnswerShows()
    {
        using var rig = new Rig();
        var notice = new Notice();
        rig.Then = e => notice.Message.Value = "Stopped";
        rig.Show(notice.Mount());
        var a = new Signal<int>(0);
        var b = new Signal<int>(0);
        bool loop = false;
        int runs = 0;
        using var one = new Effect(() => { runs++; int v = a.Value; if (loop) b.Value = v + 1; });
        using var two = new Effect(() => { runs++; int v = b.Value; if (loop) a.Value = v + 1; });

        loop = true;
        a.Value = 1;
        var told = Assert.Single(rig.Told);
        Assert.Equal(UnhandledExceptionSource.Effect, told.Source);
        Assert.IsType<InvalidOperationException>(told.Exception);
        rig.Session.PumpFrame();
        Assert.NotNull(rig.Window.FindByText("Stopped"));

        // Both still hear of a change.
        loop = false;
        int ran = runs;
        a.Value = -1;
        b.Value = -1;
        Assert.Equal(ran + 2, runs);
    }

    // ──── Posted work ────

    [Fact]
    public void PostedWorkThatThrows_Handled_IsDropped_AndTheRestRunsInOrder()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        var ran = new List<int>();
        Application.InvokeOnMainThread(() => ran.Add(1));
        Application.InvokeOnMainThread(() => { ran.Add(2); throw new Boom(); });
        Application.InvokeOnMainThread(() => ran.Add(3));
        rig.Session.PumpFrame();
        Assert.Equal([1, 2, 3], ran);
        rig.One(UnhandledExceptionSource.PostedWork);
        rig.Session.PumpFrame();
        Assert.Equal(3, ran.Count);
    }

    [Fact]
    public void TheRestOfAnAsyncVoidMethodThatThrows_IsPostedWork()
    {
        using var rig = new Rig();
        var button = Button.New("Load").OnClick(async _ =>
        {
            await Task.Yield();
            throw new Boom();
        });
        rig.Show(button);
        rig.Run(() => rig.Window.Click(button));
        rig.One(UnhandledExceptionSource.PostedWork);
    }

    [Fact]
    public void PostedWorkThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        rig.Show(Box.New());
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() => throw new Boom())));
        rig.One(UnhandledExceptionSource.PostedWork);
    }

    [Fact]
    public void APostFrameCallbackThatThrows_Handled_LetsTheOthersRun()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        int after = 0;
        rig.Window.Window.RequestPostFrameCallback(() => throw new Boom());
        rig.Window.Window.RequestPostFrameCallback(() => after++);
        rig.Session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
        rig.One(UnhandledExceptionSource.PostedWork);
        Assert.Equal(1, after);
    }

    // ──── Animations ────

    [Fact]
    public void AnAnimationStepThatThrows_Handled_EndsThatOne_AndTheOthersKeepTheirStep()
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        int steps = 0;
        float before = 0, after = 0;
        Animate.Value(0f, 1f, v => before = v).Duration(1f).Start();
        var broken = Animate.Value(0f, 1f, _ => { steps++; throw new Boom(); }).Duration(1f).Start();
        Animate.Value(0f, 1f, v => after = v).Duration(1f).Start();

        rig.Session.PumpFrame(TimeSpan.FromMilliseconds(100));
        rig.One(UnhandledExceptionSource.Animation);
        Assert.True(before > 0);
        Assert.Equal(before, after);
        Assert.True(broken.IsComplete);
        rig.Session.PumpFrame(TimeSpan.FromMilliseconds(100));
        Assert.Equal(1, steps);
        Assert.Equal(before, after);
        Assert.Single(rig.Told);
    }

    [Fact]
    public void AnAnimationStepThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        rig.Show(Box.New());
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() =>
            Animate.Value(0f, 1f, _ => throw new Boom()).Duration(1f).Start())));
        rig.One(UnhandledExceptionSource.Animation);
    }

    // ──── Drawing ────

    [Fact]
    public void ADrawThatThrows_Handled_LeavesThatElementOut_UntilItChanges()
    {
        using var rig = new Rig();
        bool fails = false;
        int draws = 0;
        var broken = Fill(() => Red, () => fails, () => draws++);
        var beside = Fill(() => Green);
        // The broken one inside a clip and a fade: neither may outlive the draw it was pushed in.
        rig.Show(Flex.Row().Children(
            Box.New().Overflow(Overflow.Hidden).Opacity(0.5f).Width(100).Height(100).Children(broken), beside));
        Assert.Equal(1, draws);

        fails = true;
        broken.MarkPaintDirty();
        rig.Session.PumpFrame();
        rig.One(UnhandledExceptionSource.Draw, broken);
        Assert.Equal(2, draws);
        // Not the half it had drawn, and what comes after it is whole.
        Assert.Equal(rig.PixelAt(250, 150), rig.PixelAt(20, 50));
        Assert.Equal(Green, rig.PixelAt(150, 50));

        // Not tried by frames that are for something else.
        beside.MarkPaintDirty();
        rig.Session.PumpFrame();
        rig.Session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
        Assert.Equal(2, draws);
        Assert.Single(rig.Told);

        fails = false;
        broken.MarkPaintDirty();
        rig.Session.PumpFrame();
        Assert.Equal(3, draws);
        Assert.NotEqual(rig.PixelAt(250, 150), rig.PixelAt(20, 50));
        Assert.Single(rig.Told);
    }

    [Fact]
    public void AnElementLeftOut_IsDrawnAgain_AtAnotherSize_AndAfterARebuild()
    {
        using var rig = new Rig();
        bool fails = true;
        int draws = 0;
        var width = new Signal<float>(80);
        var rebuild = new Signal<int>(0);
        var spacer = Box.New().Width(50).Height(20).FlexShrink(0);
        var page = new Built(() =>
        {
            _ = rebuild.Value;
            return Canvas.New(_ => { draws++; if (fails) throw new Boom("draw"); }).FlexGrow(1).Height(50);
        });
        var root = Flex.Row().Children(page.Mount().FlexGrow(1), spacer);
        rig.Show(root);
        Assert.Equal(1, draws);

        // Its box changes because its neighbour's does; it is not marked itself.
        spacer.Box.Width = 100;
        spacer.MarkLayoutDirty();
        rig.Session.PumpFrame();
        Assert.Equal(2, draws);
        Assert.Equal(2, rig.Told.Count);

        fails = false;
        rebuild.Value++;
        rig.Session.PumpFrame();
        Assert.Equal(3, draws);
        Assert.Equal(2, rig.Told.Count);
    }

    [Fact]
    public void SeveralDrawsThatThrow_InTheRootAndAnOverlay_AreAllLeftOut_InOneFrame()
    {
        using var rig = new Rig();
        var first = Fill(() => Red, () => true);
        var second = Fill(() => Red, () => true);
        var over = Fill(() => Red, () => true);
        rig.Window.SetRoot(Flex.Row().Children(first, second, Fill(() => Green)));
        ((IOverlayHost)rig.Window.Window).ShowOverlay(over, 0, 100);
        Assert.True(rig.Session.PumpFrame());

        Assert.Equal([first, second, over], rig.Told.Select(t => t.Element));
        Assert.All(rig.Told, t => Assert.Equal(UnhandledExceptionSource.Draw, t.Source));
        Assert.Equal(Green, rig.PixelAt(250, 50));
        rig.Session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
        Assert.Equal(3, rig.Told.Count);
    }

    [Fact]
    public void WhatTheAppChangesWhenToldOfADraw_IsDrawnInTheNextFrame()
    {
        using var rig = new Rig();
        var notice = new Notice();
        rig.Then = e => notice.Message.Value = "Could not draw";
        rig.Window.SetRoot(Flex.Row().Children(Fill(() => Red, () => true), notice.Mount()));
        rig.Session.PumpFrame();
        Assert.Single(rig.Told);
        Assert.True(rig.Session.PumpFrame(), "the answer marked nothing the frame did not clear");
        Assert.NotNull(rig.Window.FindByText("Could not draw"));
    }

    [Fact]
    public void ADraggedVisualThatFailsToDraw_IsToldOnce_NotOnEveryFrameOfTheDrag()
    {
        using var rig = new Rig();
        var source = Box.New().Width(50).Height(50).Draggable()
            .OnDragStart(e => e.DragVisual = Fill(() => Red, () => true));
        rig.Show(source);
        rig.Window.MouseDown(20, 20);
        for (int i = 1; i <= 6; i++)
        {
            rig.Window.MoveMouse(20 + i * 10, 20 + i * 10);
            rig.Session.PumpFrame();
        }
        Assert.Equal(UnhandledExceptionSource.Draw, Assert.Single(rig.Told).Source);
        rig.Window.MouseUp(80, 80);
    }

    [Fact]
    public void ADrawThatThrows_NotHandled_LeavesRun()
    {
        using var rig = new Rig(handle: false);
        var broken = Fill(() => Red, () => true);
        rig.Window.SetRoot(Flex.Row().Children(broken));
        Assert.Throws<Boom>(() => rig.Run(() => { }));
        rig.One(UnhandledExceptionSource.Draw, broken);
    }

    // ──── A live resize ────

    [Fact]
    public void WhatALiveResizeFrameRuns_IsToldInsideIt_AndItsFrameIsDrawn()
    {
        using var rig = new Rig();
        bool fails = false;
        var broken = Fill(() => Red, () => fails);
        var page = new Page { Fails = rev => rev == 1 };
        var host = page.Mount();
        rig.Show(Flex.Row().Children(broken, Fill(() => Green), host));
        var window = rig.Window.Window;
        window.Resized += () => page.Rev.Value = 1;

        fails = true;
        broken.MarkPaintDirty();
        window.PlatformWindow.ResizePending = true;
        window.PlatformWindow.LiveResizeFrame!();
        Assert.Equal([(UnhandledExceptionSource.Build, (Element)host), (UnhandledExceptionSource.Draw, broken)],
            rig.Told.Select(t => (t.Source, t.Element!)));
        Assert.False(window.PlatformWindow.ResizePending);
        Assert.Equal(Green, rig.PixelAt(150, 50));
    }

    // ──── What a reader asked for ────

    /// <summary>Runs <paramref name="act"/> with stderr read.</summary>
    private static string Stderr(Action act)
    {
        var before = Console.Error;
        var log = new StringWriter();
        Console.SetError(log);
        try { act(); }
        finally { Console.SetError(before); }
        return log.ToString();
    }

    private static (VirtualListElement<string> List, Element Root) Activating()
    {
        var list = new VirtualListElement<string>().Items(["a", "b"]).ItemHeight(20).Width(200).Height(100)
            .RenderWith((string s) => Text.New(s));
        list.OnItemActivate = _ => throw new Boom("activate");
        return (list, Flex.Column().Children(list));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadersActionThatThrows_NeverEndsTheApplication_HandledOrNot(bool handle)
    {
        using var rig = new Rig(handle);
        var (list, root) = Activating();
        rig.Show(root);
        var router = rig.Window.InstallActionRouter();

        var log = Stderr(() => rig.Run(() => router.InvokeElement(VirtualItemId.For(list.Id, 1))));
        rig.One(UnhandledExceptionSource.AccessibilityAction);
        if (handle) Assert.Empty(log);
        else Assert.Contains("activate", log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHandlerAReaderSetOff_IsToldAsTheHandler_Once_AndNeverEndsTheApplication(bool handle)
    {
        using var rig = new Rig(handle);
        var button = Button.New("Save").OnClick(_ => throw new Boom("click"));
        rig.Show(button);
        var router = rig.Window.InstallActionRouter();

        var log = Stderr(() => rig.Run(() => router.InvokeElement(button.Id)));
        rig.One(UnhandledExceptionSource.EventHandler, button);
        if (handle) Assert.Empty(log);
        else Assert.Contains("click", log);
    }

    [Fact]
    public void AReadersActionThatThrows_WithNobodyListening_IsWrittenToStderr()
    {
        using var session = HeadlessSession.Create(300, 200);
        var (list, root) = Activating();
        session.Window.SetRoot(root);
        session.PumpFrame();
        var router = session.Window.InstallActionRouter();
        router.InvokeElement(VirtualItemId.For(list.Id, 0));
        Assert.Contains("activate", Stderr(() => session.PumpFrame()));
    }

    // ──── The listener ────

    [Fact]
    public void AListenerThatThrows_IsWrittenToStderr_AndWhatItWasToldLeavesRun()
    {
        using var rig = new Rig();
        rig.Then = _ => throw new InvalidOperationException("the listener's own");
        var button = Button.New("Save").OnClick(_ => throw new Boom());
        rig.Show(button);

        var log = Stderr(() => Assert.Throws<Boom>(() => rig.Run(() => rig.Window.Click(button))));
        Assert.Contains("the listener's own", log);
        Assert.Single(rig.Told);
    }

    [Fact]
    public void TheListener_MayOpenAWindow_WhereverTheErrorCameFrom()
    {
        using var rig = new Rig();
        rig.Then = _ => rig.App.CreateWindow("Error", 200, 100).SetRoot(Text.New("Something went wrong"));
        var button = Button.New("Save").OnClick(_ => throw new Boom());
        rig.Show(Flex.Row().Children(button, Fill(() => Red, () => rig.Told.Count == 1)));
        var router = rig.Window.InstallActionRouter();
        rig.Window.Window.Activated += () => throw new Boom();

        rig.Window.Activate();
        rig.Session.PumpFrame();
        rig.Window.Window.Root!.MarkPaintDirty();
        rig.Session.PumpFrames(2);
        router.InvokeElement(button.Id);
        rig.Session.PumpFrame();
        Assert.True(rig.Told.Count >= 2, $"told {rig.Told.Count}");
        Assert.Equal(rig.Told.Count + 1, rig.App.Windows.Count);
    }

    /// <summary>A message box under a host whose timer runs whole passes (HultUI.WinForms).</summary>
    [Theory]
    [InlineData("listener")]
    [InlineData("frame")]
    [InlineData("build")]
    public void APassInsideTheListener_AFrame_OrABuild_TellsItsErrorsInIt(string where)
    {
        using var rig = new Rig();
        rig.Show(Box.New());
        int toldInside = -1;
        void MessageBox()
        {
            int before = rig.Told.Count;
            rig.App.Post(() => throw new Boom("inside"));
            rig.App.RunFrame(TimeSpan.FromMilliseconds(16));
            toldInside = rig.Told.Count - before;
        }
        if (where == "listener")
        {
            rig.Then = e => { if (e.Exception.Message == "outside") MessageBox(); };
            rig.App.Post(() => throw new Boom("outside"));
        }
        else if (where == "frame") rig.Window.Window.RequestPostFrameCallback(MessageBox);
        else rig.App.Post(() => new Built(() => { MessageBox(); return Box.New(); }).Mount());

        rig.Session.PumpFrame();
        Assert.Equal(1, toldInside);
        Assert.Equal("inside", rig.Told[^1].Exception.Message);
    }

    [Fact]
    public void AnErrorTheAnswerBringsAbout_IsToldAfterIt()
    {
        using var rig = new Rig();
        // The page makes its broken part anew in each build, and shows the error: the answer's write
        // builds it again, and the part fails again.
        var opener = new Opener(() => new Page { Fails = _ => true });
        rig.Then = e => opener.Error.Value = e.Exception.Message;
        rig.Show(opener.Mount());
        opener.Open.Value = true;
        Assert.Equal(2, rig.Told.Count);
        rig.Session.PumpFrame();
        Assert.NotNull(rig.Window.FindByText("Error: build"));
    }

    [Fact]
    public void AnAnswerThatMakesTheSameBuildFailForEver_EndsTheApplication_NotInAHang()
    {
        using var rig = new Rig();
        var errors = new Signal<int>(0);
        var page = new Built(() => errors.Value > 0 ? throw new Boom() : Box.New());
        rig.Then = _ => errors.Value++;
        rig.Show(Flex.Column().Children(page.Mount()));
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() => errors.Value++)));
        Assert.InRange(rig.Told.Count, 2, 3000);
    }

    /// <summary>Each answer brought two more, and each of those two: more than any number of rounds
    /// of them could be told.</summary>
    [Fact]
    public void AnAnswerThatMakesTwoBuildsFailForEver_EndsTheApplicationToo()
    {
        using var rig = new Rig();
        var errors = new Signal<int>(0);
        var parts = Enumerable.Range(0, 2).Select(_ => new Built(() => errors.Value > 0 ? throw new Boom() : Box.New()).Mount());
        rig.Then = _ =>
        {
            if (rig.Told.Count < 5000) errors.Value++;   // or this test would hang
        };
        rig.Show(Flex.Column().Children(parts.ToArray()));
        Assert.Throws<Boom>(() => rig.Run(() => Application.InvokeOnMainThread(() => errors.Value++)));
        Assert.InRange(rig.Told.Count, 2, 3000);
    }
}
