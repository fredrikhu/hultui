using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// Text input for any element (<see cref="Element.AcceptsTextInput"/>): the window arms the
/// platform's text input for the element the keys go to, from what a framework typing element asks
/// for itself, else its own request, else the nearest ancestor's. A stop waits for the end of the
/// pass, so a move away and back within one makes no call. Every case but the last runs with
/// <see cref="HeadlessWindow.RequireArmedTextInput"/>, so text arrives only while input is armed, as
/// on a real window.
/// </summary>
public sealed class TextInputRoutingTests
{
    private static HeadlessSession Session()
    {
        var session = HeadlessSession.Create(400, 300);
        session.Window.RequireArmedTextInput = true;
        return session;
    }

    private static VirtualListElement<string> List()
    {
        var list = VirtualListElement<string>.New().ItemHeight(20)
            .RenderWith(t => Flex.Row().Children(TextB.New(t).FontSize(12f)))
            .Items(["café", "naïve", "über"])
            .FlexGrow(1);
        list.IsFocusable = true;
        return list;
    }

    private static BoxElement Focusable(float size = 40)
    {
        var box = Box.New().Width(Dimension.Px(size)).Height(Dimension.Px(size));
        box.IsFocusable = true;
        return box;
    }

    [Fact]
    public void AListWithNoRequest_IsNotArmed_AndGetsNoText()
    {
        using var session = Session();
        var list = List();
        var root = Flex.Column().FlexGrow(1).Children(list);
        int texts = 0;
        root.On<TextInputEvent>(_ => texts++);
        session.Window.SetRoot(root);
        session.PumpFrame();

        session.Window.Click(list);
        session.Window.PressKey(KeyCode.A, text: "a");

        Assert.False(session.Window.TextInputHost.IsTextInputActive);
        Assert.Equal(0, texts);
    }

