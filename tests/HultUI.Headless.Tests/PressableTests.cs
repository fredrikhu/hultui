using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary><c>Pressable</c>: a box that is a button for the mouse, the keyboard and a screen reader.</summary>
public class PressableTests
{
    private static HeadlessSession Show(Element element)
    {
        var session = HeadlessSession.Create(400, 300);
        session.Application.SetRoot(Box.New().Padding(20).Children(element));
        session.PumpFrames(2);
        return session;
    }

    private static void Press(HeadlessSession session, KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        session.Window.PressKey(key, modifiers);
        session.PumpFrames(2);
    }

    private static BoxElement Card(Action<ClickEvent> press) => Box.New().Width(200).Height(80).Pressable(press).Children(Text.New("Films"));

    [Fact]
    public void AClickEnterAndSpacePressIt()
    {
        int presses = 0;
        var card = Card(_ => presses++);
        using var session = Show(card);

        session.Window.Click(card);
        Assert.Equal(1, presses);
        Press(session, KeyCode.Tab);
        Assert.Same(card, session.Window.Window.FocusedElement);
        Press(session, KeyCode.Enter);
        Press(session, KeyCode.NumpadEnter);
        Press(session, KeyCode.Space);
        Assert.Equal(4, presses);

        // Someone's shortcuts, and keys that press nothing.
        Press(session, KeyCode.Enter, KeyModifiers.Ctrl);
        Press(session, KeyCode.Space, KeyModifiers.Shift);
        Press(session, KeyCode.Down);
        Assert.Equal(4, presses);
    }

    /// <summary>A key's click is just under the box, where the menu that a chip opens belongs, and the key
    /// goes no further: an app's Enter above it does not open something as well.</summary>
    [Fact]
    public void AKeysClick_IsUnderTheBox_AndTheKeyIsSpent()
    {
        Point at = default;
        int above = 0;
        var card = Card(e => at = e.Position);
        using var session = Show(Box.New().Children(card).OnKeyDown(_ => above++));
        Press(session, KeyCode.Tab);
        above = 0;
        Press(session, KeyCode.Enter);
        Assert.Equal(new Point(card.WindowBorderBox.X, card.WindowBorderBox.Bottom), at);
        Assert.Equal(0, above);
        Press(session, KeyCode.A);
        Assert.Equal(1, above);
    }

    /// <summary>A key on something else inside the card is not the card's, used there or not.</summary>
    [Fact]
    public void AKeyOnAnElementInside_DoesNotPressTheBox()
    {
        int card = 0, inside = 0;
        var button = Button.New("Remove").OnClick(e => { inside++; e.StopPropagation = true; });
        var text = Text.New("Films").Selectable();
        using var session = Show(Box.New().Pressable(() => card++).Children(text, button));
        button.Focus();
        Press(session, KeyCode.Enter);
        Press(session, KeyCode.Space);
        Assert.Equal((0, 2), (card, inside));
        text.Focus();
        Assert.Same(text, session.Window.Window.FocusedElement);
        Press(session, KeyCode.Enter);
        Assert.Equal(0, card);
    }

    /// <summary>The element on screen is the first build's; the handler that runs is the last one's.</summary>
    [Fact]
    public void ADisabledOne_IsNotPressed_AndHasNoHand()
    {
        int presses = 0;
        var card = Card(_ => presses++);
        using var session = Show(card);
        Press(session, KeyCode.Tab);
        card.Enabled(false);   // with the focus on it, which it keeps
        session.Window.Click(card);
        Press(session, KeyCode.Enter);
        Press(session, KeyCode.Space);
        Assert.Equal((0, CursorType.Default), (presses, session.Window.LastCursor));
        session.Window.Window.SetFocus(null);
        Press(session, KeyCode.Tab);
        Assert.Null(session.Window.Window.FocusedElement);

        card.Enabled();
        session.Window.Click(card);
        Assert.Equal(1, presses);
    }

    [Fact]
    public void AfterARebuild_TheNewActionRuns()
    {
        var pressed = new List<int>();
        int build = 0;
        Element Make() { int n = ++build; return Card(_ => pressed.Add(n)); }
        var host = Box.New().Children(Make());
        using var session = Show(host);
        Press(session, KeyCode.Tab);
        host.Children[0].PatchFrom(Make());
        session.PumpFrames(2);
        Press(session, KeyCode.Enter);
        Assert.Equal([2], pressed);
    }

    [Fact]
    public void ItIsAButtonWithTheHandCursor_AndPassesTheAudit()
    {
        var card = Card(_ => { });
        using var session = Show(card);
        var node = session.Window.AccessibilityTree!.Children.SelectMany(c => c.Children.Prepend(c)).Single(n => n.Name == "Films");
        Assert.Equal(AccessibilityRole.Button, node.Role);
        Assert.True(node.IsFocusable);
        Assert.Equal(CursorType.Pointer, card.Inherited.Cursor);
        Assert.True(card.ShowsFocusVisual);
        Assert.Empty(session.Window.AuditAccessibility());

        Assert.Equal(CursorType.Default, Box.New().Cursor(CursorType.Default).Pressable(() => { }).Inherited.Cursor);
    }

    [Fact]
    public void TheMenuKeyOpensItsMenu()
    {
        var card = Card(_ => { }).ContextMenu(() => [new ContextMenuItem { Label = "Open" }]);
        using var session = Show(card);
        Press(session, KeyCode.Tab);
        Press(session, KeyCode.F10, KeyModifiers.Shift);
        Assert.Single(session.Window.OverlayContents);
    }

    /// <summary>A key that does nothing asks for no frame.</summary>
    [Fact]
    public void AKeyItDoesNotUse_DrawsNothing()
    {
        using var session = Show(Card(_ => { }));
        Press(session, KeyCode.Tab);
        while (session.PumpFrame()) { }
        session.Window.PressKey(KeyCode.Down);
        Assert.False(session.PumpFrame());
    }
}
