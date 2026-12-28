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
/// <see cref="ErrorBoundary"/> (plan 25, A1): what fails to build, mount or draw inside one gives way
/// to its fallback, whether anybody listens to <c>Application.UnhandledException</c> or not, and the
/// rest of the window goes on.
/// </summary>
public sealed class ErrorBoundaryTests
{
    private sealed class Boom(string what = "boom") : Exception(what);

    private sealed class Rig : IDisposable
    {
        private readonly TextWriter _stderr = Console.Error;
        private readonly StringWriter _log = new();

        public HeadlessSession Session { get; } = HeadlessSession.Create(300, 200);
        public List<UnhandledExceptionReport> Told { get; } = [];
        public HeadlessWindow Window => Session.Window;
        public Action<UnhandledExceptionReport>? Then;

        /// <summary>The errors that fallbacks were made for, and the last one's retry.</summary>
        public List<Exception> Shown { get; } = [];
        public Action Retry = () => { };

        public Rig(bool listens = true)
        {
            Console.SetError(_log);
            if (!listens) return;
            Session.Application.UnhandledException += e =>
            {
                Assert.True(e.Handled, "told as handled");
                Told.Add(e);
                Then?.Invoke(e);
                e.Handled = false;   // the boundary has it: this changes nothing
            };
        }

        public string Stderr => _log.ToString();

        public ErrorBoundary Boundary(Func<Element> content) => ErrorBoundary.New(content, Fallback);

        public Element Fallback(Exception error, Action retry)
        {
            Shown.Add(error);
            Retry = retry;
            return Flex.Column().Children(Text.New($"Failed: {error.Message}"), Button.New("Try again").OnClick(_ => retry()));
        }

        /// <summary>Shows it with something beside it, which must live through everything.</summary>
        public Rig Show(Element part)
        {
            Window.SetRoot(Flex.Column().Children(part, _beside.Mount()));
            Session.PumpFrame();
            return this;
        }

        private readonly Counter _beside = new("Beside");

        public void Failed(string message)
        {
            Session.PumpFrame();
            Sees($"Failed: {message}");
            _beside.Count.Value++;
            Session.PumpFrame();
            Sees($"Beside {_beside.Count.Value}");
        }

        public void Sees(string text) => Assert.NotNull(Window.FindByText(text));
        public void SeesNo(string text) => Assert.Null(Window.FindByText(text));

        public void Press(string text)
        {
            Window.FindByText(text)!.Click();
            Session.PumpFrame();
        }

        public void Dispose()
        {
            Session.Dispose();
            Console.SetError(_stderr);
        }
    }

    private sealed class Counter(string name) : Component
    {
        public Signal<int> Count { get; } = new(0);
        public Predicate<int> Fails { get; set; } = _ => false;
        public bool MountFails { get; set; }
        public bool UnmountFails { get; set; }
        public int Builds { get; private set; }
        public int Mounts { get; private set; }
        public int Unmounts { get; private set; }

        public override Element Build()
        {
            Builds++;
            int count = Count.Value;
            if (Fails(count)) throw new Boom($"{name} {count}");
            return Text.New($"{name} {count}");
        }

        protected internal override void OnMount()
        {
            Mounts++;
            if (MountFails) throw new Boom($"{name} mount");
        }

        protected internal override void OnUnmount()
        {
            Unmounts++;
            if (UnmountFails) throw new Boom($"{name} unmount");
        }
    }

    private sealed class Built(Func<Element> build) : Component
    {
        public int Builds { get; private set; }

        public override Element Build()
        {
            Builds++;
            return build();
        }

        public void Again() => MarkDirty();
    }

