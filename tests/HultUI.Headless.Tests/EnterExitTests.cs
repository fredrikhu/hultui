using System.Runtime.CompilerServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <c>.Enter(Motion.Fade(…))</c> and <c>.Exit(Motion.Fade(…))</c> (plan 25, A6; docs/design/ENTER-EXIT.md): a removal
/// is a removal at once, and only the picture of what left stays, at its last place, until it has faded.
/// </summary>
public sealed class EnterExitTests
{
    private static readonly Motion Slow = Motion.Fade(0.2f);
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(20);
    private static readonly Color Red = new(255, 0, 0), Blue = new(0, 0, 255);

    private static BoxElement Card(Color? color = null) => Box.New().Width(100).Height(50).FlexShrink(0).Background(color ?? Red);

    private static BoxElement Absolute(BoxElement box)
    {
        box.Position.Type = PositionType.Absolute;
        return box;
    }

    private sealed class Rig : IDisposable
    {
        public readonly HeadlessSession Session;
        public Window Window => Session.Window.Window;

        public Rig(Element root, HeadlessOptions? options = null)
        {
            Session = HeadlessSession.Create(400, 300, options: options);
            Session.Window.SetRoot(root);
            Session.PumpFrame(Frame);
        }

        public void Pump(int frames = 1)
        {
            for (int i = 0; i < frames; i++) Session.PumpFrame(Frame);
        }

        public SKColor At(float x, float y)
        {
            using var image = Session.Window.CapturePixels();
            using var pixels = image.PeekPixels();
            return pixels.GetPixelColor((int)x, (int)y);
        }

        public void Dispose() => Session.Dispose();
    }

    private static BoxElement Page(params Element[] children) => Flex.Column().Background(Color.White).Children(children);

    /// <summary>Red over white, part of the way: the green and the blue show how much of it has gone.</summary>
    private static void HalfGone(SKColor c)
    {
        Assert.Equal(255, c.Red);
        Assert.InRange((int)c.Green, 20, 235);
        Assert.Equal(c.Green, c.Blue);
    }

    // ── A removal ──

    [Fact]
    public void WhatLeaves_IsOutOfTheTreeAtOnce_AndItsPictureFades()
    {
        var card = Card().Exit(Slow);
        var page = Page(card);
        using var rig = new Rig(page);

        page.RemoveChild(card);

        Assert.Null(card.Parent);
        Assert.False(card.IsMounted);
        Assert.False(card.IsHosted);
        Assert.Empty(page.Children);
        rig.Pump(2);
        HalfGone(rig.At(50, 25));
        byte then = rig.At(50, 25).Green;
        rig.Pump();
        Assert.True(rig.At(50, 25).Green > then);
        rig.Pump(12);
        Assert.Equal(SKColors.White, rig.At(50, 25));
        Assert.Equal(0, rig.Window.LeavingPictures);
        Assert.Equal(0, LeavingPicture.Count);
    }

    [Fact]
    public void WithoutAnExit_NothingStays()
    {
        var card = Card();
        var page = Page(card);
        using var rig = new Rig(page);
        page.RemoveChild(card);
        Assert.Equal(0, rig.Window.LeavingPictures);
        rig.Pump();
        Assert.Equal(SKColors.White, rig.At(50, 25));
    }

    [Fact]
    public void TheFocus_ThePointer_AndAReader_FindNothingOfIt()
    {
        int under = 0, on = 0;
        var button = Button.New("Delete").Width(100).Height(50).Exit(Slow).OnClick(_ => on++);
        button.AutomationId = "gone";
        var over = Absolute(Box.New()).Children(button);
        var page = Page(Card(Color.White).OnClick(_ => under++), over);
        using var rig = new Rig(page);
        button.Focus();
        Assert.Same(button, rig.Window.FocusedElement);

        over.RemoveChild(button);
        rig.Pump();

        Assert.Equal(1, rig.Window.LeavingPictures);
        Assert.Null(rig.Window.FocusedElement);
        Assert.Null(rig.Session.Window.FindByAutomationId("gone"));
        rig.Session.Window.Click(50, 25);
        rig.Pump();
        Assert.Equal((1, 0), (under, on));
        Assert.False(button.IsHosted);
    }

