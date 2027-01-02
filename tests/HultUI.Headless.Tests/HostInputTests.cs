using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Testing;
using Xunit;
using Input = HultUI.Core.Events.InputEvent;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// <see cref="Window.HasUiAt"/> and <see cref="Window.SendInput"/>: what a game that shows HultUI over its
/// own picture asks before it uses a click or a key itself (docs/design/HOST-INPUT.md). The window is 400
/// by 300 and see-through; "the game" below is what is behind it.
/// </summary>
public class HostInputTests
{
    private static readonly Point Game = new(390, 290);
    private static readonly Dimension Full = Dimension.Percent(100);

    private static HeadlessSession Open(params Element[] children)
    {
        var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(Box.New().Width(Full).Height(Full).AlignItems(AlignItems.FlexStart).Children(children));
        session.PumpFrame();
        session.PumpFrame();
        return session;
    }

    private static BoxElement Panel(float width = 100, float height = 100) =>
        Box.New().Width(width).Height(height).FlexShrink(0).Background(Color.Black);

    private static readonly ContextMenuItem[] Menu = [new() { Label = "Drop" }];

    private static BoxElement Focusable(BoxElement box)
    {
        box.IsFocusable = true;
        return box;
    }

    private static BoxElement Heard<TEvent>(BoxElement box) where TEvent : ElementEvent
    {
        box.On<TEvent>(_ => { });
        return box;
    }

    private static Window Of(HeadlessSession session) => session.Window.Window;

