using HultUI.Core.Widgets;
using Xunit;

namespace HultUI.Core.Tests.Widgets;

/// <summary>
/// A widget's tree as an app's shared core builds it (docs/design/WIDGETS.md §3): the parts, the
/// modifiers, and the rules each part enforces when it is made, so a broken tree fails in the app's
/// tests rather than on a phone.
/// </summary>
public class WidgetTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0];

    [Fact]
    public void ATreeIsPlainRecords_ThatATestCanReadBack()
    {
        var toggle = WidgetAction.Background("toggle", "item-1");
        var tree = Widget.Column(
                Widget.Text("Today").Style(WidgetTextStyle.Title),
                Widget.Row(Widget.Check("Walk", true, toggle), Widget.Spacer(), Widget.Button("+1", WidgetAction.Background("add"))))
            .Padding(8)
            .OnTap(WidgetAction.Open("today"));

        Assert.Equal(WidgetLayout.Column, tree.Layout);
        Assert.Equal(8, tree.PaddingDp);
        Assert.True(tree.TapAction!.OpensApp);
        var title = Assert.IsType<WidgetText>(tree.Children[0]);
        Assert.Equal(("Today", WidgetTextStyle.Title, WidgetColor.OnSurface, 1), (title.Text, title.TextStyle, title.TextColor, title.Lines));
        var row = Assert.IsType<WidgetContainer>(tree.Children[1]);
        var check = Assert.IsType<WidgetCheck>(row.Children[0]);
        Assert.True(check.IsChecked);
        Assert.Equal(toggle, check.Action);
        Assert.False(check.Action.OpensApp);
        Assert.Equal("item-1", check.Action.Argument);
        Assert.IsType<WidgetSpacer>(row.Children[1]);
        Assert.Equal("+1", Assert.IsType<WidgetButton>(row.Children[2]).Label);
    }

    [Fact]
    public void AModifierReturnsTheSameKindOfPart_ACopy_LeavingTheOriginalAlone()
    {
        var text = Widget.Text("Count 3");
        WidgetText described = text.Description("Three done").Background(WidgetColor.Accent).Color(WidgetColor.OnAccent).MaxLines(2);

        Assert.Null(text.ContentDescription);
        Assert.Equal("Three done", described.ContentDescription);
        Assert.Equal(WidgetColor.Accent, described.BackgroundColor);
        Assert.Equal(WidgetColor.OnAccent, described.TextColor);
        Assert.Equal(2, described.Lines);
        Assert.Equal(WidgetAlign.Center, Widget.Stack().Align(WidgetAlign.Center).Alignment);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("åäö")]
    [InlineData("a/b")]
    [InlineData("123456789012345678901234567890123")] // 33
    public void AnActionsName_FollowsTheNotificationButtonIdRule(string name)
    {
        Assert.Throws<ArgumentException>(() => WidgetAction.Background(name));
        Assert.Throws<ArgumentException>(() => WidgetAction.Open(name));
    }

    [Fact]
    public void AnActionsName_TakesLettersDigitsDotsDashesAndUnderscores_AndTheArgumentIsFreeText()
    {
        var action = WidgetAction.Open("Item.open-2_x", "an id with spaces / and å");

        Assert.Equal("Item.open-2_x", action.Name);
        Assert.Equal("an id with spaces / and å", action.Argument);
        Assert.Throws<ArgumentException>(() => WidgetAction.Background("ok", new string('x', WidgetAction.MaxArgumentLength + 1)));
        Assert.Equal(WidgetAction.MaxArgumentLength, WidgetAction.Background("ok", new string('x', WidgetAction.MaxArgumentLength)).Argument!.Length);
    }

    [Fact]
    public void Colours_PairAsTheRolesSay_ABackgroundIsSurfaceOrAccent_TextIsTheRest()
    {
        Assert.Throws<ArgumentException>(() => Widget.Spacer().Background(WidgetColor.OnSurface));
        Assert.Throws<ArgumentException>(() => Widget.Spacer().Background(WidgetColor.Muted));
        Assert.Throws<ArgumentException>(() => Widget.Text("x").Color(WidgetColor.Surface));
        Assert.Equal(WidgetColor.Surface, Widget.Spacer().Background(WidgetColor.Surface).BackgroundColor);
        Assert.Equal(WidgetColor.Muted, Widget.Text("x").Color(WidgetColor.Muted).TextColor);
    }

    [Fact]
    public void ThePartsRefuseWhatCantShow()
    {
        Assert.Throws<ArgumentException>(() => Widget.Button(" ", WidgetAction.Background("a")));
        Assert.Throws<ArgumentException>(() => Widget.Check("", false, WidgetAction.Background("a")));
        Assert.Throws<ArgumentOutOfRangeException>(() => Widget.Text("x").MaxLines(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Widget.Text("x").Padding(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Widget.Text("x").Padding(float.NaN));
        Assert.Throws<ArgumentException>(() => Widget.Progress(double.NaN));
        Assert.Throws<ArgumentException>(() => Widget.Column(Widget.Text("a"), null!));
        Assert.Equal(1, Widget.Progress(1.5).Value);
        Assert.Equal(0, Widget.Progress(-2).Value);
    }

    [Fact]
    public void AnImage_IsPngOrJpegBytes_Copied()
    {
        var bytes = (byte[])Png.Clone();
        var image = WidgetImage.FromEncoded(bytes);
        bytes[0] = 0;

        Assert.Equal(Png, image.Encoded.ToArray());
        Assert.Equal(Jpeg, WidgetImage.FromEncoded(Jpeg).Encoded.ToArray());
        Assert.Throws<ArgumentException>(() => WidgetImage.FromEncoded([1, 2, 3, 4, 5, 6, 7, 8]));
        Assert.Throws<ArgumentException>(() => WidgetImage.FromEncoded([]));
        Assert.Equal(WidgetImageSize.Poster, Widget.Image(image, WidgetImageSize.Poster).Description("A poster").Size);
    }
}
