using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A button offered less than its label needs keeps its words whole (plan 25, step 0.7). A pixel too
/// little broke "Icon" into "Ico" and "n", at larger text sizes above all; between words it still wraps.
/// </summary>
public sealed class ButtonLabelWrapTests
{
    private static Element Around(string how, float width, Element child) => how switch
    {
        "row" => Flex.Row().Width(width).Children(child),
        "column" => Flex.Column().AlignItems(AlignItems.FlexStart).Width(width).Children(child),
        "stretch" => Flex.Column().AlignItems(AlignItems.Stretch).Width(width).Children(child),
        _ => Flex.Row().FlexWrap(FlexWrap.Wrap).Width(width).Children(child),
    };

    private static Rect BoxOf(string how, float width, Element child)
    {
        using var session = HeadlessSession.Create(400, 300);
        session.Window.SetRoot(Box.New().Children(Around(how, width, child)));
        session.PumpFrame();
        return child.Layout.AbsoluteBorderBox;
    }

    [Theory]
    [InlineData("row")]
    [InlineData("column")]
    [InlineData("stretch")]
    [InlineData("wrap")]
    public void AWord_IsNeverBroken_HoweverNarrowTheRoom(string how)
    {
        var natural = BoxOf("row", 400, Button.New("Icon"));
        for (float width = natural.Width + 2; width > 10; width -= 1.3f)
        {
            var button = Button.New("Icon");
            var box = BoxOf(how, width, button);
            Assert.True(box.Height == natural.Height, $"offered {width}: {box.Width}×{box.Height}, not {natural.Height} tall");
            // Drawn at the width it was laid out at: a hair less than the word would break it there.
            Assert.True(button.Children[0].Layout.AbsoluteContentBox.Width >= WordWidth("Icon") - 0.01f, $"offered {width}: a label too narrow to draw");
        }
    }

    private static float WordWidth(string word)
    {
        using var session = HeadlessSession.Create(400, 300);
        var button = Button.New(word);
        session.Window.SetRoot(Flex.Row().Children(button));
        session.PumpFrame();
        return button.Children[0].Layout.AbsoluteContentBox.Width;
    }

    [Fact]
    public void BetweenWords_ItStillWraps()
    {
        var one = BoxOf("row", 400, Button.New("Save changes"));
        var two = BoxOf("row", one.Width - 5, Button.New("Save changes"));
        Assert.True(two.Height > one.Height + 5, $"{two.Height} is one line");
        Assert.True(two.Width < one.Width);
        // Narrower than "changes": both words whole, one a line.
        Assert.Equal(two.Height, BoxOf("row", 30, Button.New("Save changes")).Height);
    }

    [Fact]
    public void ALabelOfOneLine_StillTruncates()
    {
        var button = Button.New(ButtonVariant.Primary).Children(TextB.New("Configuration").MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
        Assert.True(BoxOf("column", 80, button).Width <= 80);
    }

    /// <summary>Running text breaks a word too long for its line, as before.</summary>
    [Fact]
    public void OtherText_StillBreaksALongWord()
    {
        Assert.True(BoxOf("column", 40, TextB.New("Internationalization")).Width <= 40);
    }
}
