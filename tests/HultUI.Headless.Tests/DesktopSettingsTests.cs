using HultUI.Core.Elements;
using HultUI.Core.Platform;
using HultUI.Core.Styling;
using HultUI.Testing;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The desktop's preferences, light or dark, less motion, more contrast and the text size: a headless
/// session starts with those its options give, and <see cref="HeadlessSession.SetColorScheme"/> and its
/// siblings change them the way the desktop does, told from the next pump through
/// <c>Application.DesktopSettingsChanged</c>.
/// </summary>
public sealed class DesktopSettingsTests
{
    [Fact]
    public void ASession_StartsWithNoPreference()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);

        Assert.Equal(ColorScheme.NoPreference, session.Application.DesktopColorScheme);
    }

    [Fact]
    public void ASession_StartsWithTheSchemeItsOptionsGive()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300,
            options: new HeadlessOptions { ColorScheme = ColorScheme.Dark });

        Assert.Equal(ColorScheme.Dark, session.Application.DesktopColorScheme);
    }

    [Fact]
    public void AChange_IsToldOnTheNextPump_AlreadyRead()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        int uiThread = Environment.CurrentManagedThreadId;
        var told = new List<(ColorScheme Scheme, int Thread)>();
        session.Application.DesktopSettingsChanged +=
            () => told.Add((session.Application.DesktopColorScheme, Environment.CurrentManagedThreadId));

        session.SetColorScheme(ColorScheme.Dark);
        Assert.Empty(told);   // told from the event pump, not from inside SetColorScheme
        session.PumpFrame();

        Assert.Equal([(ColorScheme.Dark, uiThread)], told);
    }

    [Fact]
    public void TheSameScheme_TellsNothing()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300,
            options: new HeadlessOptions { ColorScheme = ColorScheme.Light });
        int changes = 0;
        session.Application.DesktopSettingsChanged += () => changes++;

        session.SetColorScheme(ColorScheme.Light);
        session.PumpFrame();

        Assert.Equal(0, changes);
    }

    [Fact]
    public void ASession_StartsWithTheUsual_OrWithWhatItsOptionsGive()
    {
        using (var usual = HeadlessSession.Create(width: 400, height: 300))
        {
            var app = usual.Application;
            Assert.Equal((false, default(ContrastPreference), 1f), (app.DesktopReducedMotion, app.DesktopContrast, app.DesktopTextScale));
        }

        using var session = HeadlessSession.Create(width: 400, height: 300,
            options: new HeadlessOptions { ReducedMotion = true, Contrast = new(true), TextScale = 1.5f });
        Assert.Equal((true, new ContrastPreference(true), 1.5f),
            (session.Application.DesktopReducedMotion, session.Application.DesktopContrast, session.Application.DesktopTextScale));
    }

    [Fact]
    public void EachOfThem_IsToldOnce_AndTheSameAgainIsNot()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var app = session.Application;
        var told = new List<(bool, ContrastPreference, float)>();
        app.DesktopSettingsChanged += () => told.Add((app.DesktopReducedMotion, app.DesktopContrast, app.DesktopTextScale));
        var aquatic = new ContrastPreference(true, ContrastThemes.Windows["Windows Aquatic"]);
        // Equal, not the same object: what a platform that reads the colours again hands over.
        var again = aquatic with { Colors = aquatic.Colors! with { } };

        session.SetReducedMotion(); session.PumpFrame(); session.SetReducedMotion(); session.PumpFrame();
        session.SetContrast(aquatic); session.PumpFrame(); session.SetContrast(again); session.PumpFrame();
        session.SetTextScale(1.25f); session.PumpFrame(); session.SetTextScale(1.25f); session.PumpFrame();

        Assert.Equal([(true, default, 1f), (true, aquatic, 1f), (true, aquatic, 1.25f)], told);
    }

    /// <summary>HultUI says what the desktop asks for and leaves the theme to the app.</summary>
    [Fact]
    public void MoreContrast_ChangesNoTheme_ByItself()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var before = session.Application.Theme;
        float scale = session.Window.Window.UserScale;

        session.SetContrast(new(true));
        session.SetTextScale(2f);
        session.PumpFrame();

        Assert.Same(before, session.Application.Theme);
        Assert.Equal(scale, session.Window.Window.UserScale);
    }

    [Fact]
    public void FollowingTheDesktopsContrast_RestylesLive()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300,
            options: new HeadlessOptions { ColorScheme = ColorScheme.Dark });
        var app = session.Application;
        void Follow() => app.Theme = Theme.For(app.DesktopColorScheme, app.DesktopContrast);
        Follow();
        app.DesktopSettingsChanged += Follow;
        var button = ButtonElement.New("Save");
        session.Window.SetRoot(button);
        session.PumpFrame();
        Assert.Equal(Theme.Dark.Primary, button.BackgroundColor);

        session.SetContrast(new(true));
        session.PumpFrame();
        Assert.Equal(Theme.HighContrastDark.Primary, button.BackgroundColor);

        var dusk = ContrastThemes.Windows["Windows Dusk"];
        session.SetContrast(new(true, dusk));
        session.PumpFrame();
        Assert.Equal(dusk.SelectedBackground, button.BackgroundColor);
    }

    [Fact]
    public void FollowingTheDesktop_RestylesLive()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var app = session.Application;
        void FollowDesktop() => app.Theme = app.DesktopColorScheme == ColorScheme.Dark ? Theme.Dark : Theme.Light;
        FollowDesktop();
        app.DesktopSettingsChanged += FollowDesktop;
        var text = TextElement.New("Files");
        session.Window.SetRoot(text);
        session.PumpFrame();
        Assert.Equal(Theme.Light.TextColor, text.ResolvedInherited.TextColor);

        session.SetColorScheme(ColorScheme.Dark);
        session.PumpFrame();

        Assert.Equal(Theme.Dark.TextColor, text.ResolvedInherited.TextColor);
    }
}
