using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// A tooltip meets WCAG 1.4.13: Escape closes it without moving the pointer or the focus, the
/// pointer can move onto it, it stays until its trigger goes, and the keyboard opens it too. And its
/// text reaches a screen reader, which had no way to it.
/// </summary>
public sealed class TooltipTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(600);

    private static List<string> Open(HeadlessSession session) =>
        session.Window.OverlayContents.SelectMany(o => o.Children).OfType<TextElement>().Select(t => t.Content).ToList();

    private static Rect TipBox(HeadlessSession session) => session.Window.OverlayContents.Last().WindowBorderBox;

    private static HeadlessSession Show(Element root, int width = 400, int height = 300)
    {
        var session = HeadlessSession.Create(width, height);
        session.Window.SetRoot(root);
        session.PumpFrame();
        return session;
    }

    private static AccessibilityNode Node(HeadlessSession session, string? name) => All(session).Single(n => n.Name == name);

    private static IEnumerable<AccessibilityNode> All(HeadlessSession session)
    {
        session.PumpFrame();
        return Walk(session.Window.AccessibilityTree);
        static IEnumerable<AccessibilityNode> Walk(AccessibilityNode n) => n.Children.SelectMany(Walk).Prepend(n);
    }

    // ── Dismissible ──

    [Fact]
    public void Escape_ClosesTheTooltip_AndTheDialogUnderItOnlyTheNextTime()
    {
        using var session = Show(Box.New());
        var button = Button.New("Apply").Tooltip("Applies it");
        var task = Dialog.Show<int>(session.Window.Window, _ => Box.New().Children(button));
        session.PumpFrame();
        var at = button.WindowBorderBox;
        session.Window.MoveMouse(at.X + 5, at.Y + 5);
        session.PumpFrame(Delay);
        Assert.Equal(["Applies it"], Open(session));

        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrame();
        Assert.Empty(Open(session));
        Assert.False(task.IsCompleted);

        // The pointer still on the button does not bring it back.
        session.Window.MoveMouse(at.X + 8, at.Y + 5);
        session.PumpFrame(Delay);
        Assert.Empty(Open(session));

        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrame();
        Assert.True(task.IsCompleted);
    }

    [Fact]
    public void Escape_WithNoTooltipOpen_GoesWhereItWent()
    {
        int heard = 0;
        var button = Button.New("Apply").Tooltip("Applies it");
        button.On<KeyDownEvent>(e => { if (e.Key == KeyCode.Escape) heard++; });
        using var session = Show(Flex.Column().Children(button));
        button.Focus();

        session.Window.PressKey(KeyCode.Escape);
        Assert.Equal(1, heard);

        session.Window.MoveMouse(5, 5);
        session.PumpFrame(Delay);
        session.Window.PressKey(KeyCode.Escape);
        Assert.Equal(1, heard);
        session.Window.PressKey(KeyCode.Escape);
        Assert.Equal(2, heard);
    }

    // ── Hoverable and persistent ──

    [Fact]
    public void ThePointer_CanMoveOntoTheTooltip_AcrossTheGap()
    {
        var owner = Box.New().Width(200).Height(30).Tooltip("a tooltip of some length");
        using var session = Show(Flex.Column().Padding(20).Children(owner));
        session.Window.MoveMouse(60, 40);
        session.PumpFrame(Delay);
        var tip = TipBox(session);
        Assert.True(tip.Y > owner.WindowBorderBox.Bottom);

        for (float y = owner.WindowBorderBox.Bottom - 1; y < tip.Bottom - 1; y++)
        {
            session.Window.MoveMouse(60, y);
            session.PumpFrame();
            Assert.Single(Open(session));
        }
        session.PumpFrame(TimeSpan.FromSeconds(20));
        Assert.Single(Open(session));

        session.Window.MoveMouse(60, tip.Bottom + 5);
        session.PumpFrame();
        Assert.Empty(Open(session));
    }

    [Fact]
    public void OnTheTooltip_AnotherOwnerUnderneath_WaitsUntilThePointerLeavesIt()
    {
        var first = Box.New().Width(200).Height(30).Tooltip("first");
        var second = Box.New().Width(200).Height(60).Tooltip("second");
        using var session = Show(Flex.Column().Children(first, second));
        session.Window.MoveMouse(15, 15);
        session.PumpFrame(Delay);
        var tip = TipBox(session);

        session.Window.MoveMouse(tip.X + 5, tip.Y + 5);
        session.PumpFrame(Delay);
        Assert.Equal(["first"], Open(session));

        session.Window.MoveMouse(150, 60);
        session.PumpFrame(Delay);
        Assert.Equal(["second"], Open(session));
    }

    [Fact]
    public void ThePointerLeavingTheWindow_FromTheTooltip_ClosesIt()
    {
        var owner = Box.New().Width(200).Height(30).Tooltip("tip");
        using var session = Show(Flex.Column().Children(owner));
        session.Window.MoveMouse(15, 15);
        session.PumpFrame(Delay);
        var tip = TipBox(session);
        session.Window.MoveMouse(tip.X + 5, tip.Y + 5);

        session.Window.MouseLeaveWindow();
        session.PumpFrame();

        Assert.Empty(Open(session));
    }

    // ── The keyboard ──

    [Fact]
    public void Tab_OpensTheTooltipOfWhatItComesTo_AfterTheSameDelay()
    {
        var one = Button.New("One").Tooltip("about One");
        var two = Button.New("Two").Tooltip("about Two");
        using var session = Show(Flex.Column().Children(one, two, Button.New("Three")));

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        Assert.Empty(Open(session));
        session.PumpFrame(TimeSpan.FromMilliseconds(300));
        Assert.Equal(["about One"], Open(session));

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.Empty(Open(session));
        session.PumpFrame(Delay);
        Assert.Equal(["about Two"], Open(session));

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame(Delay);
        Assert.Empty(Open(session));
    }

    [Fact]
    public void TheFocusesTooltip_StaysWhileThePointerCrossesNothing_AndEscapeClosesIt()
    {
        var button = Button.New("One").Tooltip("about One");
        using var session = Show(Flex.Column().Children(button));
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame(Delay);

        session.Window.MoveMouse(300, 250);
        session.Window.MoveMouse(310, 250);
        session.PumpFrame(Delay);
        Assert.Equal(["about One"], Open(session));

        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrame(Delay);
        Assert.Empty(Open(session));
        Assert.Same(button, session.Window.Window.FocusedElement);
    }

    /// <summary>A page made anew for a key is focused a frame later, after a quick press is over: its
    /// tooltip opened or not by how long the key was held.</summary>
    [Fact]
    public void AFocusTheAppMovesAfterTheKeyIsReleased_OpensTheTooltip()
    {
        var button = Button.New("One").Tooltip("about One");
        using var session = Show(Flex.Column().Children(button));
        session.Window.PressKey(KeyCode.F5);   // down and up
        session.PumpFrame();
        button.Focus();
        session.PumpFrame(Delay);
        Assert.Equal(["about One"], Open(session));
    }

    [Fact]
    public void AFocusNoKeyMoved_OpensNothing()
    {
        var button = Button.New("One").Tooltip("about One");
        using var session = Show(Flex.Column().Children(button));

        button.Focus();
        session.PumpFrame(Delay);
        Assert.Empty(Open(session));

        session.Window.Click(15, 15);
        session.Window.MoveMouse(300, 250);
        session.PumpFrame(Delay);
        Assert.Empty(Open(session));
    }

    [Fact]
    public void WithNoRoomBelow_ItOpensAboveItsOwner_NotOverIt()
    {
        var button = Button.New("Status").Tooltip("about the status");
        using var session = Show(Flex.Column().Height(300).JustifyContent(Core.Layout.JustifyContent.FlexEnd).Children(button));
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame(Delay);

        Assert.True(TipBox(session).Bottom <= button.WindowBorderBox.Y);
        Assert.True(TipBox(session).Y >= 0);
    }

    // ── Screen readers ──

    [Fact]
    public void AReader_HearsTheTooltip_AsTheDescription()
    {
        using var session = Show(Flex.Column().Children(
            Button.New("Start").Enabled(false).Tooltip("Nothing older to squash into"),
            Button.New("Fetch").Tooltip("fetch"),
            Button.New("Push").Tooltip("Ctrl+P").AccessibleDescription("Sends the commits")));

        Assert.Equal("Nothing older to squash into", Node(session, "Start").Description);
        Assert.Null(Node(session, "Fetch").Description);              // it would only be read twice
        Assert.Equal("Sends the commits", Node(session, "Push").Description);
    }

    [Fact]
    public void AnElementWithNoName_IsNamedByItsTooltip()
    {
        using var session = Show(Flex.Column().Children(
            Button.New(ButtonVariant.Ghost).Tooltip("Refresh").Children(Box.New().Width(16).Height(16)),
            Box.New().Width(16).Height(16).Tooltip("Signed")));

        var refresh = Node(session, "Refresh");
        Assert.Equal(AccessibilityRole.Button, refresh.Role);
        Assert.Null(refresh.Description);
        Assert.Equal("Signed", Node(session, "Signed").Name);
    }

    [Fact]
    public void AChangedTooltip_IsTold()
    {
        var button = Button.New("Push").Tooltip("1 commit");
        using var session = Show(Flex.Column().Children(button));
        Assert.Equal("1 commit", Node(session, "Push").Description);

        button.TooltipText = "2 commits";
        Assert.Equal("2 commits", Node(session, "Push").Description);

        button.TooltipText = null;
        Assert.Null(Node(session, "Push").Description);
    }
}