    [Fact]
    public void AListThatAcceptsTextInput_IsArmed_AndGetsTypedText()
    {
        using var session = Session();
        string typed = "";
        var list = List().AcceptsTextInput().OnTextInput(e => typed += e.Text);
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list));
        session.PumpFrame();

        session.Window.Click(list);
        session.Window.PressKey(KeyCode.E, text: "é");

        Assert.True(session.Window.TextInputHost.IsTextInputActive);
        Assert.Equal(TextInputKind.Text, session.Window.TextInputHost.Kind);
        Assert.False(session.Window.TextInputHost.Multiline);
        Assert.Equal("é", typed);
    }

    [Fact]
    public void AnArmedList_DoesNotTakeTypedText_SoItsKeysStillMatchChords()
    {
        using var session = Session();
        var list = List().AcceptsTextInput();
        var field = TextInput.New();
        var number = NumericUpDown.New();
        var root = Flex.Column().FlexGrow(1).Children(list, field, number);
        bool? takesText = null, matches = null;
        root.On<KeyDownEvent>(e =>
        {
            takesText = e.TargetTakesText;
            matches = new KeyChord(KeyCode.Space).Matches(e);
        });
        session.Window.SetRoot(root);
        session.PumpFrame();

        session.Window.Click(list);
        session.Window.PressKey(KeyCode.Space, text: " ");
        Assert.False(takesText);
        Assert.True(matches);

        field.Focus();
        session.Window.PressKey(KeyCode.Space, text: " ");
        Assert.True(takesText);
        Assert.False(matches);

        number.Focus();
        session.Window.PressKey(KeyCode.Space, text: " ");
        Assert.True(takesText);
    }

    [Fact]
    public void AnAncestorsRequest_ArmsForAFocusedChild_AndItsTextBubbles()
    {
        using var session = Session();
        var child = Focusable();
        Element? target = null;
        string typed = "";
        var panel = Box.New().AcceptsTextInput().Children(child).OnTextInput(e =>
        {
            typed += e.Text;
            target = e.Target;
        });
        session.Window.SetRoot(Flex.Column().Children(panel));
        session.PumpFrame();

        session.Window.Click(child);
        session.Window.PressKey(KeyCode.X, text: "x");

        Assert.True(session.Window.TextInputHost.IsTextInputActive);
        Assert.Equal("x", typed);
        Assert.Same(child, target);
    }

    [Fact]
    public void APasswordFieldsOwnKind_WinsOverAnyRequest()
    {
        using var session = Session();
        var inPanel = TextInput.New().Password();
        var asking = TextInput.New().Password().AcceptsTextInput();
        session.Window.SetRoot(Flex.Column().Children(Box.New().AcceptsTextInput().Children(inPanel), asking));
        session.PumpFrame();

        session.Window.Click(inPanel);
        Assert.Equal(TextInputKind.Password, session.Window.TextInputHost.Kind);

        session.Window.Click(asking);
        Assert.Equal(TextInputKind.Password, session.Window.TextInputHost.Kind);
    }

    [Fact]
    public void ARequestSetWhileFocused_ArmsAtOnce_AndClearingIt_StopsAtTheEndOfThePass()
    {
        using var session = Session();
        var list = List();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list));
        session.PumpFrame();
        session.Window.Click(list);
        var host = session.Window.TextInputHost;
        int stops = host.StopCount;

        list.AcceptsTextInput = TextInputKind.Text;
        Assert.True(host.IsTextInputActive);

        list.AcceptsTextInput = null;
        Assert.True(host.IsTextInputActive, "the stop waits for the end of the pass");
        session.PumpFrame();
        Assert.False(host.IsTextInputActive);
        Assert.Equal(stops + 1, host.StopCount);
    }

    [Fact]
    public void AMoveAwayAndBack_WithinOnePass_MakesNoCall()
    {
        using var session = Session();
        var list = List().AcceptsTextInput();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list));
        session.PumpFrame();
        session.Window.Click(list);
        session.PumpFrame();
        var host = session.Window.TextInputHost;
        int starts = host.StartCount, stops = host.StopCount;

        session.Window.Window.ClearFocus();
        list.Focus();
        session.PumpFrame();

        Assert.Equal(starts, host.StartCount);
        Assert.Equal(stops, host.StopCount);
        Assert.True(host.IsTextInputActive);
    }

    [Fact]
    public void AHopBetweenEqualRequests_StartsOnce_AndNeverStops()
    {
        using var session = Session();
        var list = List().AcceptsTextInput();
        var field = TextInput.New();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list, field));
        session.PumpFrame();
        var host = session.Window.TextInputHost;
        int starts = host.StartCount, stops = host.StopCount;

        session.Window.Click(list);
        session.PumpFrame();
        session.Window.Click(field);
        session.PumpFrame();
        session.Window.Click(list);
        session.PumpFrame();

        Assert.Equal(starts + 1, host.StartCount);
        Assert.Equal(stops, host.StopCount);
    }

    [Fact]
    public void AModalOverlay_TakesTheKeys_AndWithThemTheArming()
    {
        using var session = Session();
        var list = List().AcceptsTextInput();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list));
        session.PumpFrame();
        session.Window.Click(list);
        session.PumpFrame();
        var host = session.Window.TextInputHost;
        Assert.True(host.IsTextInputActive);
        int starts = host.StartCount;

        _ = Dialog.Alert(session.Window.Window, "Note", "Something happened.");
        session.PumpFrames(12);
        Assert.False(host.IsTextInputActive);

        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrames(30);
        Assert.Empty(session.Window.OverlayContents);
        Assert.True(host.IsTextInputActive);
        Assert.Equal(starts + 1, host.StartCount);
    }

    [Fact]
    public void AFieldMaskedWhileFocused_ThenLeftForAPlainOne_ArmsText()
    {
        using var session = Session();
        var secret = TextInput.New();
        var plain = TextInput.New();
        session.Window.SetRoot(Flex.Column().Children(secret, plain));
        session.PumpFrame();
        session.Window.Click(secret);

        secret.Masked = true;
        Assert.Equal(TextInputKind.Password, session.Window.TextInputHost.Kind);

        session.Window.Click(plain);
        Assert.Equal(TextInputKind.Text, session.Window.TextInputHost.Kind);
    }

    private sealed class Panel : Component
    {
        public bool Asks = true;
        public VirtualListElement<string>? Built;
        public void Rebuild() => MarkDirty();
        public override Element Build()
        {
            var list = List();
            if (Asks) list.AcceptsTextInput();
            return Flex.Column().FlexGrow(1).Children(Built = list);
        }
    }

    [Fact]
    public void ARebuild_KeepsTheRequest_AndOneThatDropsIt_Disarms()
    {
        using var session = Session();
        var panel = new Panel();
        session.Window.SetRoot(panel.Mount());
        session.PumpFrame();
        var list = panel.Built!;
        session.Window.Click(list);
        var host = session.Window.TextInputHost;

        panel.Rebuild();
        session.PumpFrame();
        Assert.NotSame(list, panel.Built);   // a new description, patched into the live list
        Assert.True(host.IsTextInputActive);

        panel.Asks = false;
        panel.Rebuild();
        session.PumpFrame();
        session.PumpFrame();
        Assert.False(host.IsTextInputActive);
    }

    // A phone's keyboard, in layout units: SetKeyboardInset stands in for it, as in SoftKeyboardTests.
    private const float Keyboard = 120;

    /// <summary>The keyboard shown, then put away by the system (Android's Back) with input left on.</summary>
    private static void PutKeyboardAway(HeadlessSession session)
    {
        session.Window.SetKeyboardInset(Keyboard);
        session.PumpFrame();
        session.Window.SetKeyboardInset(0);
        session.PumpFrame();
    }

    [Fact]
    public void AKeyboardPutAwayFromAnArmedList_ComesBackForTheNextField()
    {
        using var session = Session();
        var list = List().AcceptsTextInput();
        var field = TextInput.New();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list, field));
        session.PumpFrame();
        session.Window.Click(list);
        PutKeyboardAway(session);
        var host = session.Window.TextInputHost;
        int stops = host.StopCount, starts = host.StartCount;

        session.Window.Click(field);

        Assert.Equal(stops + 1, host.StopCount);   // stopped before the start, as from a field
        Assert.Equal(starts + 1, host.StartCount);
        Assert.True(host.IsTextInputActive);
    }

    [Fact]
    public void AKeyboardPutAway_StaysAway_WhenAPopoverClosesOrARequestChangesElsewhere()
    {
        using var session = Session();
        var field = TextInput.New();
        var elsewhere = Box.New();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(field, elsewhere));
        session.PumpFrame();
        session.Window.Click(field);
        var popover = session.Window.Window.ShowOverlay(TextB.New("Suggestions"), 10, 40);
        session.PumpFrame();
        PutKeyboardAway(session);
        var host = session.Window.TextInputHost;
        int stops = host.StopCount, starts = host.StartCount;

        session.Window.Window.CloseOverlay(popover);
        elsewhere.AcceptsTextInput = TextInputKind.Text;
        session.PumpFrame();

        Assert.Equal(stops, host.StopCount);
        Assert.Equal(starts, host.StartCount);

        session.Window.Click(field);   // a press on the field asks again
        Assert.Equal(stops + 1, host.StopCount);
        Assert.Equal(starts + 1, host.StartCount);
    }

    [Fact]
    public void WithNothingFocused_TheRootsRequestArms()
    {
        using var session = Session();
        session.Window.Window.SetRoot(Box.New().AcceptsTextInput());
        Assert.True(session.Window.TextInputHost.IsTextInputActive);

        using var other = Session();
        var root = Box.New();
        other.Window.SetRoot(root);
        other.PumpFrame();
        Assert.False(other.Window.TextInputHost.IsTextInputActive);
        root.AcceptsTextInput = TextInputKind.Text;
        Assert.True(other.Window.TextInputHost.IsTextInputActive);
    }

    [Fact]
    public void AReadOnlyTextArea_ArmsNothing_ThoughAnAncestorAsks()
    {
        using var session = Session();
        var area = TextArea.New("copy me").ReadOnly().Height(Dimension.Px(60));
        session.Window.SetRoot(Flex.Column().FlexGrow(1).AcceptsTextInput().Children(area));
        session.PumpFrame();
        session.Window.Window.SetFocus(area);
        session.PumpFrame();

        Assert.False(session.Window.TextInputHost.IsTextInputActive);
    }

    [Fact]
    public void OnADPad_AListTheArrowsReach_IsNotArmed_AndAPressArmsIt()
    {
        using var session = Session();
        session.Window.Window.ArrowKeysMoveFocus = true;
        int enters = 0;
        var list = List().AcceptsTextInput();
        list.On<KeyDownEvent>(e => { if (e.Key == KeyCode.Enter) enters++; });
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list));
        session.PumpFrame();
        Assert.Same(list, session.Window.Window.FocusedElement);   // the window's own choice

        // The TV's keyboard would come up over the page and take the D-pad.
        Assert.False(session.Window.TextInputHost.IsTextInputActive);
        session.Window.PressKey(KeyCode.Enter);                     // the list's own, not a keyboard's
        Assert.Equal(1, enters);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);

        session.Window.Click(list);
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
    }

    [Fact]
    public void OnADPad_AKeyboardPutAwayAfterOK_ComesBackOnTheNextOK()
    {
        using var session = Session();
        session.Window.Window.ArrowKeysMoveFocus = true;
        var field = TextInput.New("x");
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(field));
        session.PumpFrame();
        var host = session.Window.TextInputHost;
        session.Window.PressKey(KeyCode.Enter);   // OK opens the keyboard
        session.Window.SetKeyboardInset(120);
        session.PumpFrame();
        Assert.True(host.IsTextInputActive);
        int stops = host.StopCount, starts = host.StartCount;

        session.Window.SetKeyboardInset(0);       // Back, past the app: SDL keeps input on
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Enter);   // OK again: a stop, then a start

        Assert.Equal(stops + 1, host.StopCount);
        Assert.Equal(starts + 1, host.StartCount);
        Assert.True(host.IsTextInputActive);
    }

    [Fact]
    public void TheCandidateWindow_GoesToTheRequestsArea_OrItsContentBox()
    {
        using var session = Session();
        var list = List().AcceptsTextInput().TextInputArea(new Rect(4, 10, 100, 20));
        var field = TextInput.New();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(field, list));
        session.PumpFrame();
        var host = session.Window.TextInputHost;

        session.Window.Click(list);
        session.PumpFrame();
        var box = list.WindowContentBox;
        Assert.Equal(new Rect(box.X + 4, box.Y + 10, 100, 20), host.LastInputArea);

        list.TextInputArea = null;
        session.PumpFrame();
        Assert.Equal(box, host.LastInputArea);

        // A framework typing element places it at its caret.
        session.Window.Click(field);
        session.PumpFrame();
        Assert.True(host.LastInputArea is { Width: < 5 }, $"a caret, not a box: {host.LastInputArea}");
    }

    [Fact]
    public void TheCandidateWindow_OfAnOwnerInAPopover_IsInTheWindowsSpace()
    {
        using var session = Session();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(TextB.New("Page")));
        session.PumpFrame();
        var owner = Focusable(60).AcceptsTextInput();
        session.Window.Window.ShowOverlay(Flex.Column().Padding(8).Children(owner), 120, 80);
        session.PumpFrame();

        owner.Focus();
        session.PumpFrame();

        var area = session.Window.TextInputHost.LastInputArea!.Value;
        Assert.Equal(owner.WindowContentBox, area);
        Assert.True(area.X >= 120 && area.Y >= 80, $"the overlay's place is added: {area}");
    }

    [Fact]
    public void TheCandidateWindow_FollowsAScrolledOwner()
    {
        using var session = Session();
        var owner = Focusable(60).AcceptsTextInput();
        var scroll = ScrollView.New().FlexGrow(1).Children(Flex.Column().Children(
            Box.New().Height(Dimension.Px(200)), owner, Box.New().Height(Dimension.Px(600))));
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(scroll));
        session.PumpFrame();
        session.Window.Click(owner);
        session.PumpFrame();
        var before = session.Window.TextInputHost.LastInputArea!.Value;

        scroll.ScrollOffsetY = 50;
        session.PumpFrame();

        Assert.Equal(before.Y - 50, session.Window.TextInputHost.LastInputArea!.Value.Y);
    }

    [Fact]
    public void CommitText_ReachesAnArmedField_AndNothingArrivesUnarmed()
    {
        using var session = Session();
        var field = TextInput.New();
        var list = List();
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(field, list));
        session.PumpFrame();
        string edits = "";
        field.On<TextEditingEvent>(e => edits += $"[{e.Text}]");

        session.Window.Click(field);
        session.Window.Compose("ni");
        session.Window.Compose("");
        session.Window.CommitText("你好");
        Assert.Equal("[ni][]", edits);
        Assert.Equal("你好", field.Text);

        session.Window.Click(list);
        session.PumpFrame();
        session.Window.Compose("ni");
        session.Window.CommitText("x");
        session.Window.TypeText("y");
        Assert.Equal("[ni][]", edits);
        Assert.Equal("你好", field.Text);
    }

    [Fact]
    public void WithoutRequireArmedTextInput_TextAlwaysArrives_AsBefore()
    {
        using var session = HeadlessSession.Create(400, 300);
        var list = List();
        var root = Flex.Column().FlexGrow(1).Children(list);
        string typed = "";
        root.On<TextInputEvent>(e => typed += e.Text);
        session.Window.SetRoot(root);
        session.PumpFrame();

        session.Window.Click(list);
        session.Window.PressKey(KeyCode.A, text: "a");

        Assert.False(session.Window.TextInputHost.IsTextInputActive);
        Assert.Equal("a", typed);
    }
}
