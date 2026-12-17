using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// How a one-line field's width follows its value. A field with no set width is as wide as its value
/// (at least its empty width, 120). Two faults, found with Organizer's command bar: a long value held a
/// shrinking row past its container, as the value's width was the field's flex minimum; and a field
/// typed in kept the width of the value it was last laid out with, as an edit marked paint only.
/// </summary>
public sealed class TextInputSizeTests
{
    private const string Long = "turn on the lights in the kitchen and the hall and the garden";

    private static List<string> LayoutDirty(Element e, List<string>? into = null)
    {
        into ??= [];
        if ((e.DirtyFlags & DirtyFlags.Layout) != 0) into.Add(e.GetType().Name);
        foreach (var c in e.Children) LayoutDirty(c, into);
        return into;
    }

    // ──── The flex minimum ────

    [Fact]
    public void ALongValue_DoesNotHoldARowPastItsContainer()
    {
        using var session = HeadlessSession.Create(300, 200);
        var field = TextInput.New(Long);
        var go = Button.New("Go");
        var row = Flex.Row(gap: 8).Children(field, go);
        session.Window.SetRoot(Flex.Column().Children(row));
        session.PumpFrame();

        var rowBox = row.Layout.AbsoluteBorderBox;
        var goBox = go.Layout.AbsoluteBorderBox;
        var fieldBox = field.Layout.AbsoluteBorderBox;
        Assert.True(goBox.Right <= rowBox.Right + 0.5f, $"Go ends at {goBox.Right}, the row at {rowBox.Right}");
        Assert.True(fieldBox.Width < rowBox.Width, $"field {fieldBox.Width} wide in a row {rowBox.Width} wide");
    }

    [Fact]
    public void AShrunkField_StaysAtLeastItsEmptyWidth()
    {
        using var session = HeadlessSession.Create(160, 200);
        var field = TextInput.New(Long);
        var row = Flex.Row(gap: 8).Children(field, Button.New("A much longer button label"));
        session.Window.SetRoot(Flex.Column().Children(row));
        session.PumpFrame();

        var empty = TextInput.New("");
        session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(empty));
        session.PumpFrame();

        Assert.Equal(empty.Layout.AbsoluteBorderBox.Width, field.Layout.AbsoluteBorderBox.Width, 0.5f);
    }

    // ──── Typing lays the field out again ────

    [Fact]
    public void AFieldSizedByItsValue_GrowsAsItIsTypedIn_AndShrinksBack()
    {
        using var session = HeadlessSession.Create(800, 200);
        var field = TextInput.New("");
        var after = Box.New().Width(Dimension.Px(4)).Height(Dimension.Px(4));
        session.Window.SetRoot(Flex.Row().AlignItems(AlignItems.FlexStart).Children(field, after));
        session.PumpFrame();
        float empty = field.Layout.AbsoluteBorderBox.Width;
        field.Focus();
        session.PumpFrame();

        session.Window.TypeText(Long);
        session.PumpFrame();

        float typed = field.Layout.AbsoluteBorderBox.Width;
        Assert.True(typed > empty + 100, $"{typed} wide after typing, {empty} empty");
        Assert.Equal(field.Layout.AbsoluteBorderBox.Right, after.Layout.AbsoluteBorderBox.X, 0.5f);

        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl, layoutKey: 'a');
        session.Window.PressKey(KeyCode.Backspace);
        session.PumpFrame();
        Assert.Equal(empty, field.Layout.AbsoluteBorderBox.Width, 0.5f);
    }

    [Fact]
    public void AValueSetOnTheLiveField_LaysItOutAgain()
    {
        using var session = HeadlessSession.Create(800, 200);
        var field = TextInput.New("short");
        session.Window.SetRoot(Flex.Row().AlignItems(AlignItems.FlexStart).Children(field));
        session.PumpFrame();
        float before = field.Layout.AbsoluteBorderBox.Width;

        field.Text = Long;
        session.PumpFrame();

        Assert.True(field.Layout.AbsoluteBorderBox.Width > before + 100);
    }

    [Fact]
    public void TypingIntoAFieldOfASetWidth_LaysNothingOut()
    {
        using var session = HeadlessSession.Create(800, 200);
        var field = TextInput.New("").Width(Dimension.Px(200));
        var root = Flex.Row().AlignItems(AlignItems.FlexStart).Children(field);
        session.Window.SetRoot(root);
        session.PumpFrame();
        field.Focus();
        session.PumpFrame();

        session.Window.TypeText(Long);

        Assert.Empty(LayoutDirty(root));
    }

    [Fact]
    public void TypingThatKeepsTheEmptyWidth_LaysNothingOut()
    {
        using var session = HeadlessSession.Create(800, 200);
        var field = TextInput.New("");
        var root = Flex.Row().AlignItems(AlignItems.FlexStart).Children(field);
        session.Window.SetRoot(root);
        session.PumpFrame();
        field.Focus();
        session.PumpFrame();

        session.Window.TypeText("ab");

        Assert.Empty(LayoutDirty(root));
    }
}