    [Fact]
    public void ItsSiblings_TakeItsPlaceAtOnce_UnderThePicture()
    {
        var first = Card().Exit(Slow);
        var second = Card(Blue);
        var page = Page(first, second);
        using var rig = new Rig(page);
        page.RemoveChild(first);
        rig.Pump();
        Assert.Equal(0, second.Layout.AbsoluteBorderBox.Y);
        var c = rig.At(50, 25);
        Assert.InRange((int)c.Red, 20, 235);
        Assert.InRange((int)c.Blue, 20, 235);
        rig.Pump(12);
        Assert.Equal(new SKColor(0, 0, 255), rig.At(50, 25));
    }

    [Theory]
    [InlineData("z")]
    [InlineData("absolute")]
    public void WhatLiesOverThePage_StaysOverThePicture(string how)
    {
        var floating = Absolute(Card(Blue));
        if (how == "z") floating.ZIndex(1);
        var card = Card().Exit(Slow);
        // By its ZIndex wherever it is; without one when it comes last.
        var page = how == "z" ? Page(floating, card) : Page(card, floating);
        using var rig = new Rig(page);
        page.RemoveChild(card);
        rig.Pump();
        Assert.Equal(1, rig.Window.LeavingPictures);
        Assert.Equal(new SKColor(0, 0, 255), rig.At(50, 25));
    }

    [Fact]
    public void OnlyWhatWasRemoved_PlaysItsExit_NotWhatIsInIt()
    {
        var page = Page(Box.New().Children(Card().Exit(Slow)));
        using var rig = new Rig(page);
        page.RemoveChild(page.Children[0]);
        Assert.Equal(0, rig.Window.LeavingPictures);
    }

    [Fact]
    public void AMove_IsNoExit()
    {
        var card = Card().Exit(Slow).Enter(Slow);
        var left = Box.New().Children(card);
        var right = Box.New();
        using var rig = new Rig(Page(left, right));
        right.AddChild(card);
        rig.Pump();
        Assert.Equal(0, rig.Window.LeavingPictures);
        Assert.Equal(SKColors.Red, rig.At(50, 25));
    }

    // ── Joining ──

    [Fact]
    public void WhatJoins_FadesIn_AndTakesAPressFromItsFirstFrame()
    {
        int clicks = 0;
        var page = Page();
        using var rig = new Rig(page);
        page.AddChild(Card().Enter(Slow).OnClick(_ => clicks++));
        rig.Pump(2);
        HalfGone(rig.At(50, 25));
        rig.Session.Window.Click(50, 25);
        Assert.Equal(1, clicks);
        rig.Pump(12);
        Assert.Equal(SKColors.Red, rig.At(50, 25));
    }

    [Fact]
    public void AWindowsFirstContent_AndWhatComesInWithSomethingElse_JustAppear()
    {
        var page = Page(Card().Enter(Slow));
        using var rig = new Rig(page);
        Assert.Equal(SKColors.Red, rig.At(50, 25));
        page.AddChild(Box.New().Children(Card().Enter(Slow)));
        rig.Pump();
        Assert.Equal(SKColors.Red, rig.At(50, 75));
    }

    [Fact]
    public void TheAppsOwnOpacity_IsWhatItFadesFrom()
    {
        var card = Card().Opacity(0.5f).Exit(Slow);
        var page = Page(card);
        using var rig = new Rig(page);
        int before = rig.At(50, 25).Green;
        Assert.InRange(before, 120, 135);
        page.RemoveChild(card);
        rig.Pump();
        Assert.InRange((int)rig.At(50, 25).Green, before + 1, 250);
        Assert.Equal(0.5f, card.Opacity);
    }