    // ──── What it takes ────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFirstBuildThatThrows_ShowsTheFallback_AndTheRestGoesOn(bool listens)
    {
        using var rig = new Rig(listens);
        var report = new Counter("Report") { Fails = _ => true };
        rig.Show(rig.Boundary(() => Box.New().Children(report.Mount())));
        rig.Failed("Report 0");

        Assert.Equal("Report 0", Assert.Single(rig.Shown).Message);
        report.Count.Value = 1;   // nobody has its effect any more
        Assert.Equal(1, report.Builds);
        if (!listens)
        {
            Assert.Contains("ErrorBoundary: " + typeof(Boom).FullName, rig.Stderr);
            Assert.Contains(nameof(Counter), rig.Stderr);   // the stack trace
            return;
        }
        var told = Assert.Single(rig.Told);
        Assert.Equal(UnhandledExceptionSource.Build, told.Source);
        Assert.Same(report, Assert.IsType<ComponentHost>(told.Element).Component);
        Assert.Equal("", rig.Stderr);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AContentFunctionThatThrows_ShowsTheFallback_AndTheElementIsTheBoundary(bool listens)
    {
        using var rig = new Rig(listens);
        bool fails = false;
        ErrorBoundary? first = null;
        var page = new Built(() =>
        {
            var made = rig.Boundary(() => fails ? throw new Boom("content") : Text.New("Fine"));
            first ??= made;
            return made;
        });
        rig.Show(page.Mount());
        rig.Sees("Fine");
        Assert.Null(first!.Error);

        // The boundary a rebuild makes is gone when the listener is told: it gets the one on screen.
        fails = true;
        page.Again();
        rig.Failed("content");
        Assert.IsType<Boom>(first.Error);
        if (listens) Assert.Same(first, Assert.Single(rig.Told).Element);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMountThatThrows_ShowsTheFallback(bool listens)
    {
        using var rig = new Rig(listens);
        var clock = new Counter("Clock") { MountFails = true };
        // The content itself, which the boundary mounts, and one mounted in the middle of a build.
        rig.Show(Flex.Column().Children(
            rig.Boundary(clock.Mount),
            rig.Boundary(() => new Built(() => Box.New().Children(new Counter("Inner") { MountFails = true }.Mount())).Mount())));
        rig.Failed("Clock mount");
        rig.Sees("Failed: Inner mount");
        rig.SeesNo("Clock 0");
        Assert.Equal(1, clock.Unmounts);
        if (listens)
            Assert.Equal([UnhandledExceptionSource.Mount, UnhandledExceptionSource.Mount], rig.Told.Select(e => e.Source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARebuildThatThrows_ShowsTheFallback_InPlaceOfTheOldContent(bool listens)
    {
        using var rig = new Rig(listens);
        var report = new Counter("Report") { Fails = count => count == 1 };
        var other = new Counter("Other");
        rig.Show(rig.Boundary(() => Flex.Column().Children(report.Mount(), other.Mount())));
        rig.Sees("Report 0");

        report.Count.Value = 1;
        rig.Failed("Report 1");
        rig.SeesNo("Report 0");
        rig.SeesNo("Other 0");
        Assert.Equal((1, 1), (report.Unmounts, other.Unmounts));

        // Off the screen, neither builds any more.
        (int reports, int others) = (report.Builds, other.Builds);
        report.Count.Value = 2;
        other.Count.Value = 2;
        Assert.Equal((reports, others), (report.Builds, other.Builds));
        if (listens) Assert.Equal(UnhandledExceptionSource.Build, Assert.Single(rig.Told).Source);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AComponentMadeByARebuildInside_ThatThrows_ShowsTheFallback(bool listens)
    {
        using var rig = new Rig(listens);
        var open = new Signal<bool>(false);
        var page = new Built(() => open.Value
            ? Box.New().Children(new Counter("Details") { Fails = _ => true }.Mount())
            : Text.New("Closed"));
        rig.Show(rig.Boundary(page.Mount));
        open.Value = true;
        rig.Failed("Details 0");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AListsRowThatThrows_ShowsTheFallback(bool listens, bool inAComponent)
    {
        using var rig = new Rig(listens);
        Element Row(string item) => item != "b" ? Text.New(item)
            : inAComponent ? Box.New().Children(new Counter("Row") { Fails = _ => true }.Mount())
            : throw new Boom("Row 0");
        rig.Show(rig.Boundary(() => new VirtualListElement<string>().Items(["a", "b", "c"]).ItemHeight(20)
            .Width(200).Height(100).RenderWith(Row)));
        rig.Failed("Row 0");
        Assert.Single(rig.Shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADrawThatThrows_ShowsTheFallback_InTheNextFrame(bool listens)
    {
        using var rig = new Rig(listens);
        bool fails = false;
        var canvas = Canvas.New(_ => { if (fails) throw new Boom("draw"); }).Width(100).Height(50);
        // The same kind of element where the one that failed was: it is not that one patched.
        var boundary = ErrorBoundary.New(() => canvas, (_, _) => Canvas.New(c =>
            c.DrawRect(new Rect(0, 0, 100, 50), new Color(255, 0, 0))).Width(100).Height(50));
        rig.Show(boundary);

        fails = true;
        canvas.MarkPaintDirty();
        rig.Session.PumpFrames(2);
        Assert.IsType<Boom>(boundary.Error);
        Assert.NotSame(canvas, Assert.Single(boundary.Children));
        using var image = rig.Window.CapturePixels();
        using var bitmap = SKBitmap.FromImage(image);
        Assert.Equal(new SKColor(255, 0, 0), bitmap.GetPixel(20, 20));
        if (!listens) return;
        Assert.Equal(UnhandledExceptionSource.Draw, Assert.Single(rig.Told).Source);
        Assert.Same(canvas, rig.Told[0].Element);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ATabsPageThatFailsWhenItIsOpened_ShowsTheFallback(bool listens, bool inAComponent)
    {
        using var rig = new Rig(listens);
        Element Page() => inAComponent ? new Counter("Page") { Fails = _ => true }.Mount() : throw new Boom("Page 0");
        rig.Show(rig.Boundary(() => Tabs.New().Tab("One", () => Text.New("First")).Tab("Two", Page).Width(280).Height(100)));
        rig.Sees("First");
        rig.Press("Two");
        rig.Failed("Page 0");
        Assert.Single(rig.Shown);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AnExpandersBodyThatFailsWhenItIsOpened_ShowsTheFallback(bool listens, bool inAComponent)
    {
        using var rig = new Rig(listens);
        Element Body() => inAComponent ? new Counter("Body") { Fails = _ => true }.Mount() : throw new Boom("Body 0");
        rig.Show(rig.Boundary(() => Expander.New("Advanced", Body).Width(280)));
        rig.Press("Advanced");
        rig.Failed("Body 0");
        Assert.Single(rig.Shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATabsPageThatThrowsInARebuild_ShowsTheFallback(bool listens)
    {
        using var rig = new Rig(listens);
        bool fails = false;
        // Another key: the tabs are new ones, and make their page when they are first styled.
        var page = new Built(() =>
        {
            var tabs = Tabs.New().Tab("One", () => fails ? throw new Boom("Page") : Text.New("First")).Width(280).Height(100);
            tabs.Key = fails ? "after" : "before";
            return Flex.Column().Children(tabs);
        });
        rig.Show(rig.Boundary(page.Mount));
        rig.Sees("First");
        fails = true;
        page.Again();
        rig.Failed("Page");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExpandersBodyThatThrowsInARebuild_ShowsTheFallback(bool listens)
    {
        using var rig = new Rig(listens);
        bool fails = false;
        // Built open, it asks for its body in the build, before it is on screen.
        var page = new Built(() => Flex.Column().Children(Expander.New("Details", () => fails ? throw new Boom("Body") : Text.New("Body")).Expanded(true)));
        rig.Show(rig.Boundary(page.Mount));
        rig.Sees("Body");
        fails = true;
        page.Again();
        rig.Failed("Body");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ComponentsMadeForATabsPageThatFailed_AreLetGo(bool listens, bool boundary)
    {
        using var rig = new Rig(boundary && listens);
        if (listens && !boundary) rig.Session.Application.UnhandledException += e => e.Handled = true;
        var clock = new Counter("Clock");
        var tabs = Tabs.New().Tab("One", () => Text.New("First")).Tab("Two", () =>
        {
            _ = Box.New().Children(clock.Mount());
            throw new Boom("page");
        }).Width(280).Height(100);
        rig.Show(boundary ? rig.Boundary(() => tabs) : tabs);
        if (listens || boundary) rig.Press("Two");
        else Assert.Throws<Boom>(() => rig.Press("Two"));
        Assert.Equal((1, 1), (clock.Mounts, clock.Unmounts));
        clock.Count.Value = 1;
        Assert.Equal(1, clock.Builds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AComponentMadeAfterAFrameInsideABuild_StillFindsTheBoundary(bool listens)
    {
        using var rig = new Rig(listens);
        rig.Show(Box.New());
        // A message box in a build: under WinForms its loop draws frames.
        var boundary = rig.Boundary(() => new Built(() =>
        {
            rig.Session.Application.RunFrame(TimeSpan.FromMilliseconds(16));
            return Box.New().Children(new Counter("Report") { MountFails = true }.Mount());
        }).Mount());
        Assert.Equal("Report mount", boundary.Error!.Message);
        // The handled path too: a component is made by a rebuild of one that is on screen.
        var open = new Signal<bool>(false);
        rig.Show(rig.Boundary(() => new Built(() =>
        {
            if (!open.Value) return Text.New("Closed");
            rig.Session.Application.RunFrame(TimeSpan.FromMilliseconds(16));
            return Box.New().Children(new Counter("Details") { Fails = _ => true }.Mount());
        }).Mount()));
        open.Value = true;
        rig.Failed("Details 0");
    }

    [Fact]
    public void ATabsPageThatThrows_WithNoBoundary_IsStillTheClicks()
    {
        using var rig = new Rig(listens: false);
        rig.Show(Tabs.New().Tab("One", () => Text.New("First")).Tab("Two", () => throw new Boom()).Width(280).Height(100));
        Assert.Throws<Boom>(() => rig.Press("Two"));
    }

    // ──── What it does not take ────

    [Fact]
    public void AHandlerAndAnEffect_AreNotTheBoundarys()
    {
        using var rig = new Rig(listens: false);
        var button = Button.New("Save").OnClick(_ => throw new Boom("handler"));
        var source = new Signal<int>(0);
        rig.Show(rig.Boundary(() => button));
        using var effect = new Effect(() => { if (source.Value > 0) throw new Boom("effect"); });

        Assert.Equal("handler", Assert.Throws<Boom>(() => rig.Window.Click(button)).Message);
        Assert.Equal("effect", Assert.Throws<Boom>(() => source.Value = 1).Message);
        Assert.Empty(rig.Shown);
        Assert.True(button.IsHosted);
    }

    [Fact]
    public void ABuildOutsideIt_IsNotTheBoundarys()
    {
        using var rig = new Rig(listens: false);
        var outside = new Counter("Outside") { Fails = count => count == 1 };
        rig.Show(Flex.Column().Children(outside.Mount(), rig.Boundary(() => Text.New("Inside"))));
        Assert.Throws<Boom>(() => outside.Count.Value = 1);
        Assert.Empty(rig.Shown);
        rig.Sees("Inside");
    }

    [Fact]
    public void ABuildElsewhere_ThatTheContentSetsOff_IsNotTheBoundarys()
    {
        using var rig = new Rig(listens: false);
        var told = new List<UnhandledExceptionReport>();
        rig.Session.Application.UnhandledException += e => { told.Add(e); e.Handled = true; };
        var open = new Signal<bool>(false);
        var elsewhere = new Built(() => open.Value ? new Counter("Details") { Fails = _ => true }.Mount() : Text.New("Closed"));
        rig.Show(elsewhere.Mount());
        // Its component is made, and fails, while the content is: it is in no tree yet either.
        var boundary = rig.Boundary(() => { open.Value = true; return Text.New("Content"); });
        Assert.Null(boundary.Error);
        Assert.Equal("Details 0", Assert.Single(told).Exception.Message);
        Assert.Equal(UnhandledExceptionSource.Build, told[0].Source);
    }

    // ──── One inside another ────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheInnermostTakesIt_AndWhatItsFallbackThrows_IsTheNextOnes(bool listens)
    {
        using var rig = new Rig(listens);
        var report = new Counter("Report") { Fails = count => count > 0 };
        bool fallbackFails = false;
        var inner = new Built(() => ErrorBoundary.New(report.Mount, (error, retry) =>
            fallbackFails ? throw new Boom("fallback") : rig.Fallback(error, retry)));
        rig.Show(ErrorBoundary.New(() => Flex.Column().Children(Text.New("Page"), inner.Mount()),
            (error, _) => Text.New($"Outer: {error.Message}")));

        report.Count.Value = 1;
        rig.Failed("Report 1");
        rig.Sees("Page");

        fallbackFails = true;
        inner.Again();
        rig.Session.PumpFrame();
        rig.Sees("Outer: fallback");
        rig.SeesNo("Page");
        if (listens) Assert.Contains(rig.Told, e => e.Exception.Message == "fallback");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFallbackThatThrowsLater_IsTheNextOnesToo(bool listens)
    {
        using var rig = new Rig(listens);
        var report = new Counter("Report") { Fails = count => count > 0 };
        var help = new Counter("Help") { Fails = count => count > 0 };
        rig.Show(ErrorBoundary.New(() => Box.New().Children(ErrorBoundary.New(report.Mount, (_, _) => help.Mount())),
            (error, _) => Text.New($"Outer: {error.Message}")));
        report.Count.Value = 1;
        rig.Session.PumpFrame();
        rig.Sees("Help 0");
        help.Count.Value = 1;
        rig.Session.PumpFrame();
        rig.Sees("Outer: Help 1");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFallbackThatThrows_WithNoOtherBoundary_IsTheApplications(bool firstBuild)
    {
        using var rig = new Rig(listens: false);
        var report = new Counter("Report") { Fails = count => firstBuild || count > 0 };
        void Act()
        {
            rig.Show(ErrorBoundary.New(report.Mount, (_, _) => throw new Boom("fallback")));
            report.Count.Value = 1;
        }
        Assert.Equal("fallback", Assert.Throws<Boom>(Act).Message);
    }

    // ──── Trying again ────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Retry_MakesTheContentAnew_AndItIsLiveAgain(bool listens)
    {
        using var rig = new Rig(listens);
        bool fails = true;
        var report = new Counter("Report") { Fails = _ => fails };
        var title = new Signal<string>("June");
        // Placed by a component that did not make it, and so cannot make it again.
        int made = 0;
        var part = rig.Boundary(() =>
        {
            made++;
            var host = report.Mount();
            return Flex.Column().Children(Text.New(title.Value), host);
        });
        rig.Show(new Built(() => Box.New().Children(part)).Mount());
        rig.Failed("Report 0");

        // Fails again: told again, and the button is the same one, so the keyboard stays on it.
        rig.Window.FindByText("Try again")!.Element.Focus();
        var focused = rig.Window.Window.FocusedElement;
        rig.Press("Try again");
        rig.Failed("Report 0");
        Assert.Equal(2, rig.Shown.Count);
        if (listens) Assert.Equal(2, rig.Told.Count);
        Assert.True(focused is not null && ReferenceEquals(focused, rig.Window.Window.FocusedElement));

        fails = false;
        rig.Press("Try again");
        rig.Sees("Report 0");
        rig.Sees("June");
        rig.SeesNo("Failed: Report 0");
        Assert.Null(part.Error);
        report.Count.Value = 3;
        title.Value = "July";
        rig.Session.PumpFrame();
        rig.Sees("Report 3");
        rig.Sees("July");

        // An old retry does nothing now.
        int asked = made;
        rig.Retry();
        Assert.Equal(asked, made);
    }

    [Fact]
    public void ABuildAround_TriesAgain_AndTheButtonOnScreenStillWorks()
    {
        using var rig = new Rig();
        int id = 1;
        bool fails = true;
        var page = new Built(() => rig.Boundary(() => fails ? throw new Boom($"id {id}") : Text.New($"Shows {id}")));
        rig.Show(page.Mount());
        rig.Failed("id 1");
        rig.Window.FindByText("Try again")!.Element.Focus();
        var focused = rig.Window.Window.FocusedElement;

        id = 2;
        page.Again();
        rig.Failed("id 2");
        Assert.Same(focused, rig.Window.Window.FocusedElement);
        Assert.Equal(["id 1", "id 2"], rig.Told.Select(e => e.Exception.Message));

        // Its retry is that of the boundary the rebuild made, which is not on screen.
        fails = false;
        rig.Press("Try again");
        rig.Sees("Shows 2");

        fails = true;
        page.Again();
        rig.Failed("id 2");
        fails = false;
        page.Again();
        rig.Session.PumpFrame();
        rig.Sees("Shows 2");
    }

    [Fact]
    public void AFallbackThatCallsRetryAtOnce_DoesNotGoRoundForEver()
    {
        using var rig = new Rig();
        var report = new Counter("Report") { Fails = count => count > 0 };
        var boundary = ErrorBoundary.New(report.Mount, (error, retry) => { retry(); return rig.Fallback(error, retry); });
        rig.Show(boundary);
        report.Count.Value = 1;
        rig.Failed("Report 1");
        Assert.Single(rig.Shown);
        Assert.NotNull(boundary.Error);
    }

    [Fact]
    public void WhatTheFallbackReads_ItFollows()
    {
        using var rig = new Rig();
        var report = new Counter("Report") { Fails = count => count > 0 };
        var word = new Signal<string>("Sorry");
        int made = 0;
        var page = new Built(() => ErrorBoundary.New(() => { made++; return report.Mount(); }, (_, _) => Text.New(word.Value)));
        rig.Show(page.Mount());
        report.Count.Value = 1;
        rig.Session.PumpFrame();
        rig.Sees("Sorry");
        word.Value = "Beklagar";
        rig.Session.PumpFrame();
        rig.Sees("Beklagar");

        // The page's build has it again: the boundary itself follows nothing now.
        report.Count.Value = 0;
        page.Again();
        int asked = made;
        word.Value = "Pardon";
        Assert.Equal(asked, made);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFallbackCanTellAScreenReader_AndTheButtonWhetherARetryHelped(bool failsAtOnce)
    {
        using var rig = new Rig();
        var reader = rig.Window.InstallAccessibilityBridge();
        bool fails = failsAtOnce;
        var helped = new List<bool>();
        ErrorBoundary? boundary = null;
        var page = new Built(() => boundary = ErrorBoundary.New(() => fails ? throw new Boom() : Text.New("Report"), (_, retry) =>
        {
            var message = Text.New("Sorry");
            message.Announce("Sorry");
            // The boundary of a later build than this one, or of an earlier: either stands for the one on screen.
            var mine = boundary;
            return Flex.Column().Children(message, Button.New("Try again").OnClick(_ =>
            {
                retry();
                helped.Add((mine ?? boundary)!.Error is null);
            }));
        }));
        rig.Show(page.Mount());
        fails = true;
        page.Again();
        rig.Session.PumpFrames(2);
        Assert.Equal("Sorry", Assert.Single(reader.Announcements).Text);

        rig.Press("Try again");
        rig.Session.PumpFrames(2);
        fails = false;
        rig.Press("Try again");
        Assert.Equal([false, true], helped);
        Assert.Single(reader.Announcements);
        rig.Sees("Report");
    }

    [Fact]
    public void PutBackInTheTree_ItTriesAgain()
    {
        using var rig = new Rig();
        var report = new Counter("Report") { Fails = count => count == 1 };
        var part = rig.Boundary(report.Mount);
        var box = Box.New().Children(part);
        rig.Show(box);
        report.Count.Value = 1;
        rig.Failed("Report 1");

        box.RemoveChild(part);
        report.Count.Value = 2;
        rig.Retry();   // off the screen: nothing
        Assert.NotNull(part.Error);
        box.AddChild(part);
        rig.Session.PumpFrame();
        rig.Sees("Report 2");
    }

    [Fact]
    public void AsTheRootOfAWindow_ItWorksTheSame()
    {
        using var rig = new Rig(listens: false);
        bool fails = false;
        var app = new Counter("App") { Fails = count => count == 1 || fails };
        rig.Window.SetRoot(rig.Boundary(app.Mount));
        rig.Session.PumpFrame();
        app.Count.Value = 1;
        rig.Session.PumpFrame();
        rig.Sees("Failed: App 1");
        app.Count.Value = 2;
        rig.Press("Try again");
        rig.Sees("App 2");
    }

    [Fact]
    public void ARetryAsItsOwnFallbackIsReplaced_LeavesOneFallback()
    {
        using var rig = new Rig();
        bool field = true;
        ErrorBoundary? first = null;
        var page = new Built(() =>
        {
            var made = ErrorBoundary.New(() => throw new Boom("report"), (error, retry) =>
            {
                if (!field) return Text.New("No field");
                var input = TextInput.New();
                input.On<BlurEvent>(_ => retry());
                return input;
            });
            first ??= made;
            return made;
        });
        rig.Show(page.Mount());
        rig.Window.PressKey(KeyCode.Tab);
        Assert.IsAssignableFrom<TextInputElement>(rig.Window.Window.FocusedElement);

        field = false;
        page.Again();
        rig.Session.PumpFrame();
        Assert.Single(first!.Children);
        rig.Sees("No field");
    }

    [Fact]
    public void ARetryThatHelps_AsItsOwnFallbackIsReplaced_WaitsForThat()
    {
        using var rig = new Rig();
        bool field = true, fails = true, replacing = false;
        int madeWhileReplacing = 0;
        ErrorBoundary? first = null;
        var page = new Built(() =>
        {
            var made = ErrorBoundary.New(() =>
            {
                if (replacing) madeWhileReplacing++;
                return fails ? throw new Boom("report") : Text.New("Report");
            }, (error, retry) =>
            {
                if (!field) return Text.New("No field");
                var input = TextInput.New();
                input.On<BlurEvent>(_ =>
                {
                    fails = false;
                    replacing = true;
                    retry();
                    replacing = false;
                });
                return input;
            });
            first ??= made;
            return made;
        });
        rig.Show(page.Mount());
        rig.Window.PressKey(KeyCode.Tab);
        field = false;
        page.Again();
        rig.Session.PumpFrame();
        Assert.False(fails, "the field told that it lost the keyboard");
        Assert.Equal(0, madeWhileReplacing);
        Assert.Single(first!.Children);
        rig.Sees("Report");
        Assert.Null(first.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListenerMayPutItRight_AndTryAgain(bool mount)
    {
        using var rig = new Rig();
        var report = new Counter("Report") { MountFails = mount };
        bool fails = !mount;
        rig.Then = _ =>
        {
            fails = report.MountFails = false;
            rig.Retry();
        };
        // In a build, so that the error is told when the boundary is on screen.
        ErrorBoundary? boundary = null;
        rig.Show(new Built(() => boundary = rig.Boundary(() => fails ? throw new Boom("content") : report.Mount())).Mount());
        rig.Sees("Report 0");
        Assert.Null(boundary!.Error);
        Assert.Single(rig.Told);
    }

    [Fact]
    public void ARetryThatFailsToMount_LeavesTheFallbackAlone()
    {
        using var rig = new Rig();
        var clock = new Counter("Clock") { MountFails = true };
        var boundary = rig.Boundary(clock.Mount);
        rig.Show(boundary);
        rig.Press("Try again");
        rig.Failed("Clock mount");
        Assert.Single(boundary.Children);
        rig.SeesNo("Clock 0");
        Assert.Equal((2, 2), (clock.Mounts, clock.Unmounts));
    }

    [Fact]
    public void TheFallback_IsNeverTheContentsElement_PatchedIntoIt()
    {
        using var rig = new Rig();
        bool fails = false;
        ErrorBoundary? first = null;
        var page = new Built(() =>
        {
            var made = ErrorBoundary.New(() => fails ? throw new Boom() : TextInput.New(), (_, _) => TextInput.New());
            first ??= made;
            return made;
        });
        rig.Show(page.Mount());
        var content = first!.Children[0];
        fails = true;
        page.Again();
        var fallback = first.Children[0];
        Assert.NotSame(content, fallback);
        fails = false;
        page.Again();
        Assert.NotSame(fallback, first.Children[0]);
    }

    [Fact]
    public void WhenEverythingIsBuiltAgain_APartThatFails_DoesNotStopTheRest()
    {
        using var rig = new Rig(listens: false);
        bool fails = false;
        var broken = new Counter("Report") { Fails = _ => fails };
        var after = new Counter("After");
        rig.Show(Flex.Column().Children(rig.Boundary(broken.Mount), after.Mount()));
        int builds = after.Builds;
        fails = true;
        rig.Session.Application.RebuildAll();   // a change of language, a hot reload
        rig.Failed("Report 0");
        Assert.Equal(builds + 1, after.Builds);
    }

    [Fact]
    public void ARetryFromInsideAReconcile_WaitsForItsEnd()
    {
        using var rig = new Rig();
        bool fails = true, open = true;
        // The field that has the focus is taken away by the page's build, and hears of it.
        var page = new Built(() =>
        {
            var field = TextInput.New();
            field.On<BlurEvent>(_ => { fails = false; rig.Retry(); });
            return Flex.Column().Children(rig.Boundary(() => Text.New("Unused")), open ? field : Text.New("No field"));
        });
        var report = rig.Boundary(() => fails ? throw new Boom("report") : Text.New("Report"));
        rig.Show(Flex.Column().Children(report, page.Mount()));
        rig.Failed("report");
        rig.Window.PressKey(KeyCode.Tab);
        rig.Window.PressKey(KeyCode.Tab);
        Assert.IsAssignableFrom<TextInputElement>(rig.Window.Window.FocusedElement);

        open = false;
        page.Again();
        rig.Session.PumpFrame();
        rig.Sees("No field");
        rig.Sees("Report");
        Assert.Null(report.Error);
    }

    // ──── Who is told, and how often ────

    [Theory]
    [InlineData("build")]
    [InlineData("draw")]
    public void AListenerThatBuildsTheParent_IsToldOnce_AndTheFallbackStays(string where)
    {
        using var rig = new Rig();
        var toasts = new Signal<int>(0);
        bool fails = false;
        // Two that fail to draw, told of in turn, are both known.
        Element Broken(string name) => Canvas.New(_ => { if (fails) throw new Boom(name); }).Width(50).Height(20);
        var page = new Built(() =>
        {
            int count = toasts.Value;
            return Flex.Column().Children(Text.New($"Toasts {count}"), rig.Boundary(() =>
                where == "draw" ? Flex.Row().Children(Broken("one"), Broken("two"))
                : fails ? throw new Boom("one") : Text.New("Fine")));
        });
        rig.Then = _ => toasts.Value++;
        rig.Show(page.Mount());

        fails = true;
        page.Again();
        rig.Session.PumpFrames(20);
        Assert.Equal(where == "draw" ? 2 : 1, rig.Told.Count);
        rig.Sees($"Toasts {rig.Told.Count}");
        Assert.NotNull(rig.Window.FindByText("Try again"));
    }

    [Fact]
    public void TheSameErrorFromARebuildAndFromAFirstBuild_IsToldOnce()
    {
        using var rig = new Rig();
        var report = new Counter("Report") { Fails = count => count > 0 };
        var page = new Built(() => rig.Boundary(report.Mount));
        rig.Show(page.Mount());
        report.Count.Value = 1;
        rig.Failed("Report 1");
        page.Again();   // it is made anew, and throws at the same place
        rig.Failed("Report 1");
        Assert.Equal(2, rig.Shown.Count);
        Assert.Single(rig.Told);
    }

    [Fact]
    public void AnAnswerThatMakesItFailInANewWayForEver_EndsWithTheFallback_NotTheApplication()
    {
        using var rig = new Rig();
        int toasts = 0;
        Built? page = null;
        page = new Built(() => rig.Boundary(() => toasts > 0 ? throw new Boom($"at {toasts}") : Text.New("Fine")));
        rig.Then = _ =>
        {
            toasts++;
            page.Again();
        };
        rig.Show(page.Mount());
        toasts++;
        page.Again();
        rig.Session.PumpFrame();
        int told = rig.Told.Count;
        Assert.InRange(told, 2, 2000);
        Assert.NotNull(rig.Window.FindByText("Try again"));
        rig.Session.PumpFrames(3);
        Assert.Equal(told, rig.Told.Count);
    }

    [Fact]
    public void AnAnswerThatMakesTheFallbackFailTooForEver_EndsWithTheNextBoundarysFallback()
    {
        using var rig = new Rig();
        bool fails = false;
        int made = 0;
        var part = new Built(() => fails ? throw new Boom($"part {++made}") : Text.New("Part"));
        var page = new Built(() => rig.Boundary(() => Box.New().Children(
            ErrorBoundary.New(part.Mount, (_, _) => throw new Boom($"fallback {++made}")))));
        rig.Then = _ =>
        {
            if (rig.Told.Count > 5000) return;   // or this test would hang
            fails = false;
            page.Again();
            fails = true;
            part.Again();
        };
        rig.Show(page.Mount());
        fails = true;
        part.Again();
        rig.Session.PumpFrame();
        Assert.InRange(rig.Told.Count, 2, 2000);
        Assert.NotNull(rig.Window.FindByText("Try again"));
    }

    [Fact]
    public void TheListener_FindsTheElementWhereItFailed()
    {
        using var rig = new Rig();
        var report = new Counter("Report") { Fails = count => count > 0 };
        bool hosted = false;
        rig.Then = e => hosted = e.Element!.IsHosted;
        rig.Show(rig.Boundary(report.Mount));
        report.Count.Value = 1;
        rig.Failed("Report 1");
        Assert.True(hosted);
    }

    [Fact]
    public void WhatTheListenerPutsThereInstead_Stays()
    {
        using var rig = new Rig();
        var report = new Counter("Report") { Fails = count => count > 0 };
        bool closed = false;
        var page = new Built(() => rig.Boundary(() => closed ? Text.New("Closed") : report.Mount()));
        rig.Then = _ =>
        {
            closed = true;
            page.Again();
        };
        rig.Show(page.Mount());
        report.Count.Value = 1;
        rig.Session.PumpFrame();
        rig.Sees("Closed");
        Assert.Empty(rig.Shown);
    }

    [Fact]
    public void WhatFailsToMountInAnEffect_IsTold_WhenTheEffectIsOver()
    {
        using var rig = new Rig();
        var order = new List<string>();
        rig.Then = _ => order.Add("told");
        var box = Box.New();
        var on = new Signal<bool>(false);
        rig.Show(rig.Boundary(() => box));
        using var effect = new Effect(() =>
        {
            if (!on.Value) return;
            box.AddChild(new Counter("Report") { MountFails = true }.Mount());
            order.Add("over");
        });
        on.Value = true;
        rig.Failed("Report mount");
        Assert.Equal(["over", "told"], order);
    }

    [Fact]
    public void WhatTheListenerMovesOutOfIt_IsNotReplaced()
    {
        using var rig = new Rig();
        var report = new Counter("Report") { Fails = count => count == 1 };
        bool moved = false;
        var page = new Built(() => Flex.Column().Children(
            rig.Boundary(() => moved ? Text.New("Moved") : report.Mount()), moved ? report.Mount() : Box.New()));
        rig.Then = _ =>
        {
            moved = true;
            page.Again();
        };
        rig.Show(page.Mount());
        report.Count.Value = 1;
        rig.Session.PumpFrame();
        rig.Sees("Moved");
        rig.Sees("Report 0");
        Assert.Empty(rig.Shown);
    }

    // ──── What was made for nothing ────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ComponentsMadeForContentThatFailed_AreLetGo(bool listens)
    {
        using var rig = new Rig(listens);
        var clock = new Counter("Clock") { Fails = count => count > 0 };
        var loose = new Counter("Loose") { Fails = count => count > 0 };
        bool fails = true;
        rig.Show(rig.Boundary(() =>
        {
            loose.Mount();                         // made, and in no tree yet
            var box = Box.New().Children(clock.Mount());
            return fails ? throw new Boom("content") : Flex.Column().Children(box, loose.Mount());
        }));
        rig.Failed("content");
        Assert.Equal((1, 1), (clock.Mounts, clock.Unmounts));
        Assert.Equal((0, 0), (loose.Mounts, loose.Unmounts));

        // Neither builds, and so neither fails, where no boundary would see it.
        clock.Count.Value = 1;
        loose.Count.Value = 1;
        Assert.Equal((1, 1), (clock.Builds, loose.Builds));

        clock.Count.Value = loose.Count.Value = 0;
        fails = false;
        rig.Press("Try again");
        rig.Sees("Clock 0");
        rig.Sees("Loose 0");
    }

    [Fact]
    public void ComponentsMadeForABuildThatFailed_AreLetGo_WithNoBoundaryToo()
    {
        using var rig = new Rig(listens: false);
        rig.Session.Application.UnhandledException += e => e.Handled = true;
        var clock = new Counter("Clock");
        var fails = new Signal<bool>(false);
        rig.Show(new Built(() =>
        {
            if (!fails.Value) return Text.New("Fine");
            _ = Box.New().Children(clock.Mount());
            throw new Boom();
        }).Mount());

        fails.Value = true;
        rig.Sees("Fine");
        Assert.Equal((1, 1), (clock.Mounts, clock.Unmounts));
        clock.Count.Value = 1;
        Assert.Equal(1, clock.Builds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AComponentKeptBetweenBuilds_ThatLostContentHadTaken_ComesBack(bool listens)
    {
        using var rig = new Rig(listens);
        var kept = new Counter("Kept");
        bool fails = false;
        var page = new Built(() => rig.Boundary(() =>
        {
            var box = Box.New().Children(kept.Mount());
            return fails ? throw new Boom("content") : box;
        }));
        rig.Show(page.Mount());
        fails = true;
        page.Again();
        rig.Failed("content");
        Assert.Equal((1, 1), (kept.Mounts, kept.Unmounts));

        fails = false;
        page.Again();
        kept.Count.Value = 4;
        rig.Session.PumpFrame();
        rig.Sees("Kept 4");
        Assert.Equal(2, kept.Mounts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContentThatFailsToLeave_IsGoneAllTheSame_AndTheErrorIsTold(bool listens)
    {
        using var rig = new Rig(listens);
        var report = new Counter("Report") { Fails = count => count > 0, UnmountFails = true };
        rig.Show(rig.Boundary(() => Box.New().Children(report.Mount())));
        report.Count.Value = 1;
        rig.Failed("Report 1");
        Assert.Single(rig.Shown);
        if (listens) Assert.Equal(["Report 1", "Report unmount"], rig.Told.Select(e => e.Exception.Message));
        else Assert.Contains("Report unmount", rig.Stderr);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APartOfTheContentThatFailsToLeave_LeavesTheRest(bool listens)
    {
        using var rig = new Rig(listens);
        var report = new Counter("Report") { UnmountFails = true };
        var box = Box.New().Children(report.Mount());
        rig.Show(rig.Boundary(() => Flex.Column().Children(Text.New("Page"), box)));
        box.RemoveChild(report.Host!);
        rig.Session.PumpFrame();
        rig.Sees("Page");
        Assert.Empty(rig.Shown);
        Assert.Equal(listens ? 1 : 0, rig.Told.Count);
    }

    [Fact]
    public void ComponentsMadeForARowThatFailed_AreLetGo()
    {
        using var rig = new Rig(listens: false);
        rig.Session.Application.UnhandledException += e => e.Handled = true;
        var clock = new Counter("Clock");
        rig.Show(new VirtualListElement<string>().Items(["a"]).ItemHeight(20).Width(200).Height(100).RenderWith((string item) =>
        {
            _ = Box.New().Children(clock.Mount());
            throw new Boom("row");
        }));
        Assert.Equal((1, 1), (clock.Mounts, clock.Unmounts));
        clock.Count.Value = 1;
        Assert.Equal(1, clock.Builds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFallbackThatFailed_IsLetGo_WhenTheNextBoundaryTakesOver(bool listens)
    {
        using var rig = new Rig(listens);
        var report = new Counter("Report") { Fails = count => count > 0 };
        var word = new Signal<string>("Sorry");
        int asked = 0;
        rig.Show(rig.Boundary(() => Box.New().Children(ErrorBoundary.New(report.Mount, (_, _) =>
        {
            asked++;
            throw new Boom(word.Value);
        }))));
        report.Count.Value = 1;
        rig.Failed("Sorry");
        Assert.Equal(1, asked);
        word.Value = "Beklagar";
        Assert.Equal(1, asked);
    }
}
