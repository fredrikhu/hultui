using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// An open overlay follows a theme switch as the window does. Overlays live outside the root's
/// tree, and the theme setter's restyle and <see cref="Application.RebuildAll"/> walked the root
/// alone, so a dialog left open across a switch kept the old theme's colours until it closed.
/// </summary>
public sealed class OverlayThemeTests
{
    private static readonly Theme Dark = new() { Surface = new Color(30, 30, 30) };

    private static (HeadlessSession Session, Element Root) Page()
    {
        var session = HeadlessSession.Create(600, 400);
        var root = Box.New().Width(Dimension.Percent(100)).Height(Dimension.Percent(100));
        session.Window.SetRoot(root);
        session.PumpFrame();
        return (session, root);
    }

    [Fact]
    public void ADialogOpenWhenTheThemeChangesIsStyledInTheNewOne()
    {
        var (session, root) = Page();
        using var owned = session;
        var panel = new SurfacePanel();
        _ = Dialog.Show<bool>(root.OverlayHost!, _ => panel.Width(200).Height(100));
        session.PumpFrame();
        Assert.Equal(Theme.Light.Surface, panel.BackgroundColor);

        session.Application.Theme = Dark;
        session.PumpFrame();

        Assert.Equal(Dark.Surface, panel.BackgroundColor);
    }

    [Fact]
    public void RebuildAllBuildsTheComponentsInADialogAgain()
    {
        var (session, root) = Page();
        using var owned = session;
        var counted = new Counted();
        _ = Dialog.Show<bool>(root.OverlayHost!, _ => counted.Mount());
        session.PumpFrame();
        var before = counted.Builds;

        session.Application.RebuildAll();
        session.PumpFrame();

        Assert.Equal(before + 1, counted.Builds);
    }

    /// <summary>An app's panel that takes its ground from the theme as it is styled.</summary>
    private sealed class SurfacePanel : BoxElement
    {
        protected internal override void ApplyTheme(Theme theme) => BackgroundColor = theme.Surface;
    }

    private sealed class Counted : Component
    {
        public int Builds { get; private set; }

        public override Element Build()
        {
            Builds++;
            return Box.New().Width(200).Height(100);
        }
    }
}