    [Fact]
    public void ReducedMotion_KeepsNoPicture_AndStartsNoFade()
    {
        var card = Card().Exit(Slow);
        var page = Page(card);
        using var rig = new Rig(page, new HeadlessOptions { ReducedMotion = true });
        page.RemoveChild(card);
        Assert.Equal(0, rig.Window.LeavingPictures);
        page.AddChild(Card().Enter(Slow));
        rig.Pump();
        Assert.Equal(SKColors.Red, rig.At(50, 25));
    }

    [Fact]
    public void ReducedMotion_TurnedOnMeanwhile_EndsIt()
    {
        var card = Card().Exit(Slow);
        var page = Page(card);
        using var rig = new Rig(page);
        page.RemoveChild(card);
        rig.Pump();
        Assert.Equal(1, rig.Window.LeavingPictures);
        rig.Session.SetReducedMotion();
        rig.Pump();
        Assert.Equal(0, rig.Window.LeavingPictures);
    }

    // ── In a rebuild ──

    private sealed class Cards : Component
    {
        public List<string> Keys = [];
        public Func<string, Element> Make = key => Card().Enter(Slow).Exit(Slow);
        public void Show(params string[] keys) { Keys = [.. keys]; MarkDirty(); }
        public override Element Build() => Page([.. Keys.Select(k => { var c = Make(k); c.Key = k; return c; })]);
    }

    [Fact]
    public void ARebuildMeanwhile_LeavesTheFadeAlone()
    {
        var cards = new Cards();
        using var rig = new Rig(cards.Mount());
        cards.Show("a");
        rig.Pump(2);
        var before = rig.At(50, 25).Green;
        cards.Show("a");
        HalfGone(rig.At(50, 25));
        Assert.Equal(before, rig.At(50, 25).Green);
        rig.Pump(12);
        cards.Show();
        rig.Pump(2);
        before = rig.At(50, 25).Green;
        cards.Show();
        HalfGone(rig.At(50, 25));
        Assert.Equal(before, rig.At(50, 25).Green);
    }

    [Fact]
    public void RemovedInTheMiddleOfItsEnter_ItLeavesFromThere()
    {
        var cards = new Cards();
        using var rig = new Rig(cards.Mount());
        cards.Show("a");
        rig.Pump(2);
        int shown = 255 - rig.At(50, 25).Green;
        Assert.InRange(shown, 20, 235);
        cards.Show();
        Assert.InRange(255 - rig.At(50, 25).Green, shown - 1, shown + 1);
        rig.Pump();
        Assert.InRange(255 - rig.At(50, 25).Green, 1, shown - 1);
    }

    [Fact]
    public void AKeyThatComesBack_TakesOverFromItsOldPicture()
    {
        var cards = new Cards();
        using var rig = new Rig(cards.Mount());
        cards.Show("a");
        rig.Pump(12);
        cards.Show();
        rig.Pump(2);
        int left = 255 - rig.At(50, 25).Green;
        cards.Show("a");
        Assert.Equal(0, rig.Window.LeavingPictures);
        Assert.InRange(255 - rig.At(50, 25).Green, left - 1, left + 1);
        rig.Pump();
        Assert.True(255 - rig.At(50, 25).Green > left);
        rig.Pump(12);
        Assert.Equal(SKColors.Red, rig.At(50, 25));
    }

    [Fact]
    public void TheSameElementThatComesBack_IsWholeWithoutAnEnter_AndHasOnePlace()
    {
        var card = Card().Exit(Slow);
        var page = Page(card);
        using var rig = new Rig(page);
        page.RemoveChild(card);
        rig.Pump(2);
        Assert.Equal(1, rig.Window.LeavingPictures);
        page.AddChild(card);
        rig.Pump();
        Assert.Equal(0, rig.Window.LeavingPictures);
        Assert.Equal(SKColors.Red, rig.At(50, 25));
    }

