using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>A button that stays down: turned by a press, the keys and a screen reader, each told once, and
/// drawn so that on is told from off.</summary>
public class ToggleButtonTests
{
    private static HeadlessSession Show(Element element)
    {
        var session = HeadlessSession.Create(400, 200);
        session.Window.SetRoot(Flex.Row(gap: 8).Padding(new Thickness(20)).AlignItems(AlignItems.FlexStart).Children(element));
        session.PumpFrame();
        return session;
    }

    [Fact]
    public void AClick_Space_AndEnter_TurnIt_AndTellTheApp()
    {
        var told = new List<bool>();
        var bold = ToggleButton.New("Bold").OnToggled(told.Add);
        using var session = Show(bold);

        session.Window.Click(bold);
        Assert.True(bold.IsOn);
        session.Window.PressKey(KeyCode.Space);
        Assert.False(bold.IsOn);
        session.Window.PressKey(KeyCode.Enter);
        Assert.True(bold.IsOn);
        Assert.Equal([true, false, true], told);
    }

    [Fact]
    public void SetFromCode_ItTellsNobody()
    {
        int told = 0;
        var bold = ToggleButton.New("Bold").OnToggled(_ => told++);
        using var session = Show(bold);
        bold.IsOn = true;
        session.PumpFrame();
        Assert.Equal(0, told);
    }

    [Fact]
    public void ADisabledOne_StaysAsItIs()
    {
        var bold = ToggleButton.New("Bold", true).Enabled(false);
        using var session = Show(bold);
        session.Window.Click(bold);
        Assert.True(bold.IsOn);
    }

    /// <summary>To a reader it is a toggle button, whose state is there from the start, and which it can turn.</summary>
    [Fact]
    public void AReader_SeesItsState_AndTurnsIt()
    {
        var told = new List<bool>();
        var bold = ToggleButton.New("Bold").OnToggled(told.Add);
        using var session = Show(bold);
        var router = session.Window.InstallActionRouter();

        HeadlessElement Node() => session.Window.FindByRole(AccessibilityRole.Button, "Bold")!;
        Assert.False(Node().IsToggled);
        router.ToggleElement(bold.Id);
        session.PumpFrames(2);
        Assert.True(Node().IsToggled);
        router.InvokeElement(bold.Id);
        session.PumpFrames(2);
        Assert.False(Node().IsToggled);
        Assert.Equal([true, false], told);
    }

    [Fact]
    public void On_ItIsFilled_AndKeepsItsSize()
    {
        foreach (var variant in new[] { ButtonVariant.Secondary, ButtonVariant.Ghost, ButtonVariant.Primary })
        {
            var button = ToggleButton.New("Bold", variant: variant);
            using var session = Show(button);
            var (size, fill) = (button.Layout.AbsoluteBorderBox, button.BackgroundColor);
            button.IsOn = true;
            session.PumpFrames(30);
            Assert.Equal(size, button.Layout.AbsoluteBorderBox);
            if (variant != ButtonVariant.Primary) Assert.NotEqual(fill, button.BackgroundColor);
            Assert.Equal(variant == ButtonVariant.Ghost ? Theme.Light.SurfaceVariant : Theme.Light.Primary, button.BackgroundColor);
            button.IsOn = false;
            session.PumpFrames(30);
            Assert.Equal(fill, button.BackgroundColor);
        }
    }

    /// <summary>The app's own look for on goes over the theme's, and its sizes hold for both states.</summary>
    [Fact]
    public void ItsStyleForOn_LiesOverTheThemes()
    {
        var mine = new Color(10, 120, 60);
        var themes = new Color(120, 10, 60);
        var compact = new ButtonStyle { Background = Color.Black, Padding = new Thickness(1, 3) };
        var styled = ToggleButton.New("Bold", true).Style(compact).WhenOn(new ButtonStyle { Background = mine });
        var plain = ToggleButton.New("Italic", true);
        var danger = ToggleButton.New("Stop", true).WhenOn(ButtonVariant.Danger);
        using var session = HeadlessSession.Create(400, 200);
        session.Application.Theme = Theme.Light.With(new ButtonTheme { ToggledOn = new ButtonStyle { Background = themes } });
        session.Window.SetRoot(Flex.Row(gap: 8).Children(styled, plain, danger));
        session.PumpFrames(2);

        Assert.Equal(mine, styled.BackgroundColor);
        Assert.Equal(new Thickness(1, 3), styled.BoxRead.Padding);
        Assert.Equal(themes, plain.BackgroundColor);
        styled.IsOn = false;
        session.PumpFrames(30);
        Assert.Equal(Color.Black, styled.BackgroundColor);
        Assert.Equal(new Thickness(1, 3), styled.BoxRead.Padding);
    }

    private sealed class Toolbar : Component
    {
        public bool Bold;
        public int Builds;
        public override Element Build()
        {
            Builds++;
            return Flex.Row().Children(ToggleButton.New("Bold", Bold, ButtonVariant.Ghost).OnToggled(on => { Bold = on; MarkDirty(); }));
        }
    }

    /// <summary>In a component it follows the state, and is the same element over its builds.</summary>
    [Fact]
    public void Rebuilt_ItFollowsTheState()
    {
        var bar = new Toolbar();
        using var session = Show(bar.Mount());
        var button = LayoutProbe.Descendants<ToggleButtonElement>(session.Window.Window.Root!).Single();
        session.Window.Click(button);
        session.PumpFrames(2);
        Assert.True(bar.Bold);
        session.Window.PressKey(KeyCode.Space);
        session.PumpFrames(2);
        Assert.False(bar.Bold);
        Assert.Equal(3, bar.Builds);
        Assert.Same(button, LayoutProbe.Descendants<ToggleButtonElement>(session.Window.Window.Root!).Single());
        Assert.False(button.IsOn);
        Assert.False(session.Window.FindByRole(AccessibilityRole.Button, "Bold")!.IsToggled);
    }
}