    private static Point Middle(Element element)
    {
        var box = element.WindowBorderBox;
        return new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    private static Input Press(Point at, int button = 0) => new Input.MouseButtonInput(at.X, at.Y, button, IsDown: true, KeyModifiers.None);
    private static Input Release(Point at, int button = 0) => new Input.MouseButtonInput(at.X, at.Y, button, IsDown: false, KeyModifiers.None);
    private static Input Move(Point at) => new Input.MouseMoveInput(at.X, at.Y, 1, 1, KeyModifiers.None);
    private static Input Wheel(Point at) => new Input.MouseWheelInput(at.X, at.Y, 0, -1, KeyModifiers.None);
    private static Input Finger(int id, TouchPhase phase, Point at) => new Input.TouchInput(id, phase, at.X, at.Y, KeyModifiers.None);
    private static Input Pen(PenPhase phase, Point at) => new Input.PenInput(1, phase, at.X, at.Y,
        phase is PenPhase.Down ? new PenState { IsInContact = true, Pressure = 0.5f } : PenState.Hovering, KeyModifiers.None);
    private static Input Down(KeyCode key, KeyModifiers modifiers = KeyModifiers.None, bool repeat = false, string? text = null) =>
        new Input.KeyInput(key, modifiers, IsDown: true, IsRepeat: repeat, Text: text);
    private static Input Up(KeyCode key) => new Input.KeyInput(key, KeyModifiers.None, IsDown: false, IsRepeat: false);
    private static Input Typed(string text) => new Input.TextInputInput(text);

    private static bool Click(Window window, Point at) => window.SendInput(Press(at)) & window.SendInput(Release(at));

    // ──── HasUiAt: what is there ────

    [Fact]
    public void ARootThatFillsTheWindow_IsNotUi_AndWhatIsOnItIs()
    {
        var button = Button.New("Resume").OnClick(_ => { });
        using var session = Open(button);

        Assert.True(Of(session).HasUiAt(Middle(button)));
        Assert.False(Of(session).HasUiAt(Game));
    }

    public static TheoryData<string, bool> Kinds => new()
    {
        { "box", false }, { "background", true }, { "faint background", true }, { "clear gradient", false }, { "gradient", true },
        { "border", false }, { "shadow", false }, { "label", false }, { "selectable label", true }, { "label with tooltip", true },
        { "canvas", true }, { "progress bar", true }, { "picture", true }, { "no picture yet", false }, { "click handler", true }, { "move handler", true },
        { "key handler", false }, { "focusable", false }, { "tooltip", true }, { "context menu", true }, { "draggable", true },
        { "scrolls", true }, { "does not scroll", false }, { "ghost button", false }, { "ghost button with click", true },
        { "disabled button", true },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void WhatCountsAsUi(string kind, bool ui)
    {
        static BoxElement Plain() => Box.New().Width(80).Height(40);
        Element element = kind switch
        {
            "box" => Plain(),
            "background" => Plain().Background(Color.Black),
            "faint background" => Plain().Background(new Color(0, 0, 0, 1)),
            "clear gradient" => Plain().Background(Gradient.Linear(0, new GradientStop(0, Color.Transparent), new GradientStop(1, Color.Transparent))),
            "gradient" => Plain().Background(Gradient.Linear(0, new GradientStop(0, Color.Transparent), new GradientStop(1, Color.Black))),
            "border" => Plain().Border(new Thickness(2), Color.Black),
            "shadow" => Plain().BoxShadow(0, 2, 8, Color.Black),
            "label" => TextB.New("Score 100"),
            "selectable label" => TextB.New("Score 100").Selectable(),
            "label with tooltip" => TextB.New("Score 100").Tooltip("This round"),
            "canvas" => Canvas.New(_ => { }).Width(80).Height(40),
            "progress bar" => ProgressBar.New(0.5).Width(80),
            "picture" => Image.New(new Picture()).Width(80).Height(40),
            "no picture yet" => Image.New().Width(80).Height(40),
            "click handler" => Plain().OnClick(_ => { }),
            "move handler" => Heard<PointerMoveEvent>(Plain()),
            "key handler" => Plain().OnKeyDown(_ => { }),
            "focusable" => Focusable(Plain()),
            "tooltip" => Plain().Tooltip("Map"),
            "context menu" => Plain().ContextMenu(Menu),
            "draggable" => Plain().Draggable(),
            "scrolls" => ScrollView.New().Width(80).Height(40).Children(Box.New().Width(10).Height(400).FlexShrink(0)),
            "does not scroll" => ScrollView.New().Width(80).Height(40).Children(Box.New().Width(10).Height(10)),
            "ghost button" => Button.New("Quit", ButtonVariant.Ghost),
            "ghost button with click" => Button.New("Quit", ButtonVariant.Ghost).OnClick(_ => { }),
            "disabled button" => Button.New("Quit").Enabled(false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        using var session = Open(element);

        Assert.True(Middle(element) is { X: > 0, Y: > 0 });
        Assert.Equal(ui, Of(session).HasUiAt(Middle(element)));
        Assert.False(Of(session).HasUiAt(Game));
    }

    private sealed class Picture : IImageSource
    {
        public Size IntrinsicSize => new(80, 40);
        public bool IsLoaded => true;
        public string? AlternateText => null;
    }

    [Fact]
    public void ALabelInAColumn_DoesNotTakeTheWholeStrip()
    {
        var label = TextB.New("Score 100");
        using var session = Open(Flex.Column().Width(Full).Children(label));

        Assert.Equal(400, label.WindowBorderBox.Width);   // the box a rule that counted text would take
        Assert.False(Of(session).HasUiAt(new Point(5, 5)));
        Assert.False(Of(session).HasUiAt(new Point(390, 5)));
    }

    [Fact]
    public void TextOnAPanel_IsUi_AsThePanelIs()
    {
        var label = TextB.New("Score 100");
        using var session = Open(Panel().Children(label));
        Assert.True(Of(session).HasUiAt(Middle(label)));
    }

    /// <summary>A layer over everything that only places a toast hides nothing: the panel under it is seen, so a
    /// press on it is not the game's, though the layer is what the press goes to.</summary>
    [Fact]
    public void ALayoutBoxOverAPanel_IsLookedThrough()
    {
        var layer = Box.New().Width(200).Height(200);
        layer.Position.Type = PositionType.Absolute;
        layer.Position.Left = layer.Position.Top = 0;
        using var session = Open(Panel(), layer);

        Assert.Same(layer, Of(session).ElementAt(new Point(50, 50)));
        Assert.True(Of(session).HasUiAt(new Point(50, 50)));
        Assert.False(Of(session).HasUiAt(Game));
    }

    [Fact]
    public void OpacityZero_HidesAPanel_ItsOwnOrItsParents_ButNotAHandler()
    {
        var panel = Panel();
        var parent = Box.New().Children(panel);
        using var session = Open(parent);

        panel.Opacity = 0;
        Assert.False(Of(session).HasUiAt(new Point(50, 50)));
        panel.Opacity = 1;
        parent.Opacity = 0;
        Assert.False(Of(session).HasUiAt(new Point(50, 50)));
        // A press there goes to it, seen or not.
        panel.OnClick(_ => { });
        Assert.True(Of(session).HasUiAt(new Point(50, 50)));
    }

    [Fact]
    public void IsHitTestVisibleOff_LeavesAnElementOut_AndNotItsChildren()
    {
        var button = Button.New("Resume");
        var canvas = Canvas.New(_ => { }).Width(Full).Height(Full).Children(button);
        canvas.IsHitTestVisible = false;
        using var session = Open(canvas);

        Assert.False(Of(session).HasUiAt(Game));
        Assert.True(Of(session).HasUiAt(Middle(button)));
    }

    /// <summary>The view is left out of it, as one that scrolls is UI in all of its box.</summary>
    [Fact]
    public void ScrolledStuckAndTurned_UiIsWhereItIsDrawn()
    {
        var row = Panel(80, 40);
        var header = Panel(80, 10).Sticky(top: 0);
        var view = ScrollView.New().Width(100).Height(100).Children(
            header, Box.New().Height(290).FlexShrink(0), row, Box.New().Height(300).FlexShrink(0));
        view.IsHitTestVisible = false;
        var turned = Panel(100, 20).Transform(Transform2D.Rotate(90));
        using var session = Open(Box.New().Height(150).Children(view), turned);
        var window = Of(session);

        Assert.False(window.HasUiAt(new Point(40, 30)));
        view.ScrollOffsetY = 280;
        session.PumpFrame();
        Assert.True(window.HasUiAt(new Point(40, 30)));    // the row, at 300, now at 20 to 60
        Assert.False(window.HasUiAt(new Point(40, 80)));
        Assert.True(window.HasUiAt(new Point(40, 5)));     // the header, at 0 still
        Assert.False(window.HasUiAt(new Point(40, 15)));

        // A bar 100 by 20 at (0, 150), turned about its middle (50, 160), stands from 110 to 210.
        Assert.True(window.HasUiAt(new Point(50, 205)));
        Assert.False(window.HasUiAt(new Point(5, 160)));
    }

    [Fact]
    public void APanelCutOffByItsParent_IsUiOnlyWhereItShows()
    {
        var parent = Box.New().Width(50).Height(50).Overflow(Overflow.Hidden).Children(Panel());
        using var session = Open(parent);

        Assert.True(Of(session).HasUiAt(new Point(40, 40)));
        Assert.False(Of(session).HasUiAt(new Point(80, 80)));
    }

    [Fact]
    public void ASmallTarget_IsUiInItsLargerArea()
    {
        var box = Checkbox.New();
        using var session = Open(Box.New().Padding(new Thickness(40)).Children(box));
        var at = box.WindowBorderBox;
        Assert.True(at.Height < 24, "the check box is no small target any more");

        Assert.True(Of(session).HasUiAt(new Point(at.X + at.Width / 2, at.Y - 1)));
        Assert.False(Of(session).HasUiAt(new Point(at.X + at.Width / 2, at.Y - 20)));
    }

    [Fact]
    public void BeforeTheFirstFrame_AndOutsideTheWindow_NothingIsUi()
    {
        using var session = HeadlessSession.Create(400, 300);
        Assert.False(Of(session).HasUiAt(new Point(5, 5)));
        session.Window.SetRoot(Panel(400, 300));
        Assert.False(Of(session).HasUiAt(new Point(5, 5)));
        session.PumpFrame();
        Assert.True(Of(session).HasUiAt(new Point(5, 5)));

        foreach (var outside in new Point[] { new(-1, 5), new(5, -1), new(400, 5), new(5, 300) })
            Assert.False(Of(session).HasUiAt(outside));
    }

    [Fact]
    public void Asking_DrawsNothing_AndAllocatesNothing()
    {
        var column = Flex.Column();
        for (int i = 0; i < 50; i++) column.AddChild(Box.New().Children(Button.New($"{i}"), TextB.New("x")));
        using var session = Open(column);
        var window = Of(session);

        Assert.Equal(0, Allocations.PerCall(200, () => { window.HasUiAt(new Point(5, 5)); window.HasUiAt(Game); }));
        Assert.False(session.PumpFrame());
    }

    // ──── HasUiAt: what is open ────

    [Fact]
    public void AnOpenList_TakesEveryPoint_AndThePressThatClosesItIsUsed()
    {
        var dropdown = Dropdown.New(["Low", "Medium", "High"], 0);
        using var session = Open(dropdown);
        var window = Of(session);
        Click(window, Middle(dropdown));
        session.PumpFrame();

        Assert.True(window.HasUiAt(Game));
        Assert.True(window.SendInput(Press(Game)));
        Assert.True(window.SendInput(Release(Game)));
        session.PumpFrame();
        Assert.False(window.HasUiAt(Game));
        Assert.False(Click(window, Game));
    }

    [Fact]
    public void AModalOverlay_TakesEveryPointAndKey_WithNothingRoundIt()
    {
        using var session = Open(TextB.New("x"));
        var window = Of(session);
        window.SendInput(Down(KeyCode.W));
        var handle = window.ShowOverlay(Panel(50, 50), 10, 10, dismissOnOutsideClick: false, modal: true);
        session.PumpFrame();

        Assert.True(window.HasUiAt(Game));
        Assert.True(window.SendInput(Down(KeyCode.F5)));
        Assert.True(window.SendInput(Typed("w")));
        // Held since before it opened: the game waits for the release.
        Assert.False(window.SendInput(Up(KeyCode.W)));

        window.CloseOverlay(handle);
        session.PumpFrame();
        Assert.False(window.HasUiAt(Game));
        Assert.False(window.SendInput(Down(KeyCode.F5)));
    }

    [Fact]
    public void AnOverlayThatIsNoPopup_IsUiWhereItIs()
    {
        using var session = Open(Panel());
        var window = Of(session);
        window.ShowOverlay(Panel(50, 50), 200, 200, dismissOnOutsideClick: false);
        window.ShowOverlay(Panel(50, 50), 300, 200, dismissOnOutsideClick: false, hitTestable: false);
        // One that only lays out, over the whole window.
        window.ShowOverlay(Box.New().Width(400).Height(300), 0, 0, dismissOnOutsideClick: false);
        session.PumpFrame();

        Assert.True(window.HasUiAt(new Point(225, 225)));
        Assert.False(window.HasUiAt(new Point(325, 225)));
        Assert.False(window.HasUiAt(Game));
        Assert.True(window.HasUiAt(new Point(50, 50)));
    }

    [Fact]
    public void AnElementThatHoldsThePointerPastItsRelease_TakesEveryPoint()
    {
        bool holding = true;
        var edge = Panel(40, 40);
        edge.On<PointerUpEvent>(e => e.HoldPointer(edge, () => holding));
        using var session = Open(edge);
        Click(Of(session), new Point(5, 5));

        Assert.True(Of(session).HasUiAt(Game));
        holding = false;
        Assert.False(Of(session).HasUiAt(Game));
    }

    // ──── SendInput: the pointer ────

    [Fact]
    public void ThePointer_IsUsedWhereThereIsUi()
    {
        int clicks = 0;
        var button = Button.New("Resume").OnClick(_ => clicks++);
        using var session = Open(button);
        var (window, on) = (Of(session), Middle(button));

        foreach (var input in new[] { Move(on), Wheel(on), Press(on), Release(on) })
            Assert.True(window.SendInput(input), $"{input}");
        Assert.Equal(1, clicks);
        foreach (var input in new[] { Move(Game), Wheel(Game), Press(Game), Release(Game) })
            Assert.False(window.SendInput(input), $"{input}");
        Assert.False(window.SendInput(new Input.PointerLeftWindowInput()));
    }

    [Fact]
    public void AReleaseAndTheMovesBeforeIt_GoWithTheirPress()
    {
        int clicks = 0;
        var button = Button.New("Resume").OnClick(_ => clicks++);
        using var session = Open(button);
        var (window, on) = (Of(session), Middle(button));

        Assert.True(window.SendInput(Press(on)));
        Assert.True(window.SendInput(Move(Game)));
        Assert.True(window.SendInput(Press(Game, button: 2)));    // another button meanwhile
        Assert.True(window.SendInput(Release(Game, button: 2)));
        Assert.True(window.SendInput(Release(Game)));
        Assert.False(window.SendInput(Move(Game)));

        Assert.False(window.SendInput(Press(Game)));
        Assert.False(window.SendInput(Release(on)));
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void APen_IsUsedAsTheMouseIs()
    {
        int clicks = 0;
        var button = Button.New("Resume").OnClick(_ => clicks++);
        using var session = Open(button);
        var (window, on) = (Of(session), Middle(button));

        foreach (var phase in new[] { PenPhase.Move, PenPhase.Down, PenPhase.Up })
            Assert.True(window.SendInput(Pen(phase, on)), $"{phase}");
        Assert.Equal(1, clicks);
        foreach (var phase in new[] { PenPhase.Leave, PenPhase.Move, PenPhase.Down, PenPhase.Up })
            Assert.False(window.SendInput(Pen(phase, Game)), $"{phase}");

        // What it does until it lifts goes with its press.
        Assert.True(window.SendInput(Pen(PenPhase.Down, on)));
        Assert.True(window.SendInput(Pen(PenPhase.Move, Game)));
        Assert.True(window.SendInput(Pen(PenPhase.Up, Game)));
        Assert.False(window.SendInput(Pen(PenPhase.Move, Game)));
        Assert.False(window.SendInput(Pen(PenPhase.Down, Game)));
        Assert.False(window.SendInput(Pen(PenPhase.Move, on)));
        Assert.False(window.SendInput(Pen(PenPhase.Up, on)));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void ALostRelease_DoesNotLeaveTheUiHoldingThePointer()
    {
        var button = Button.New("Resume");
        using var session = Open(button);
        var window = Of(session);
        window.SendInput(Press(Middle(button)));
        window.SendInput(Finger(1, TouchPhase.Down, Middle(button)));
        window.SendInput(Down(KeyCode.Space));
        Assert.True(window.SendInput(Move(Game)));

        session.Window.Deactivate();
        session.PumpFrame();
        Assert.False(window.SendInput(Move(Game)));
        Assert.False(window.SendInput(Finger(1, TouchPhase.Move, Game)));
    }

    [Fact]
    public void AListAtItsEnd_KeepsTheWheel()
    {
        var view = ScrollView.New().Width(100).Height(100).Children(Box.New().Width(10).Height(400).FlexShrink(0));
        using var session = Open(view);
        view.ScrollOffsetY = 300;
        session.PumpFrame();

        Assert.True(Of(session).SendInput(Wheel(new Point(50, 50))));
        Assert.Equal(300, view.ScrollOffsetY);
    }

    [Fact]
    public void AFingerOnTheGame_DoesNotKeepAnotherFromAButton()
    {
        int clicks = 0;
        var button = Button.New("Fire").OnClick(_ => clicks++);
        using var session = Open(button);
        var (window, on) = (Of(session), Middle(button));

        Assert.False(window.SendInput(Finger(1, TouchPhase.Down, Game)));   // the thumb on the game's stick
        Assert.False(window.SendInput(Finger(1, TouchPhase.Move, on)));
        Assert.True(window.SendInput(Finger(2, TouchPhase.Down, on)));
        Assert.True(window.SendInput(Finger(2, TouchPhase.Up, on)));
        Assert.False(window.SendInput(Finger(1, TouchPhase.Up, Game)));
        Assert.Equal(1, clicks);

        // A finger that went down on UI is its own wherever it goes.
        Assert.True(window.SendInput(Finger(3, TouchPhase.Down, on)));
        Assert.True(window.SendInput(Finger(3, TouchPhase.Move, Game)));
        Assert.True(window.SendInput(Finger(3, TouchPhase.Cancel, Game)));
        Assert.False(window.SendInput(Finger(3, TouchPhase.Up, Game)));
    }

    [Fact]
    public void ADrop_IsUsedWhereATargetTakesIt()
    {
        var target = Panel();
        target.On<DragOverEvent>(e => e.Accepted = true);
        using var session = Open(target);
        var window = Of(session);

        Assert.False(window.SendInput(new Input.DropBeginInput()));
        Assert.False(window.SendInput(new Input.DropFileInput("map.png")));
        Assert.False(window.SendInput(new Input.DropPositionInput(Game.X, Game.Y)));
        Assert.True(window.SendInput(new Input.DropPositionInput(50, 50)));
        var feedback = new DropFeedback();
        Assert.True(window.SendInput(new Input.DropCompleteInput(Feedback: feedback)));
        Assert.True(feedback.Accepted);
    }

    // ──── SendInput: the keyboard ────

    [Fact]
    public void Escape_IsUsedByAnOpenList_AndThenTheGames()
    {
        var dropdown = Dropdown.New(["Low", "High"], 0);
        using var session = Open(dropdown);
        var window = Of(session);
        Click(window, Middle(dropdown));
        session.PumpFrame();

        Assert.True(window.SendInput(Down(KeyCode.Escape)));
        Assert.True(window.SendInput(Up(KeyCode.Escape)));
        session.PumpFrame();
        Assert.False(window.SendInput(Down(KeyCode.Escape)));
        Assert.False(window.SendInput(Up(KeyCode.Escape)));
    }

    [Fact]
    public void Escape_ClosesADialogOrAMenu_AndIsUsed()
    {
        using var session = Open(Panel().ContextMenu(Menu));
        var window = Of(session);
        _ = Dialog.Show<bool>(window.Root!.OverlayHost!, _ => Panel());
        session.PumpFrame();
        Assert.True(window.HasUiAt(Game));                 // the dialog's scrim is there
        Assert.True(window.SendInput(Down(KeyCode.W)));
        Assert.True(window.SendInput(Down(KeyCode.Escape)));
        session.PumpFrame(TimeSpan.FromSeconds(1));
        Assert.False(window.HasUiAt(Game));
        Assert.False(window.SendInput(Down(KeyCode.Escape)));

        window.SendInput(Press(new Point(50, 50), button: 2));
        window.SendInput(Release(new Point(50, 50), button: 2));
        session.PumpFrame();
        Assert.True(window.HasUiAt(Game));
        Assert.True(window.SendInput(Down(KeyCode.F7)));   // the menu has no use for it
        Assert.True(window.SendInput(Down(KeyCode.Escape)));
        session.PumpFrame(TimeSpan.FromSeconds(1));
        Assert.False(window.SendInput(Down(KeyCode.Escape)));
    }

    [Fact]
    public void WithNothingFocused_AKeyIsTheGames()
    {
        using var session = Open(Panel());
        Assert.False(Of(session).SendInput(Down(KeyCode.W, text: "w")));
        Assert.False(Of(session).SendInput(Typed("w")));
        Assert.False(Of(session).SendInput(Up(KeyCode.W)));
    }

    [Fact]
    public void AHandler_SaysThatAKeyWasUsed()
    {
        using var session = Open(Button.New("Resume"));
        var window = Of(session);
        int heard = 0;
        window.Root!.On<KeyDownEvent>(e =>
        {
            heard++;
            if (e.Key == KeyCode.H) e.Handled = true;
            if (e.Key == KeyCode.S) e.StopPropagation = true;
            if (e.Key == KeyCode.T) e.SuppressText();
        });
        window.PreviewKeyDown += e => { if (e.Key == KeyCode.P) e.StopPropagation = true; };

        Assert.False(window.SendInput(Down(KeyCode.N)));   // acted on, perhaps, but nothing said so
        Assert.True(window.SendInput(Down(KeyCode.H)));
        Assert.True(window.SendInput(Down(KeyCode.S)));
        Assert.True(window.SendInput(Down(KeyCode.T)));
        Assert.Equal(4, heard);
        Assert.True(window.SendInput(Down(KeyCode.P, text: "p")));
        Assert.True(window.SendInput(Typed("p")));         // the stopped key's, dropped with it
        Assert.Equal(4, heard);
    }

    [Fact]
    public void AHandlerThatOnlyMovesTheFocus_OrOpensSomething_HasUsedTheKey()
    {
        var button = Button.New("Resume");
        using var session = Open(button);
        var window = Of(session);
        window.Root!.On<KeyDownEvent>(e =>
        {
            if (e.Key == KeyCode.F) button.Focus();
            if (e.Key == KeyCode.O) window.ShowOverlay(Panel(20, 20), 0, 0, dismissOnOutsideClick: false);
        });

        Assert.True(window.SendInput(Down(KeyCode.F)));
        Assert.False(window.SendInput(Down(KeyCode.F)));   // there already
        Assert.True(window.SendInput(Down(KeyCode.O)));
    }

    [Fact]
    public void WhileTyping_TheGameGetsOnlyWhatNoFieldHasAUseFor()
    {
        var field = TextInput.New("").Width(100);
        using var session = Open(field);
        var window = Of(session);
        Click(window, Middle(field));

        foreach (var key in new[] { KeyCode.W, KeyCode.Space, KeyCode.Digit1, KeyCode.Numpad5, KeyCode.ShiftLeft, KeyCode.Left,
                     KeyCode.Right, KeyCode.Up, KeyCode.Down, KeyCode.Home, KeyCode.Delete, KeyCode.Backspace })
            Assert.True(window.SendInput(Down(key)), $"{key}");
        Assert.True(window.SendInput(Down(KeyCode.W, KeyModifiers.Shift, text: "W")));
        Assert.True(window.SendInput(Typed("W")));
        Assert.Equal("W", field.Text);
        Assert.True(window.SendInput(Down(KeyCode.A, KeyModifiers.Ctrl)));   // selects all
        // AltGr, as a host reports it that knows only Ctrl and Alt.
        Assert.True(window.SendInput(Down(KeyCode.Digit2, KeyModifiers.Ctrl | KeyModifiers.Alt, text: "@")));

        foreach (var key in new[] { KeyCode.Escape, KeyCode.Enter, KeyCode.NumpadEnter, KeyCode.Back, KeyCode.F5, KeyCode.F13,
                     KeyCode.PrintScreen, KeyCode.MediaPlayPause })
            Assert.False(window.SendInput(Down(key)), $"{key}");
        Assert.False(window.SendInput(Down(KeyCode.S, KeyModifiers.Ctrl)));
        Assert.False(window.SendInput(Down(KeyCode.S, KeyModifiers.Alt)));

        window.SendInput(new Input.TextEditingInput("に", 0, 1));
        Assert.True(window.SendInput(Down(KeyCode.Enter)));                  // the input method's
        Assert.True(window.SendInput(Down(KeyCode.Escape)));
    }

    [Fact]
    public void AFieldThatTakesNoTyping_LeavesLettersToTheGame()
    {
        var field = TextInput.New("seed 1234").Width(100);
        field.ReadOnly = true;
        using var session = Open(field);
        Of(session).SetFocus(field);
        Assert.False(Of(session).SendInput(Down(KeyCode.W)));
        Assert.False(Of(session).SendInput(Typed("w")));

        field.ReadOnly = false;
        Assert.True(Of(session).SendInput(Down(KeyCode.W)));
        field.IsEnabled = false;
        Assert.False(Of(session).SendInput(Down(KeyCode.W)));
    }

    /// <summary>The player walks with W held and opens the chat: the game saw the key go down, so it has to see
    /// it come up, or the character walks on.</summary>
    [Fact]
    public void AKeysRelease_GoesWithItsFirstPress()
    {
        var field = TextInput.New("");
        using var session = Open(field);
        var window = Of(session);

        Assert.False(window.SendInput(Down(KeyCode.W)));
        window.SetFocus(field);
        Assert.True(window.SendInput(Down(KeyCode.W, repeat: true)));
        Assert.False(window.SendInput(Up(KeyCode.W)));

        Assert.True(window.SendInput(Down(KeyCode.W)));
        window.ClearFocus();
        Assert.True(window.SendInput(Up(KeyCode.W)));
        Assert.False(window.SendInput(Up(KeyCode.W)));
    }

    [Fact]
    public void Tab_LeavesAtTheEnds_AndWrapsInAWindowOfItsOwn()
    {
        var (first, last) = (Button.New("Resume"), Button.New("Quit"));
        using var session = Open(first, last);
        var window = Of(session);

        Assert.True(window.SendInput(Down(KeyCode.Tab)));
        Assert.True(window.SendInput(Down(KeyCode.Tab)));
        Assert.Same(last, window.FocusedElement);
        Assert.False(window.SendInput(Down(KeyCode.Tab)));
        Assert.Same(last, window.FocusedElement);
        Assert.True(window.SendInput(Down(KeyCode.Tab, KeyModifiers.Shift)));
        Assert.False(window.SendInput(Down(KeyCode.Tab, KeyModifiers.Shift)));
        Assert.Same(first, window.FocusedElement);
        Assert.False(window.SendInput(Down(KeyCode.Tab, KeyModifiers.Ctrl)));

        // As the platform delivers it, Tab goes round.
        session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Assert.Same(last, window.FocusedElement);
        session.Window.PressKey(KeyCode.Tab);
        Assert.Same(first, window.FocusedElement);
    }

    /// <summary>A dialog keeps every key, so its last control has to lead to its first.</summary>
    [Fact]
    public void Tab_GoesRoundInADialog()
    {
        var (first, last) = (Button.New("Yes"), Button.New("No"));
        using var session = Open(Button.New("Behind"));
        var window = Of(session);
        window.ShowOverlay(Flex.Column().Children(first, last), 10, 10, dismissOnOutsideClick: false, modal: true);
        session.PumpFrame();
        window.SetFocus(last);

        Assert.True(window.SendInput(Down(KeyCode.Tab)));
        Assert.Same(first, window.FocusedElement);
        Assert.True(window.SendInput(Down(KeyCode.Tab, KeyModifiers.Shift)));
        Assert.Same(last, window.FocusedElement);
    }

    [Fact]
    public void AFingerThePlatformDelivers_IsStillThePointer_WhereverItLands()
    {
        int clicks = 0;
        var button = Button.New("Fire").OnClick(_ => clicks++);
        using var session = Open(button);
        session.Window.TouchDown(1, Game.X, Game.Y);
        session.Window.TouchDown(2, Middle(button).X, Middle(button).Y);
        session.Window.TouchUp(2);
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void ArrowsThatMoveTheFocus_LeaveAtTheEdge()
    {
        var (first, last) = (Button.New("Resume"), Button.New("Quit"));
        using var session = Open(first, last);
        var window = Of(session);
        window.ArrowKeysMoveFocus = true;
        session.PumpFrame();
        Assert.Same(first, window.FocusedElement);

        Assert.True(window.SendInput(Down(KeyCode.Down)));
        Assert.False(window.SendInput(Down(KeyCode.Down)));
        Assert.Same(last, window.FocusedElement);
        Assert.False(window.SendInput(Down(KeyCode.Back)));
    }

    [Fact]
    public void AKeyThatScrollsTheViewRoundTheFocus_IsUsed_UntilItsEnd()
    {
        var button = Button.New("Top");
        using var session = Open(ScrollView.New().Width(200).Height(100).Children(button, Box.New().Width(10).Height(150).FlexShrink(0)));
        var window = Of(session);
        window.SetFocus(button);
        session.PumpFrame();

        Assert.True(window.SendInput(Down(KeyCode.PageDown)));
        window.SendInput(Down(KeyCode.End));
        Assert.False(window.SendInput(Down(KeyCode.PageDown)));
    }

    [Fact]
    public void TheMenuKey_IsUsedWhereThereIsAMenu()
    {
        var panel = Focusable(Panel()).ContextMenu(Menu);
        using var session = Open(panel, Button.New("Quit"));
        var window = Of(session);
        window.SetFocus(panel);
        Assert.True(window.SendInput(Down(KeyCode.Menu)));
        window.SendInput(Down(KeyCode.Escape));
        window.FocusEdge(first: false);
        Assert.False(window.SendInput(Down(KeyCode.Menu)));
    }

    [Fact]
    public void AHandlerThatThrows_HasMarkedNothing()
    {
        using var session = Open(Panel());
        session.Application.UnhandledException += e => e.Handled = true;
        Of(session).Root!.On<KeyDownEvent>(_ => throw new InvalidOperationException("boom"));
        Assert.False(Of(session).SendInput(Down(KeyCode.K)));
        // And the next input is asked as any.
        Assert.False(Of(session).SendInput(Typed("k")));
    }

    [Fact]
    public void WithNoContent_NothingIsUsed()
    {
        using var session = HeadlessSession.Create(400, 300);
        Assert.False(Of(session).SendInput(Press(new Point(5, 5))));
        Assert.False(Of(session).SendInput(Down(KeyCode.W)));
        Assert.Throws<ArgumentNullException>(() => Of(session).SendInput(null!));
    }

    // ──── Every control ────

    private static readonly string[] Items = [.. Enumerable.Range(1, 60).Select(i => $"Item {i}")];

    private static readonly Dictionary<string, Func<Element>> Controls = new()
    {
        ["Button"] = () => Button.New("Press").OnClick(_ => { }),
        ["Checkbox"] = () => Checkbox.New(false, "Check"),
        ["RadioButton"] = () => RadioButton.New("group", false, "Radio"),
        ["ToggleSwitch"] = () => ToggleSwitch.New(false, "Switch"),
        ["Slider"] = () => Slider.New(50),
        ["NumericUpDown"] = () => NumericUpDown.New(50),
        ["TextInput"] = () => TextInput.New("some text"),
        ["TextInput, read only"] = () => { var field = TextInput.New("some text"); field.ReadOnly = true; return field; },
        ["TextArea"] = () => TextArea.New("one\ntwo\nthree\nfour").Height(40),
        ["ComboBox"] = () => { var box = ComboBox.New("It"); box.History = Items; return box; },
        ["Dropdown"] = () => Dropdown.New(Items, 3),
        ["DatePicker"] = () => DatePicker.New(new DateOnly(2026, 5, 5)),
        ["TimePicker"] = () => TimePicker.New(new TimeOnly(10, 10)),
        ["MonthCalendar"] = () => MonthCalendar.New(new DateOnly(2026, 5, 5)),
        ["ColorPicker"] = () => ColorPicker.New(Color.FromHex("#1E90FF")),
        ["ColorPanel"] = () => ColorPanel.New(Color.FromHex("#1E90FF")).AllowAlpha(),
        ["RichTextEditor"] = () => RichTextEditor.New(),
        ["Expander"] = () => Expander.New("More", TextB.New("inside")),
        ["Tabs"] = () => Tabs.New().Tab("One", () => TextB.New("1")).Tab("Two", () => TextB.New("2")),
        ["ScrollView"] = () => ScrollView.New().Width(200).Height(100).Children(Box.New().Width(100).Height(1000).FlexShrink(0)),
        ["VirtualList"] = () => VirtualListElement<string>.New().ItemHeight(20).Items(Items).RenderWith((string s) => (Element)TextB.New(s))
            .KeyboardScroll().Width(200).Height(100),
        ["Label, selectable"] = () => TextB.New("some words").Selectable(),
    };

    public static TheoryData<string> ControlNames => [.. Controls.Keys];

    [Theory]
    [MemberData(nameof(ControlNames))]
    public void EveryKeyAControlActsOn_IsSaidToBeUsed(string name)
    {
        var unmarked = KeyUse.Unmarked(Controls[name], out int used);
        Assert.Empty(unmarked);
        Assert.True(used > 0, "it heard no key at all");
    }

    /// <summary>A control that forgets to mark a key is found: the check above is no check otherwise.</summary>
    [Fact]
    public void AKeyThatIsActedOnAndNotMarked_IsFound()
    {
        var unmarked = KeyUse.Unmarked(() =>
        {
            var box = Focusable(Panel());
            box.On<KeyDownEvent>(e => { if (e.Key == KeyCode.G) box.BackgroundColor = Color.White; });
            return box;
        }, out _);
        Assert.Equal(["G", "Shift+G", "Ctrl+G"], unmarked);
    }

    [Theory]
    [MemberData(nameof(ControlNames))]
    public void AControl_IsUiInAllOfItsBox_AndNotBesideIt(string name)
    {
        var control = Controls[name]();
        using var session = Open(control);
        // A tab control is its tabs, with a gap between two, and a colour panel its parts; a page brings its own background.
        IReadOnlyList<Element> parts = name switch
        {
            "Tabs" => control.Children[0].Children,
            "ColorPanel" => [.. control.Children.Take(3), .. control.Children[3].Children],
            _ => [control],
        };
        Assert.Equal(name switch { "Tabs" => 2, "ColorPanel" => 5, _ => 1 }, parts.Count);
        foreach (var box in parts.Select(part => part.WindowBorderBox))
            for (float y = box.Y + 1; y < box.Bottom; y += 3)
                for (float x = box.X + 1; x < Math.Min(box.Right, 400); x += 3)
                    Assert.True(Of(session).HasUiAt(new Point(x, y)), $"{x}, {y}");
        if (control.WindowBorderBox.Right < 398) Assert.False(Of(session).HasUiAt(new Point(398, 298)));
    }

    /// <summary>Text selected over several labels is copied by the window, with the focus nowhere.</summary>
    [Fact]
    public void CtrlCOverSeveralLabels_IsUsed_WhenItCopies()
    {
        var group = new TextSelectionGroup();
        string[] lines = ["one", "two"];
        group.Bind("lines", 2, i => lines[i]);
        var labels = lines.Select((line, i) => TextB.New(line).Selectable().SelectionGroup(group, i)).ToArray();
        using var session = Open(labels);
        var window = Of(session);
        Assert.False(window.SendInput(Down(KeyCode.C, KeyModifiers.Ctrl)));

        var (from, to) = (labels[0].WindowBorderBox, labels[1].WindowBorderBox);
        Assert.True(window.SendInput(Press(new Point(from.X + 1, from.Y + 5))));
        Assert.True(window.SendInput(Move(new Point(to.Right - 1, to.Y + 5))));
        Assert.True(window.SendInput(Release(new Point(to.Right - 1, to.Y + 5))));
        window.ClearFocus();
        Assert.True(window.SendInput(Down(KeyCode.C, KeyModifiers.Ctrl)));
        Assert.StartsWith("one\n", session.Window.Clipboard.Text!.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void CtrlCOnASelectableLabel_IsUsed_WhenItCopies()
    {
        var label = TextB.New("some words").Selectable();
        using var session = Open(label);
        var window = Of(session);
        window.SetFocus(label);
        Assert.False(window.SendInput(Down(KeyCode.C, KeyModifiers.Ctrl)));

        KeyDownEvent? heard = null;
        window.Root!.On<KeyDownEvent>(e => heard = e);
        Assert.True(window.SendInput(Down(KeyCode.A, KeyModifiers.Ctrl)));
        Assert.True(window.SendInput(Down(KeyCode.C, KeyModifiers.Ctrl)));
        Assert.Equal("some words", session.Window.Clipboard.Text);
        // The app's own handlers are told what they were before.
        Assert.False(heard!.Handled);
    }

    [Fact]
    public void ASeeThroughWindow_PaintsNoBackground()
    {
        using var session = Open(Panel());
        var window = Of(session);
        var theme = session.Application.Theme.Background;
        Assert.Equal((theme.R, theme.G, theme.B, theme.A), Pixel(session, Game));

        // At once, with nothing else changed, and back again.
        window.IsSeeThrough = true;
        Assert.True(session.Application.RunFrame(TimeSpan.Zero));
        Assert.Equal((0, 0, 0, 0), Pixel(session, Game));
        Assert.Equal((0, 0, 0, 255), Pixel(session, new Point(50, 50)));
        window.IsSeeThrough = false;
        Assert.True(session.Application.RunFrame(TimeSpan.Zero));
        Assert.Equal((theme.R, theme.G, theme.B, theme.A), Pixel(session, Game));

        static (byte, byte, byte, byte) Pixel(HeadlessSession session, Point at)
        {
            using var image = session.Window.CapturePixels();
            using var pixels = image.PeekPixels();
            var color = pixels.GetPixelColor((int)at.X, (int)at.Y);
            return (color.Red, color.Green, color.Blue, color.Alpha);
        }
    }
}