    [Fact]
    public void AComponentLeavesWithItsRootsExit_AndIsUnmountedAtOnce()
    {
        var inner = new Leaf();
        var host = inner.Mount();
        var page = Page(host);
        using var rig = new Rig(page);
        page.RemoveChild(host);
        Assert.True(inner.Unmounted);
        rig.Pump();
        HalfGone(rig.At(50, 25));
        // Back in a new host: still the same component.
        page.AddChild(inner.Mount());
        Assert.Equal(0, rig.Window.LeavingPictures);
    }

    private sealed class Leaf : Component
    {
        public bool Unmounted;
        protected internal override void OnUnmount() => Unmounted = true;
        public override Element Build() => Card().Exit(Slow);
    }

    // ── Where it is drawn ──

    [Fact]
    public void ItScrollsWithItsParent_AndIsCutByItsClip()
    {
        var card = Card().Exit(Slow);
        var content = Flex.Column().FlexShrink(0).Children(card, Box.New().Width(100).Height(400).FlexShrink(0));
        var view = ScrollView.New().Height(100).Children(content);
        using var rig = new Rig(Page(Box.New().Height(20).FlexShrink(0), view));
        content.RemoveChild(card);
        view.ScrollBy(0, 30);
        rig.Pump();
        HalfGone(rig.At(50, 30));                       // its lower part, 20 high, at the view's top
        Assert.Equal(SKColors.White, rig.At(50, 50));   // it would reach here unscrolled
        Assert.Equal(SKColors.White, rig.At(50, 10));   // and here, unclipped
    }

