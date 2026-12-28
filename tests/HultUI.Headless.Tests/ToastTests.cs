using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using Xunit;

namespace HultUI.Headless.Tests;

public class ToastTests
{
    private sealed class Page : Component
    {
        public readonly ToastHost Toasts;
        public int Saves;
        /// <summary>Builds of the page, and calls of the toast's <c>onChanged</c>.</summary>
        public int Builds, Changes;
        /// <summary>The opacity the toast was drawn at, frame by frame, while one was mounted.</summary>
        public readonly List<float> Drawn = [];

        public Page() => Toasts = new ToastHost(() => { Changes++; MarkDirty(); });

        /// <summary>A rebuild for something else than the toast.</summary>
        public void Rebuild() => MarkDirty();

        public override Element Build()
        {
            Builds++;
            // A button pinned to the bottom edge, under where the strip will lie.
            var save = Box.New().Padding(new Thickness(8, 14)).OnClick(_ => Saves++)
                .Children(TextElement.New("Save"));
            save.AccessibleName = "Save";
            // Out of the flow, so the page lays out as it would without it.
            var frames = Canvas.New(_ => { if (Shown() is { } toast) Drawn.Add(toast.Opacity); })
                .Width(Dimension.Px(1)).Height(Dimension.Px(1));
            frames.Position.Type = PositionType.Absolute;
            var root = Flex.Column().Children(
                Box.New().FlexGrow(1),
                Flex.Row().JustifyContent(JustifyContent.FlexEnd).Children(save),
                frames);
            if (Toasts.Build() is { } strip) root.AddChild(strip);
            return root;
        }

        /// <summary>The toast mounted on the page, if any.</summary>
        public ToastElement? Shown()
        {
            var children = Mount().Children[0].Children;
            for (int i = 0; i < children.Count; i++)
                if (children[i].Key == "toast" && children[i].Children[0] is ToastElement toast) return toast;
            return null;
        }
    }

    private static (HeadlessSession session, Page page) Mount(int width = 600, int height = 400)
    {
        var session = HeadlessSession.Create(width: width, height: height);
        var page = new Page();
        session.Window.SetRoot(page.Mount());
        session.PumpFrame();
        return (session, page);
    }

