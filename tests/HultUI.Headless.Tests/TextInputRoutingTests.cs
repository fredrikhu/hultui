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
/// Which element gets the platform's text input. Every case but the last runs with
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