    [Fact]
    public void InAViewItsParentCannotFill_ItIsNotSkipped()
    {
        // The parent has no height once the card has gone, and a scroll view draws only what has a box in view.
        var card = Card().Exit(Slow);
        var holder = Flex.Column().Children(card);
        using var rig = new Rig(Page(ScrollView.New().Height(100).Children(Flex.Column().Children(holder))));
        holder.RemoveChild(card);
        rig.Pump();
        Assert.Equal(0, holder.Layout.Height);
        HalfGone(rig.At(50, 25));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // and is empty when the card has gone: its opacity group must have room for the picture
    public void ItKeepsItsParentsTransformAndOpacity(bool parentHasASize)
    {
        var card = Card().Exit(Slow);
        var parent = Box.New().Width(100).Opacity(0.5f).TranslateBy(200, 0).Children(card);
        if (parentHasASize) parent.Height(50);
        using var rig = new Rig(Page(parent));
        parent.RemoveChild(card);
        rig.Pump();
        Assert.Equal(SKColors.White, rig.At(50, 25));
        HalfGone(rig.At(250, 25));
        Assert.True(rig.At(250, 25).Green > 127);
    }

    [Fact]
    public void ItMovesWithItsParent_WhenTheWindowIsResized()
    {
        var card = Card().Exit(Slow);
        var parent = Box.New().Width(100).Height(50).Children(card);
        using var rig = new Rig(Page(parent).AlignItems(AlignItems.FlexEnd));
        parent.RemoveChild(card);
        rig.Session.Window.SetClientSize(300, 300);
        rig.Pump(2);
        Assert.Equal(200, parent.Layout.AbsoluteBorderBox.X);
        HalfGone(rig.At(205, 25));
    }

    [Fact]
    public void AStuckHeader_LeavesFromWhereItStood()
    {
        var header = Card().Exit(Slow).Sticky(top: 0);
        var content = Flex.Column().FlexShrink(0).Children(header, Box.New().Width(100).Height(600).FlexShrink(0));
        var view = ScrollView.New().Height(200).Children(content);
        using var rig = new Rig(Page(view));
        view.ScrollBy(0, 100);
        rig.Pump();
        Assert.Equal(SKColors.Red, rig.At(50, 25));
        content.RemoveChild(header);
        rig.Pump();
        HalfGone(rig.At(50, 25));
    }

    [Fact]
    public void ADisabledOne_StaysAsDimAsItWas()
    {
        var card = Card().Exit(Motion.Fade(1000));
        var page = Page(card);
        using var rig = new Rig(page);
        rig.Session.Application.Theme = Theme.Light.With(new ButtonTheme { DisabledOpacity = 0.8f });
        card.IsEnabled = false;
        rig.Pump();
        int before = rig.At(50, 25).Green;
        Assert.InRange(before, 45, 57);
        page.RemoveChild(card);
        rig.Pump();
        Assert.InRange((int)rig.At(50, 25).Green, before, before + 1);
    }

    // ── What drawing it does not do ──

    [Fact]
    public void AListThatLeaves_MakesNoRows_AndItsRowsPlayNothingAsItScrolls()
    {
        int made = 0;
        var list = new VirtualListElement<int>().Items([.. Enumerable.Range(0, 500)]).ItemHeight(20)
            .RenderWith(i => { made++; return Card().Enter(Slow).Exit(Slow); }).Width(200).Height(200).Exit(Slow);
        var page = Page(list);
        using var rig = new Rig(page);
        list.ScrollBy(0, 300);
        rig.Pump();
        Assert.Equal(0, rig.Window.LeavingPictures);
        Assert.Equal(SKColors.Red, rig.At(50, 25));

        list.ScrollBy(0, 600);
        page.RemoveChild(list);
        made = 0;
        rig.Pump(2);
        Assert.Equal(1, rig.Window.LeavingPictures);
        Assert.Equal(0, made);
    }

    [Fact]
    public void ASpinnerThatLeaves_KeepsItsTurn_AndTheLoopGoesIdle()
    {
        var spinner = Spinner.New(40).Exit(Slow);
        var page = Page(spinner);
        using var rig = new Rig(page, new HeadlessOptions { RecordDrawCalls = true });
        rig.Pump(8);
        Assert.NotEqual(0f, spinner.Phase);
        // The brightest dot says how far round it is: the same in the picture as in the last frame before it.
        string before = Dots();
        page.RemoveChild(spinner);
        Assert.Equal(0f, spinner.Phase);
        Assert.Equal(before, Dots());
        rig.Pump(15);

        string Dots()
        {
            rig.Session.Window.RenderLog.Clear();
            rig.Session.Window.CapturePixels().Dispose();
            return string.Join("\n", rig.Session.Window.RenderLog.Ops.Where(op => op.Name.StartsWith("Draw")).Select(op => op.Args));
        }
        Assert.Equal(0, rig.Window.LeavingPictures);
        Assert.False(AnimationManager.HasActiveAnimations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneThatCannotBeDrawnAnyMore_IsDropped_AndNobodyIsTold(bool appListens)
    {
        bool disposed = false;
        var canvas = Canvas.New(ctx =>
        {
            ObjectDisposedException.ThrowIf(disposed, typeof(Canvas));
            ctx.DrawRect(new Rect(0, 0, 100, 50), Red);
        }).Width(100).Height(50).Exit(Slow);
        var page = Page(Card(Blue), canvas);
        using var rig = new Rig(page);
        int told = 0;
        if (appListens) rig.Session.Application.UnhandledException += _ => told++;
        page.RemoveChild(canvas);
        disposed = true;
        rig.Pump();
        Assert.Equal(0, told);
        Assert.Equal(0, rig.Window.LeavingPictures);
        Assert.Equal(new SKColor(0, 0, 255), rig.At(50, 25));
    }

    // ── Letting go ──

    [Theory]
    [InlineData("the animation ends")]
    [InlineData("its parent is removed")]
    [InlineData("another root")]
    [InlineData("the window closes")]
    public void ThePicture_IsLetGoOf_When(string what)
    {
        using var rig = new Rig(Page());
        var second = rig.Session.CreateWindow(width: 200, height: 200);
        var weak = ShowAndRemove(rig, second);
        Assert.Equal(1, second.Window.LeavingPictures);
        switch (what)
        {
            case "the animation ends": rig.Pump(12); break;
            case "its parent is removed": second.Window.Root!.RemoveChild(second.Window.Root.Children[0]); break;
            case "another root": second.SetRoot(Page()); break;
            default: second.Window.Dispose(); break;
        }
        Assert.Equal(0, second.Window.LeavingPictures);
        Assert.Equal(0, LeavingPicture.Count);
        // The frame drawn last kept what it drew: a few without it.
        rig.Pump(3);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.IsAlive, "the picture's element is still held");
        GC.KeepAlive(second);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ShowAndRemove(Rig rig, HeadlessWindow window)
    {
        var card = Card().Exit(Slow).Children(Text.New("Gone"), new Leaf().Mount());
        var parent = Box.New().Children(card);
        window.SetRoot(Page(parent));
        rig.Pump(2);
        parent.RemoveChild(card);
        return new WeakReference(card);
    }

    // ── Overlays ──

    [Fact]
    public async Task ADialog_GivesTheKeyboardBackAtOnce_AndFadesInParts()
    {
        var field = TextInput.New("").Width(100);
        using var rig = new Rig(Page(field), new HeadlessOptions { RecordDrawCalls = true });
        field.Focus();
        var answer = Dialog.Confirm(rig.Window, "Delete", "Sure?");
        rig.Pump(12);
        var dark = rig.At(5, 290);
        rig.Session.Window.PressKey(KeyCode.Escape);
        Assert.True(answer.IsCompleted);
        Assert.False(await answer);
        Assert.Empty(rig.Session.Window.OverlayContents);
        Assert.Same(field, rig.Window.FocusedElement);

        rig.Session.Window.RenderLog.Clear();
        rig.Pump(2);
        Assert.Equal(1, rig.Window.LeavingPictures);
        Assert.InRange(rig.At(5, 290).Red, dark.Red + 1, 254);
        // The panel is a group of its own size, and the scrim, before it, a fainter rectangle. As one group
        // the two would take a layer the size of the window.
        var ops = rig.Session.Window.RenderLog.Ops.Select(op => op.Name).ToList();
        var scrims = rig.Session.Window.RenderLog.Named("DrawRect").Where(op => op.Args.StartsWith("(0,0 400x300)")).ToList();
        Assert.NotEmpty(scrims);
        Assert.True(rig.Session.Window.RenderLog.Ops.ToList().IndexOf(scrims[0]) < ops.IndexOf("PushOpacity"));
        rig.Pump(12);
        Assert.Equal(SKColors.White, rig.At(5, 290));
        Assert.Equal(0, rig.Window.LeavingPictures);
    }

    [Fact]
    public void ADialogThatLeaves_IsUnderTheOneOpenedNext()
    {
        using var rig = new Rig(Page());
        var first = rig.Window.ShowOverlay(Card().Exit(Slow), 0, 0);
        rig.Pump();
        rig.Window.CloseOverlay(first);
        rig.Window.ShowOverlay(Card(Blue), 0, 0);
        rig.Pump();
        Assert.Equal(1, rig.Window.LeavingPictures);
        Assert.Equal(new SKColor(0, 0, 255), rig.At(50, 25));
    }

    [Fact]
    public void OverlaysThatLeaveTogether_KeepTheirOrder()
    {
        using var rig = new Rig(Page());
        var under = rig.Window.ShowOverlay(Card().Exit(Motion.Fade(1000)), 0, 0);
        var over = rig.Window.ShowOverlay(Card(Blue).Exit(Motion.Fade(1000)), 0, 0);
        rig.Pump();
        rig.Window.CloseOverlay(over);
        rig.Window.CloseOverlay(under);
        rig.Pump();
        Assert.Equal(2, rig.Window.LeavingPictures);
        Assert.InRange((int)rig.At(50, 25).Blue, 250, 255);
    }

    [Fact]
    public void AnAppsOwnOverlay_ComesAndGoesAsItAsks()
    {
        using var rig = new Rig(Page());
        var content = Card().Enter(Slow).Exit(Slow);
        var handle = rig.Window.ShowOverlay(content, 0, 0);
        rig.Pump(2);
        HalfGone(rig.At(50, 25));
        rig.Pump(12);
        rig.Window.CloseOverlay(handle);
        rig.Pump(2);
        HalfGone(rig.At(50, 25));
        // Shown again meanwhile: it has one place.
        rig.Window.ShowOverlay(content, 0, 100);
        Assert.Equal(0, rig.Window.LeavingPictures);
        rig.Pump(12);
        Assert.Equal(SKColors.White, rig.At(50, 25));
        Assert.Equal(SKColors.Red, rig.At(50, 125));
    }

    [Fact]
    public void APopoverThatLeaves_BuildsNothing_UntilItHasGone()
    {
        var chosen = new Signal<string>("One");
        int builds = 0;
        var popover = new Popover(() => { builds++; return Text.New(chosen.Value); });
        var anchor = Button.New("Pick").Width(100);
        using var rig = new Rig(Page(anchor));
        popover.Open(anchor);
        rig.Pump(2);
        builds = 0;
        popover.Close();
        chosen.Value = "Two";
        chosen.Value = "Three";
        rig.Pump(2);
        Assert.Equal(1, rig.Window.LeavingPictures);
        Assert.Equal(0, builds);
        rig.Pump(12);
        Assert.Equal(1, builds);
        chosen.Value = "Four";      // and it follows again what it read
        Assert.Equal(2, builds);
    }

    [Fact]
    public void AnEmptyFieldThatHadTheFocus_ShowsNoPlaceholderAsItLeaves()
    {
        var popover = new Popover(() => TextInput.New("").PlaceholderText("Search").Width(100));
        var anchor = Button.New("Find").Width(100);
        using var rig = new Rig(Page(anchor), new HeadlessOptions { RecordDrawCalls = true });
        popover.Open(anchor);
        rig.Pump(2);
        Assert.IsType<TextInputElement>(rig.Window.FocusedElement);
        popover.Close();
        rig.Session.Window.RenderLog.Clear();
        rig.Pump(2);
        Assert.Equal(1, rig.Window.LeavingPictures);
        Assert.DoesNotContain(rig.Session.Window.RenderLog.Named("DrawText"), op => op.Args.Contains("Search"));
    }

    [Fact]
    public void AMenu_Fades_UnlessAnotherOpens()
    {
        using var rig = new Rig(Page());
        ContextMenuItem[] items = [new() { Label = "Copy", Action = () => { } }];
        rig.Window.OpenContextMenu(items, new(10, 10));
        rig.Pump();
        rig.Session.Window.PressKey(KeyCode.Escape);
        rig.Pump();
        Assert.Empty(rig.Session.Window.OverlayContents);
        Assert.Equal(1, rig.Window.LeavingPictures);
        rig.Window.OpenContextMenu(items, new(200, 10));
        Assert.Equal(0, rig.Window.LeavingPictures);
    }

    [Theory]
    [InlineData("close all")]
    [InlineData("resize")]
    [InlineData("never drawn")]
    public void AnOverlayLeavesNoPicture_When(string what)
    {
        using var rig = new Rig(Page());
        var handle = rig.Window.ShowOverlay(Card().Exit(Slow), 0, 0);
        if (what != "never drawn") rig.Pump();
        rig.Window.CloseOverlay(handle);
        Assert.Equal(what == "never drawn" ? 0 : 1, rig.Window.LeavingPictures);
        if (what == "close all") rig.Window.CloseOverlays();
        if (what == "resize") rig.Session.Window.SetClientSize(300, 300);
        rig.Pump();
        Assert.Equal(0, rig.Window.LeavingPictures);
    }

    // ── Motion ──

    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void AFade_TakesATimeThereIs(float seconds) => Assert.Throws<ArgumentOutOfRangeException>(() => Motion.Fade(seconds));

    [Fact]
    public void AFadeOfNoTime_IsNone()
    {
        Assert.Equal(default, Motion.Fade(0));
        var card = Card().Exit(Motion.Fade(0));
        var page = Page(card);
        using var rig = new Rig(page);
        page.RemoveChild(card);
        Assert.Equal(0, rig.Window.LeavingPictures);
    }
}