    [Fact]
    public void Flash_ShowsAnAlert_ThatFadesIn_AndGoesAfterItsTime()
    {
        var (session, page) = Mount();
        using var _ = session;

        page.Toasts.Flash("Saved");
        session.PumpFrame();
        var toast = session.Window.FindByRole(AccessibilityRole.Alert, "Saved");
        Assert.NotNull(toast);
        Assert.InRange(page.Toasts.Opacity, 0.01f, 0.99f);

        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        Assert.Equal(1f, page.Toasts.Opacity);
        // Bottom-centre.
        var box = toast!.Element.Layout.AbsoluteBorderBox;
        Assert.InRange(box.X + box.Width / 2, 290, 310);
        Assert.Equal(400 - 22, box.Bottom, 1);

        session.PumpFrame(TimeSpan.FromMilliseconds(1400));   // t≈1.6 s: inside the 1.7 s hold
        Assert.True(page.Toasts.IsShowing);
        Assert.Equal(1f, page.Toasts.Opacity);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));    // t≈1.8 s: the hold ran out, the fade began
        session.PumpFrame(TimeSpan.FromMilliseconds(100));    // mid-fade
        Assert.True(page.Toasts.IsShowing);
        Assert.InRange(page.Toasts.Opacity, 0.01f, 0.99f);
        session.PumpFrame(TimeSpan.FromMilliseconds(300));    // gone
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Alert, "Saved"));
    }

    [Fact]
    public void ASecondFlash_Replaces_AndRestartsTheClock_WithoutBlinking()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("First");
        session.PumpFrame(TimeSpan.FromMilliseconds(1500));
        Assert.Equal(1f, page.Toasts.Opacity);

        page.Toasts.Flash("Second");
        session.PumpFrame();
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Alert, "First"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Alert, "Second"));
        Assert.Equal(1f, page.Toasts.Opacity);

        session.PumpFrame(TimeSpan.FromMilliseconds(1500));   // the first clock would have run out
        Assert.True(page.Toasts.IsShowing);
        session.PumpFrame(TimeSpan.FromMilliseconds(600));    // the second runs out; fading
        session.PumpFrame(TimeSpan.FromMilliseconds(300));    // faded
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
    }

    [Fact]
    public void WithAnAction_ItStaysUntilAnswered_AndItsButtonRunsAndDismisses()
    {
        var (session, page) = Mount();
        using var _ = session;
        int ran = 0;
        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => ran++));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));

        var toast = session.Window.FindByRole(AccessibilityRole.Button, "Create merge request");
        Assert.NotNull(toast);
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Alert, "Pushed main"));
        session.PumpFrame(TimeSpan.FromMinutes(10));
        Assert.True(page.Toasts.IsShowing);
        Assert.Equal(1f, page.Toasts.Opacity);

        toast!.Click();
        session.PumpFrame();
        Assert.Equal(1, ran);
        Assert.False(page.Toasts.IsShowing);
    }

    [Fact]
    public void Dismiss_TakesItDownNow()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("Copied");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        page.Toasts.Dismiss();
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Alert, "Copied"));
    }

    [Fact]
    public void TheStrip_LetsClicksThrough_ToWhatIsUnderIt()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("Saved");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));

        var save = session.Window.FindByRole(AccessibilityRole.Button, "Save")!;
        var strip = session.Window.FindByRole(AccessibilityRole.Alert, "Saved")!.Element.Parent!;
        var saveBox = save.Element.Layout.AbsoluteBorderBox;
        Assert.True(strip.Layout.AbsoluteBorderBox.Contains(new Point(saveBox.X + 5, saveBox.Y + 5)),
            "the strip should lie over the button for this to prove anything");

        save.Click();
        Assert.Equal(1, page.Saves);
    }

    // ── Time enough, and a way to it without a mouse (plan 25, B9) ──

    private static AccessibilityNode Button(HeadlessSession session, string name) =>
        session.Window.FindByRole(AccessibilityRole.Button, name)!.Node;

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static string? FocusedName(HeadlessSession session) =>
        Focused(session) is { } element ? AccessibilityTreeBuilder.ResolveName(element) : null;

    /// <summary>A page with a field that has the focus, and toasts over it.</summary>
    private static (HeadlessSession session, ToastHost toasts, TextInputElement field) WithAField()
    {
        var session = HeadlessSession.Create(600, 400);
        var page = new FieldPage();
        session.Window.SetRoot(page.Mount());
        session.PumpFrame();
        page.Field.Current!.Focus();
        return (session, page.Toasts, page.Field.Current!);
    }

    private sealed class FieldPage : Component
    {
        public readonly ToastHost Toasts;
        public readonly Core.Reactivity.Ref<TextInputElement> Field = new();
        public FieldPage() => Toasts = new ToastHost(MarkDirty);

        public override Element Build()
        {
            var root = Flex.Column().Children(TextInputElement.New().WithRef(Field), Box.New().FlexGrow(1));
            if (Toasts.Build() is { } strip) root.AddChild(strip);
            return root;
        }
    }

    [Fact]
    public void Tab_ReachesTheAction_AndTheCloseButton_AndEnterAnswers()
    {
        var (session, toasts, field) = WithAField();
        using var _ = session;
        int ran = 0;
        toasts.Flash("Message deleted", action: ("Undo", () => ran++));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));

        session.Window.PressKey(KeyCode.Tab);
        Assert.Equal("Undo", FocusedName(session));
        session.Window.PressKey(KeyCode.Tab);
        Assert.Equal("Close", FocusedName(session));
        session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame();

        Assert.Equal(1, ran);
        Assert.False(toasts.IsShowing);
        Assert.Same(field, Focused(session));   // typing goes on where it was
    }

    [Theory]
    [InlineData(KeyCode.Escape)]
    [InlineData(KeyCode.Enter)]    // on the close button
    public void ClosedFromTheKeyboard_RunsNothing_AndGivesTheFocusBack(KeyCode key)
    {
        var (session, toasts, field) = WithAField();
        using var _ = session;
        int ran = 0;
        toasts.Flash("Message deleted", action: ("Undo", () => ran++));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.Tab);

        session.Window.PressKey(key);
        session.PumpFrame();

        Assert.Equal(0, ran);
        Assert.False(toasts.IsShowing);
        Assert.Same(field, Focused(session));
    }

    [Fact]
    public void ActingOnAToast_ThatMovesTheFocus_KeepsItsMove()
    {
        var (session, toasts, _) = WithAField();
        using var s = session;
        toasts.Flash("Message deleted", action: ("Undo", () => session.Window.Window.ClearFocus()));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));

        Button(session, "Undo");
        session.Window.FindByRole(AccessibilityRole.Button, "Undo")!.Click();
        session.PumpFrame();

        Assert.Null(Focused(session));
    }

    [Fact]
    public void AClickBesideTheAction_IsNoAnswer_AndCloseClosesOnly()
    {
        var (session, page) = Mount();
        using var _ = session;
        int ran = 0;
        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => ran++));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var text = Texts(page.Shown()!)[0].WindowBorderBox;

        session.Window.Click(text.X + 5, text.Y + 5);
        session.PumpFrame();
        Assert.True(page.Toasts.IsShowing);
        Assert.Equal(0, ran);

        var close = session.Window.FindByRole(AccessibilityRole.Button, "Close")!;
        var box = close.Element.Layout.AbsoluteBorderBox;
        Assert.True(box.Width >= 24 && box.Height >= 24, $"the close button is {box.Width}×{box.Height}");
        close.Click();
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
        Assert.Equal(0, ran);
    }

    [Fact]
    public void AClickOnAPlainToast_ClosesIt()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("Saved");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));

        session.Window.FindByRole(AccessibilityRole.Alert, "Saved")!.Click();
        session.PumpFrame();

        Assert.False(page.Toasts.IsShowing);
    }

    [Fact]
    public void ThePointerOnAToast_HoldsIt_AndItHasItsWholeTimeOnceThePointerLeaves()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("Saved");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var pill = page.Shown()!.WindowBorderBox;

        session.Window.MoveMouse(pill.X + 5, pill.Y + 5);
        session.PumpFrame(TimeSpan.FromMinutes(1));
        Assert.Equal(1f, page.Toasts.Opacity);

        session.Window.MoveMouse(5, 5);
        session.PumpFrame(TimeSpan.FromMilliseconds(1600));
        Assert.True(page.Toasts.IsShowing);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
    }

    [Fact]
    public void ThePointerComingToAFadingToast_BringsItBackWhole()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("Saved");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame(TimeSpan.FromMilliseconds(1600));
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        Assert.InRange(page.Toasts.Opacity, 0.05f, 0.95f);
        var pill = page.Shown()!.WindowBorderBox;

        session.Window.MoveMouse(pill.X + 5, pill.Y + 5);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame(TimeSpan.FromSeconds(10));

        Assert.True(page.Toasts.IsShowing);
        Assert.Equal(1f, page.Toasts.Opacity);
    }

    /// <summary>An app that gave its action a time: the focus holds it, as the pointer does.</summary>
    [Fact]
    public void TheFocusInATimedToast_HoldsIt()
    {
        var (session, toasts, field) = WithAField();
        using var _ = session;
        toasts.Flash("Message deleted", action: ("Undo", () => { }), seconds: 2f);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame(TimeSpan.FromMinutes(1));
        Assert.True(toasts.IsShowing);

        field.Focus();
        session.PumpFrame(TimeSpan.FromMilliseconds(1900));
        Assert.True(toasts.IsShowing);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        session.PumpFrame();
        Assert.False(toasts.IsShowing);
    }

    [Fact]
    public void ATappedToast_IsNotHeldByTheFingerThatLeft()
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        page.Toasts.Flash(Middling);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        Pull(session, page.Shown()!, 30);
        session.Window.TouchUp(0);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));

        page.Toasts.Flash("Another");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame(TimeSpan.FromMilliseconds(1700));
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
    }

    // ── A notice does not take an unanswered question away ──

    private static List<string> Up(HeadlessSession session)
    {
        session.PumpFrame();
        return [.. Walk(session.Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.Alert).Select(n => n.Name!)];
        static IEnumerable<AccessibilityNode> Walk(AccessibilityNode n) => n.Children.SelectMany(Walk).Prepend(n);
    }

    [Fact]
    public void ANotice_ShowsAboveAnUnansweredQuestion_AndGoesAlone()
    {
        var (session, page) = Mount();
        using var _ = session;
        int ran = 0;
        page.Toasts.Flash("Message deleted", action: ("Undo", () => ran++));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var undo = session.Window.FindByRole(AccessibilityRole.Button, "Undo")!.Element;
        var at = undo.WindowBorderBox;

        page.Toasts.Flash("Copied");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        Assert.Equal(["Copied", "Message deleted"], Up(session));
        Assert.Equal("Copied", page.Toasts.Message);
        Assert.Equal(at, undo.WindowBorderBox);     // its button did not move under the pointer
        Assert.True(page.Shown()!.WindowBorderBox.Bottom < undo.Parent!.WindowBorderBox.Y);

        page.Toasts.Flash("Copied again");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        Assert.Equal(["Copied again", "Message deleted"], Up(session));

        session.PumpFrame(TimeSpan.FromMilliseconds(1700));
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        Assert.Equal(["Message deleted"], Up(session));
        Assert.Equal("Message deleted", page.Toasts.Message);

        session.Window.FindByRole(AccessibilityRole.Button, "Undo")!.Click();
        Assert.Equal(1, ran);
        Assert.False(page.Toasts.IsShowing);
    }

    [Fact]
    public void AQuestion_TakesThePlaceOfTheNoticeBeforeIt_AndOfTheQuestionBeforeIt()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("Pushing…");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var pill = page.Shown();

        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => { }));
        Assert.Equal(1f, page.Toasts.Opacity);      // no blink
        Assert.Equal(["Pushed main"], Up(session));
        Assert.Same(pill, page.Shown());

        page.Toasts.Flash("Copied");
        page.Toasts.Flash("Created !7", action: ("Open", () => { }));
        Assert.Equal(["Created !7"], Up(session));
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Button, "Create merge request"));

        page.Toasts.Flash("Copied");
        page.Toasts.Dismiss();
        Assert.Empty(Up(session));
    }

    [Fact]
    public void AReader_HearsThatThereIsSomethingToAnswer()
    {
        var (session, page) = Mount();
        using var _ = session;
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        bridge.ClearAnnouncements();

        page.Toasts.Flash("Message deleted", action: ("Undo", () => { }));
        session.PumpFrames(2);

        Assert.Equal("Message deleted, Undo", Assert.Single(bridge.Announcements).Text);
    }

    // ── At a phone's width (plan 20) ──

    private const string Long = "The transcode would not play on this device, so the original file is playing instead, over your limit";

    /// <summary>The message is the first text in the pill; the verb, if any, the second.</summary>
    private static TextElement[] Texts(ToastElement toast) =>
        [.. toast.Children.OfType<TextElement>(), .. toast.Children.OfType<ButtonElement>().Select(b => (TextElement)b.Children[0])];

    /// <summary>A toast was one line: at a phone's 360 DIP a long message ran to the window's
    /// edges and was cut off there. It wraps inside the window, with a margin at either side, and
    /// all of it shows: more than one line, fewer than the four after which it would end in "…".</summary>
    [Fact]
    public void ALongToast_InANarrowWindow_WrapsInsideIt_AndShowsAllOfIt()
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        page.Toasts.Flash("Saved");
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        float line = Texts(page.Shown()!)[0].Layout.AbsoluteBorderBox.Height;
        var shortPill = page.Shown()!.Layout.AbsoluteBorderBox;
        Assert.True(shortPill.Width < 200, $"a short toast is {shortPill.Width} wide: it should not fill the strip");

        page.Toasts.Flash(Long);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var toast = page.Shown()!;
        var pill = toast.Layout.AbsoluteBorderBox;
        Assert.True(pill.X >= 16 - 0.5f && pill.Right <= 360 - 16 + 0.5f, $"the pill spans {pill.X}..{pill.Right} in a window 360 wide");
        Assert.Equal(640 - 22, pill.Bottom, 1);
        // The room the pill wraps in, which the pill itself need not fill: its lines end at a word.
        var room = toast.Parent!.Layout.AbsoluteContentBox;
        Assert.True(room.X >= 16 - 0.5f && room.Right <= 360 - 16 + 0.5f, $"the pill's room spans {room.X}..{room.Right} in a window 360 wide");

        var text = Texts(toast)[0].Layout.AbsoluteBorderBox;
        Assert.True(text.Right <= pill.Right, $"the message ends at {text.Right}, past the pill's {pill.Right}");
        Assert.True(text.Height >= 2 * line - 1 && text.Height <= 3 * line + 1,
            $"the message is {text.Height} tall, a line {line}: it should wrap to two or three lines");
        // Still named by all of it.
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Alert, Long));
    }

    /// <summary>With a verb, the message wraps and the verb stays whole, on one line, inside the pill.</summary>
    [Fact]
    public void ALongToast_WithAnAction_KeepsTheVerbWhole()
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        page.Toasts.Flash("Saved", action: ("Play from start", () => { }));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var verbAlone = Texts(page.Shown()!)[1].Layout.AbsoluteBorderBox;

        page.Toasts.Flash(Long, action: ("Play from start", () => { }));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var toast = page.Shown()!;
        var pill = toast.Layout.AbsoluteBorderBox;
        var verb = Texts(toast)[1].Layout.AbsoluteBorderBox;
        Assert.True(pill.X >= 16 - 0.5f && pill.Right <= 360 - 16 + 0.5f, $"the pill spans {pill.X}..{pill.Right} in a window 360 wide");
        Assert.Equal(verbAlone.Width, verb.Width, 1);
        Assert.Equal(verbAlone.Height, verb.Height, 1);
        Assert.True(verb.Right <= pill.Right, $"the verb ends at {verb.Right}, past the pill's {pill.Right}");
        Assert.True(Texts(toast)[0].Layout.AbsoluteBorderBox.Height > verb.Height + 1, "the message should wrap beside the verb");
    }

    // ── Swiped away (plan 20) ──

    private const string Middling = "The transcode won't play here, so this is the original";

    /// <summary>A finger on the toast's centre drags it <paramref name="by"/> sideways in steps of
    /// 10, a frame of 50 ms between (200 DIP a second: no flick), and stays down.</summary>
    private static void Pull(HeadlessSession session, ToastElement toast, float by)
    {
        var box = toast.Layout.AbsoluteBorderBox;
        float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
        session.Window.TouchDown(0, x, y);
        int steps = (int)MathF.Ceiling(Math.Abs(by) / 10f);
        for (int i = 1; i <= steps; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(50));
            session.Window.TouchMove(0, x + by * i / steps, y);
        }
        session.PumpFrame();
    }

    private static float PulledBy(ToastElement toast) => toast.Transform?.TranslateX ?? 0f;

    /// <summary>A plain toast had no way to go before its time, and on a phone it lies over what
    /// is at the window's bottom (the player's buttons) for that long; and it still takes the taps
    /// that land on it. A finger pulls it sideways, it fades as it goes, and let go past
    /// <c>SwipeFraction</c> of its width it slides the rest of the way and is gone.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ASwipe_PullsTheToastSideways_AndFarEnough_SendsItAway(int direction)
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        page.Toasts.Flash(Middling);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var toast = page.Shown()!;
        float width = toast.Layout.AbsoluteBorderBox.Width;

        Pull(session, toast, direction * width * 0.25f);
        Assert.Equal(direction * width * 0.25f, PulledBy(page.Shown()!), 1);
        Assert.InRange(page.Shown()!.Opacity, 0.7f, 0.8f);

        session.Window.TouchMove(0, toast.Layout.AbsoluteBorderBox.X + width / 2 + direction * width * 0.5f, toast.Layout.AbsoluteBorderBox.Y + 5);
        session.PumpFrame(TimeSpan.FromMilliseconds(50));
        session.Window.TouchUp(0);
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        Assert.True(Math.Abs(PulledBy(page.Shown()!)) > width * 0.5f, $"sliding away: at {PulledBy(page.Shown()!)}");
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Alert, Middling));
    }

    /// <summary>Let go short of that, it slides back; and it does not time out while the finger
    /// holds it, then has its whole time again from the release.</summary>
    [Fact]
    public void AShortSwipe_SlidesBack_AndTheToastHasItsWholeTimeAgain()
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        page.Toasts.Flash(Middling);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var toast = page.Shown()!;
        float width = toast.Layout.AbsoluteBorderBox.Width;

        Pull(session, toast, width * 0.2f);
        session.PumpFrame(TimeSpan.FromSeconds(2));     // past a plain toast's 1.7 s, held
        Assert.True(page.Toasts.IsShowing);
        Assert.Equal(1f, page.Toasts.Opacity);

        session.Window.TouchUp(0);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        Assert.Equal(0f, PulledBy(page.Shown()!));
        Assert.Equal(1f, page.Shown()!.Opacity);
        session.PumpFrame(TimeSpan.FromMilliseconds(1400));   // ≈1.6 s from the release
        Assert.True(page.Toasts.IsShowing);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));    // its time ran out, the fade began
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
    }

    /// <summary>Caught as it fades out, it comes back whole while the finger holds it.</summary>
    [Fact]
    public void AToastCaughtAsItFadesOut_ComesBackWhole()
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        page.Toasts.Flash(Middling);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame(TimeSpan.FromMilliseconds(1400));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));    // the hold ran out, the fade began
        session.PumpFrame(TimeSpan.FromMilliseconds(90));     // mid-fade
        Assert.InRange(page.Toasts.Opacity, 0.05f, 0.95f);

        // Down and past the slop at once, before the fade can finish.
        var box = page.Shown()!.Layout.AbsoluteBorderBox;
        session.Window.TouchDown(0, box.X + box.Width / 2, box.Y + box.Height / 2);
        session.Window.TouchMove(0, box.X + box.Width / 2 + 20, box.Y + box.Height / 2);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame(TimeSpan.FromSeconds(2));
        Assert.True(page.Toasts.IsShowing);
        Assert.Equal(1f, page.Toasts.Opacity);
        session.Window.TouchUp(0);
    }

    /// <summary>A flick sends it away from well short of the distance a slow pull needs.</summary>
    [Fact]
    public void AFlick_SendsItAway()
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        page.Toasts.Flash(Middling);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var box = page.Shown()!.Layout.AbsoluteBorderBox;
        var from = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);

        session.Window.Swipe(from, new Point(from.X + box.Width * 0.25f, from.Y), TimeSpan.FromMilliseconds(60), steps: 4);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
    }

    /// <summary>With a verb, swiping it away is not choosing the verb.</summary>
    [Fact]
    public void ASwipedToastWithAnAction_DoesNotRunIt()
    {
        var (session, page) = Mount(width: 360, height: 640);
        using var _ = session;
        int ran = 0;
        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => ran++));
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        var toast = page.Shown()!;

        Pull(session, toast, toast.Layout.AbsoluteBorderBox.Width * 0.6f);
        session.Window.TouchUp(0);
        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
        Assert.Equal(0, ran);
    }

    // ── The fades are drawn on the toast, not built (plan 17, round 3, step 12) ──

    /// <summary>The fades called <c>onChanged</c> on every step, and every app hands it the
    /// <c>MarkDirty</c> of its whole window: Junction rebuilt itself 23 times for one toast. Now
    /// the owner hears of a toast twice, when it appears and when it goes, in the real loop.</summary>
    [Fact]
    public void AToast_RebuildsItsOwnerWhenItAppearsAndWhenItGoes_NotForItsFades()
    {
        var (session, page) = Mount();
        using var _ = session;
        int builds = page.Builds;

        page.Toasts.Flash("Saved");
        session.RunLoop(() => !page.Toasts.IsShowing, limit: TimeSpan.FromSeconds(5));

        Assert.Equal(2, page.Changes);
        Assert.Equal(2, page.Builds - builds);
        // And the fades were drawn: a frame for each step of 0.12 s in and 0.18 s out, at 60 Hz.
        Assert.InRange(page.Drawn.Count, 17, 22);
    }

    /// <summary>Each fade step writes the toast on screen: drawn rising to whole, held, then
    /// falling to nothing, frame by frame, with no rebuild between.</summary>
    [Fact]
    public void TheToastOnScreen_FadesIn_AndOut_FrameByFrame()
    {
        var (session, page) = Mount();
        using var _ = session;

        page.Toasts.Flash("Saved");
        session.RunLoop(() => !page.Toasts.IsShowing, limit: TimeSpan.FromSeconds(5));

        var drawn = page.Drawn;
        int top = drawn.IndexOf(1f);
        Assert.True(top > 2, $"drawn {string.Join(" ", drawn)}");
        for (int i = 1; i <= top; i++)
            Assert.True(drawn[i] > drawn[i - 1], $"fading in, frame {i}: {string.Join(" ", drawn)}");
        int falling = drawn.FindIndex(top, o => o < 1f);
        Assert.True(drawn.Count - falling >= 8, $"fading out: {string.Join(" ", drawn)}");
        for (int i = falling + 1; i < drawn.Count; i++)
            Assert.True(drawn[i] < drawn[i - 1], $"fading out, frame {i}: {string.Join(" ", drawn)}");
        Assert.True(drawn[^1] < 0.01f, $"the last frame with the toast drew it at {drawn[^1]}");
    }

    /// <summary>A rebuild in the middle of a fade (the owner's, for anything else) builds the toast
    /// at the fade's level, and the steps after it still reach the toast on screen.</summary>
    [Fact]
    public void ARebuildMidFade_KeepsTheLevel_AndTheFadeGoesOnOnScreen()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("Saved");
        session.PumpFrame();
        session.PumpFrame();
        float level = page.Toasts.Opacity;
        Assert.InRange(level, 0.05f, 0.95f);

        int builds = page.Builds;
        page.Rebuild();
        Assert.Equal(builds + 1, page.Builds);
        Assert.Equal(level, page.Shown()!.Opacity);

        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        Assert.Equal(1f, page.Shown()!.Opacity);
    }

    /// <summary>What a screen reader is told is what it was told when every fade frame rebuilt:
    /// the alert and its text added when the toast appears, its message announced once, both
    /// removed when it goes, and nothing in between.</summary>
    [Fact]
    public void AScreenReader_HearsTheToastAppearOnceAndGoOnce()
    {
        var (session, page) = Mount();
        using var _ = session;
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        bridge.ClearDiffs();
        bridge.ClearAnnouncements();

        page.Toasts.Flash("Saved");
        session.RunLoop(() => !page.Toasts.IsShowing, limit: TimeSpan.FromSeconds(5));
        for (int i = 0; i < 6; i++) session.PumpFrame(TimeSpan.FromMilliseconds(50));   // trailing refreshes

        var told = bridge.Diffs.Where(d => !d.IsEmpty).Select(Told).ToList();
        Assert.Equal(["+Alert:Saved +Label:Saved", "-Label:Saved -Alert:Saved"], told);
        var announced = Assert.Single(bridge.Announcements);
        Assert.Equal("Saved", announced.Text);
        Assert.Equal(AnnouncementPoliteness.Polite, announced.Politeness);
        Assert.Equal(AccessibilityRole.Alert, announced.Source?.Role);
    }

    // ── A second Flash in the middle of a fade (plan 17, round 3, step 17) ──

    /// <summary>A second Flash cancelled the fade it met and kept its level, so a replacement
    /// that came while the first was fading in or out stayed half drawn for its whole hold, then
    /// faded out from there. It goes on from that level to whole (no blink), holds there for its
    /// own time, and fades out like any toast — on the toast on screen, not only the level.</summary>
    [Theory]
    [InlineData(false)]   // while the first fades in
    [InlineData(true)]    // while the first fades out
    public void ASecondFlash_MidFade_IsWholeForItsHold_ThenFadesOut(bool whileFadingOut)
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("First");
        session.PumpFrame();
        if (whileFadingOut)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(200));
            Assert.Equal(1f, page.Toasts.Opacity);
            session.PumpFrame(TimeSpan.FromMilliseconds(1400));
            session.PumpFrame(TimeSpan.FromMilliseconds(200));    // the hold ran out, the fade began
            session.PumpFrame(TimeSpan.FromMilliseconds(100));    // mid-fade
        }
        else session.PumpFrame();                                 // mid-fade in
        float level = page.Toasts.Opacity;
        Assert.InRange(level, 0.05f, 0.95f);

        page.Toasts.Flash("Second");
        session.PumpFrame();
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Alert, "First"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Alert, "Second"));
        Assert.True(page.Shown()!.Opacity >= level, $"dipped from {level} to {page.Shown()!.Opacity}");

        session.PumpFrame(TimeSpan.FromMilliseconds(200));
        Assert.Equal(1f, page.Toasts.Opacity);
        Assert.Equal(1f, page.Shown()!.Opacity);
        session.PumpFrame(TimeSpan.FromMilliseconds(1300));   // ≈1.5 s into its 1.7 s hold
        Assert.True(page.Toasts.IsShowing);
        Assert.Equal(1f, page.Shown()!.Opacity);

        session.PumpFrame(TimeSpan.FromMilliseconds(300));    // its hold ran out, the fade began
        session.PumpFrame(TimeSpan.FromMilliseconds(90));     // mid-fade
        Assert.True(page.Toasts.IsShowing);
        Assert.InRange(page.Shown()!.Opacity, 0.01f, 0.99f);
        session.PumpFrame(TimeSpan.FromMilliseconds(300));    // gone
        session.PumpFrame();
        Assert.False(page.Toasts.IsShowing);
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Alert, "Second"));
    }

    /// <summary>The same in the real loop, frame by frame: from the level the second Flash met
    /// in the first one's fade out, the toast on screen rises to whole without a dip, is drawn
    /// whole until its hold ends, then falls to nothing; the owner rebuilds only when it changes
    /// and when it goes.</summary>
    [Fact]
    public void ASecondFlash_WhileTheFirstFadesOut_RisesToWhole_ThenFadesOut_FrameByFrame()
    {
        var (session, page) = Mount();
        using var _ = session;
        page.Toasts.Flash("First");
        session.RunLoop(() => page.Toasts.Opacity == 1f, limit: TimeSpan.FromSeconds(1));
        session.RunLoop(() => page.Toasts.Opacity < 0.7f, limit: TimeSpan.FromSeconds(3));
        float level = page.Toasts.Opacity;
        Assert.InRange(level, 0.05f, 0.7f);
        int from = page.Drawn.Count, changes = page.Changes;

        page.Toasts.Flash("Second");
        session.RunLoop(() => !page.Toasts.IsShowing, limit: TimeSpan.FromSeconds(5));

        var drawn = page.Drawn.Skip(from).ToList();
        string all = $"from {level}: {string.Join(" ", drawn)}";
        int top = drawn.IndexOf(1f);
        Assert.True(top >= 1, all);
        Assert.True(drawn[0] >= level, all);
        for (int i = 1; i <= top; i++)
            Assert.True(drawn[i] > drawn[i - 1], $"rising, frame {i}: {all}");
        int falling = drawn.FindIndex(top, o => o < 1f);
        Assert.True(drawn.Count - falling >= 8, $"fading out: {all}");
        for (int i = falling + 1; i < drawn.Count; i++)
            Assert.True(drawn[i] < drawn[i - 1], $"fading out, frame {i}: {all}");
        Assert.True(drawn[^1] < 0.01f, all);
        Assert.Equal(changes + 2, page.Changes);
    }

    // ── The focus under it (WCAG 2.4.11) ──

    /// <summary>A page with a small button in the middle of its bottom edge, where a toast lies, one at the
    /// top, and a text area that fills the rest.</summary>
    private sealed class BottomBar : Component
    {
        public readonly ToastHost Toasts;
        public readonly Ref<ButtonElement> Top = new(), Bottom = new();
        public readonly Ref<TextAreaElement> Text = new();
        public BottomBar() => Toasts = new ToastHost(MarkDirty);
        public void Rebuild() => MarkDirty();
        public override Element Build()
        {
            var root = Flex.Column().Children(
                Core.Builders.Button.New("Top").WithRef(Top),
                TextArea.New().FlexGrow(1).WithRef(Text),
                Flex.Row().JustifyContent(JustifyContent.Center).Padding(20).Children(Core.Builders.Button.New("Go").WithRef(Bottom)));
            if (Toasts.Build() is { } strip) root.AddChild(strip);
            return root;
        }
    }

    private static (HeadlessSession, BottomBar) Bar(int width = 600, int height = 400)
    {
        var session = HeadlessSession.Create(width: width, height: height);
        var page = new BottomBar();
        session.Window.SetRoot(page.Mount());
        session.PumpFrames(2);
        return (session, page);
    }

    private static List<ToastElement> Pills(HeadlessSession session) =>
        LayoutProbe.Descendants<ToastElement>(session.Window.Window.Root!).ToList();

    [Fact]
    public void AToast_MovesUpFromTheControlThatHasTheFocus_AndBackDownAfterIt()
    {
        var (session, page) = Bar();
        using var _ = session;
        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => { }));
        session.PumpFrames(20);
        var home = Pills(session).Single().WindowBorderBox;
        var go = page.Bottom.Current!.WindowBorderBox;
        Assert.True(home.Contains(new Point(go.X + go.Width / 2, go.Y + go.Height / 2)), $"{home} over {go}");

        page.Bottom.Current!.Focus();
        session.PumpFrames(3);
        var raised = Pills(session).Single().WindowBorderBox;
        Assert.True(raised.Bottom <= page.Bottom.Current!.WindowBorderBox.Y, $"{raised} over {go}");
        Assert.Equal((home.X, home.Width), (raised.X, raised.Width));

        page.Rebuild();
        session.PumpFrames(3);
        Assert.Equal(raised, Pills(session).Single().WindowBorderBox);

        page.Top.Current!.Focus();
        session.PumpFrames(3);
        Assert.Equal(home, Pills(session).Single().WindowBorderBox);
    }

    /// <summary>The next Tab after the covered button goes into the toast, which stays where it is seen.</summary>
    [Fact]
    public void ARaisedToast_StaysWhileTheFocusIsInIt()
    {
        var (session, page) = Bar();
        using var _ = session;
        page.Bottom.Current!.Focus();
        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => { }));
        session.PumpFrames(20);
        var raised = Pills(session).Single().WindowBorderBox;
        Assert.True(raised.Bottom <= page.Bottom.Current!.WindowBorderBox.Y);

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(3);
        Assert.False(page.Bottom.Current!.IsFocused);
        Assert.Equal(raised, Pills(session).Single().WindowBorderBox);
    }

    /// <summary>A notice above a question: both go up, whichever of them lay over the control.</summary>
    [Fact]
    public void TwoToasts_MoveUpTogether()
    {
        var (session, page) = Bar();
        using var _ = session;
        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => { }));
        page.Toasts.Flash("Copied", seconds: 60);
        page.Bottom.Current!.Focus();
        session.PumpFrames(20);
        var pills = Pills(session);
        Assert.Equal(2, pills.Count);
        Assert.All(pills, p => Assert.True(p.WindowBorderBox.Bottom <= page.Bottom.Current!.WindowBorderBox.Y));
    }

    /// <summary>A large control shows where the focus is beside the toast, which stays in its place.</summary>
    [Fact]
    public void AToastOverPartOfALargeControl_StaysWhereItIs()
    {
        var (session, page) = Bar();
        using var _ = session;
        page.Toasts.Flash("Pushed main", action: ("Create merge request", () => { }));
        session.PumpFrames(20);
        var home = Pills(session).Single().WindowBorderBox;
        page.Text.Current!.Focus();
        session.PumpFrames(3);
        Assert.Equal(home, Pills(session).Single().WindowBorderBox);
    }

    private static string Told(TreeDiff diff) => string.Join(" ",
        diff.Added.Select(a => $"+{a.Node.Role}:{a.Node.Name}")
            .Concat(diff.Removed.Select(r => $"-{r.Node.Role}:{r.Node.Name}"))
            .Concat(diff.PropertyChanged.Select(p => $"~{p.Node.Role}:{p.Node.Name}.{p.PropertyName}"))
            .Concat(diff.Reordered.Select(n => $"^{n.Role}:{n.Name}")));
}
