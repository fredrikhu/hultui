using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

// Inside a HultUI.* namespace bare `Text` binds to the HultUI.Text namespace.
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <c>SetRoot</c> with a tree the window drew before. Such a tree comes back with its flags clear:
/// nothing asked for a frame, so the window went on showing the tree it replaced until an input or a
/// reader's frame happened to draw one. In a real GL window with accessibility off, the old tree was
/// still on screen ten passes after the swap. And what the window told only the tree it showed (a
/// resize, a theme, a display scale, a font registration) never reached the one that was away.
/// </summary>
public class SetRootDrawnTreeTests
{
    private sealed class Told : BoxElement
    {
        public int Scales, Fonts;
        internal override void OnDisplayScaleChanged() => Scales++;
        internal override void OnFontsChanged() => Fonts++;
    }

    [Fact]
    public void ATreeDrawnBefore_AsksForAFrame_WhenSetAgain()
    {
        using var session = HeadlessSession.Create(400, 300);
        var a = Box.New().Background(Color.Red).Children(Text.New("A"));
        var b = Box.New().Background(Color.Green).Children(Text.New("B"));
        session.Window.SetRoot(a);
        session.PumpFrames(2);
        session.Window.SetRoot(b);
        session.PumpFrames(2);
        Assert.False(session.PumpFrame());   // idle: nothing left to draw

        session.Window.SetRoot(a);
        Assert.True(session.PumpFrame(), "the window drew nothing: it still shows B");
        Assert.Equal(DirtyFlags.None, a.DirtyFlags);
    }

    [Fact]
    public void ATreeSetAgain_IsLaidOutAtTheWindowsSizeNow()
    {
        using var session = HeadlessSession.Create(400, 300);
        var fill = Box.New().Width(Dimension.Percent(100)).Height(20f);
        var a = Flex.Column().FlexGrow(1).Children(fill);
        session.Window.SetRoot(a);
        session.PumpFrames(2);
        Assert.Equal(400f, fill.Layout.Width);

        session.Window.SetRoot(Box.New());
        session.PumpFrame();
        session.Window.SetClientSize(600, 300);   // while A is away
        session.PumpFrame();

        session.Window.SetRoot(a);
        session.PumpFrame();
        Assert.Equal(600f, fill.Layout.Width);
    }

    [Fact]
    public void ATreeSetAgain_TakesTheThemeThatCameWhileItWasAway()
    {
        using var session = HeadlessSession.Create(400, 300);
        session.Application.Theme = Theme.Light;
        var label = Text.New("A");
        var a = Box.New().Children(label);
        session.Window.SetRoot(a);
        session.PumpFrames(2);
        Assert.Equal(Theme.Light.TextColor, label.ResolvedInherited.TextColor);

        session.Window.SetRoot(Box.New());
        session.PumpFrame();
        session.Application.Theme = Theme.Dark;   // while A is away
        session.PumpFrame();

        session.Window.SetRoot(a);
        session.PumpFrame();
        Assert.Equal(Theme.Dark.TextColor, label.ResolvedInherited.TextColor);
    }

    /// <summary>A list's kept rows hold rasters cut for the scale they were made at
    /// (<see cref="VirtualListElement{T}"/>): a tree that missed a scale change is told when it comes
    /// back, as a resize tells the tree shown. One that missed none is told nothing.</summary>
    [Fact]
    public void ATreeSetAgain_IsToldOfAScaleChangeOrAFontItMissed_AndOnlyThen()
    {
        using var session = HeadlessSession.Create(400, 300);
        var told = new Told();
        var a = Box.New().Children(told);
        session.Window.SetRoot(a);
        session.PumpFrames(2);

        session.Window.SetRoot(Box.New());
        session.PumpFrame();
        session.Window.SetRoot(a);
        session.PumpFrame();
        Assert.Equal((0, 0), (told.Scales, told.Fonts));   // nothing missed

        session.Window.SetRoot(Box.New());
        session.PumpFrame();
        session.Window.SetScale(1.5f);   // while A is away
        session.Window.Window.FontsChanged();
        session.PumpFrame();
        Assert.Equal((0, 0), (told.Scales, told.Fonts));   // not its window's tree: not told

        session.Window.SetRoot(a);
        Assert.Equal((1, 1), (told.Scales, told.Fonts));
        session.PumpFrame();
    }
}
