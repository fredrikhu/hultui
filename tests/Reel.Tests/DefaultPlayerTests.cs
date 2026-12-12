using HultUI.Core.Platform;
using HultUI.Headless;
using HultUI.Media.Testing;
using Xunit;

namespace Reel.Tests;

/// <summary>
/// Making Reel the default video player on Linux: offered under the Open button for an installed
/// Reel that is not the default yet, and the button makes it so in the person's own mimeapps.list,
/// where the desktop's settings see it. Each test has a desktop of its own in a temporary folder.
/// </summary>
[Collection(ReelTests.Headless)]
public sealed class DefaultPlayerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("reel-xdg-").FullName;
    private string Data => Path.Combine(_root, "share");
    private string Config => Path.Combine(_root, "config");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private void App(string id, string body)
    {
        Directory.CreateDirectory(Path.Combine(Data, "applications"));
        File.WriteAllText(Path.Combine(Data, "applications", id), "[Desktop Entry]\nType=Application\n" + body);
    }

    private void InstallReel() =>
        App(ReelApp.DesktopId, "Name=Reel\nExec=reel %f\nMimeType=video/mp4;video/x-matroska;\n");

    private DesktopApps Desktop() =>
        DesktopApps.Load(new XdgEnvironment(Data, [], Config, [], ["KDE"]), null, _ => "/usr/bin/x");

    private (HeadlessSession Session, ReelApp App) Host()
    {
        var session = HeadlessSession.Create(900, 600);
        var app = new ReelApp(session.Application, session.Window.Window,
            new ReelSettings(Path.Combine(_root, "settings.json")),
            () => new FakeMediaBackend(), Desktop);
        session.Application.SetRoot(app.Mount());
        // The offer reads the desktop off the UI thread and draws again when it has.
        session.PumpUntil(() => app.DesktopLoad is { IsCompleted: true }, TimeSpan.FromSeconds(10));
        session.PumpFrames(3);
        return (session, app);
    }

    private static HeadlessElement? Offer(HeadlessSession s) => s.Window.FindByAutomationId("reel-register");

    private static string? Outcome(HeadlessSession s) =>
        s.Window.FindByText("Reel now opens your videos. Your desktop's settings for default apps can change that.")?.Name;

    [LinuxFact]
    public void AnInstalledReelThatIsNotTheDefault_IsOffered_AndTheButtonMakesItSo()
    {
        InstallReel();
        App("mpv.desktop", "Name=mpv\nExec=mpv %U\nMimeType=video/mp4;video/x-matroska;\n");
        Directory.CreateDirectory(Config);
        File.WriteAllText(Path.Combine(Config, "mimeapps.list"), "[Default Applications]\nvideo/mp4=mpv.desktop;\n");
        var (session, _) = Host();
        using var _s = session;

        var offer = Offer(session);
        Assert.NotNull(offer);
        offer.Click();
        session.PumpFrames(2);

        Assert.True(Desktop().IsDefault(ReelApp.DesktopId, ["video/mp4", "video/x-matroska"]));
        Assert.Contains("video/mp4=org.hultui.Reel.desktop;mpv.desktop;", File.ReadAllText(Path.Combine(Config, "mimeapps.list")));
        Assert.NotNull(Outcome(session));
        Assert.Null(Offer(session));
    }

    [LinuxFact]
    public void AReelThatIsAlreadyTheDefault_IsNotOfferedAgain()
    {
        InstallReel();
        Directory.CreateDirectory(Config);
        File.WriteAllText(Path.Combine(Config, "mimeapps.list"),
            "[Default Applications]\nvideo/mp4=org.hultui.Reel.desktop;\nvideo/x-matroska=org.hultui.Reel.desktop;\n");
        var (session, _) = Host();
        using var _s = session;

        Assert.Null(Offer(session));
    }

    /// <summary>A Reel run from a build, not installed: there is no desktop file to make the default.</summary>
    [LinuxFact]
    public void AReelThatIsNotInstalled_OffersNothing()
    {
        App("mpv.desktop", "Name=mpv\nExec=mpv %U\nMimeType=video/mp4;\n");
        var (session, _) = Host();
        using var _s = session;

        Assert.Null(Offer(session));
        Assert.False(File.Exists(Path.Combine(Config, "mimeapps.list")));
    }

    /// <summary><c>reel --register</c> and <c>--unregister</c>: the button's change and its undoing,
    /// for a script. The person's earlier choice comes back.</summary>
    [LinuxFact]
    public void RegisterAndUnregister_MakeReelTheDefault_AndGiveTheChoiceBack()
    {
        InstallReel();
        App("mpv.desktop", "Name=mpv\nExec=mpv %U\nMimeType=video/mp4;video/x-matroska;\n");
        Directory.CreateDirectory(Config);
        File.WriteAllText(Path.Combine(Config, "mimeapps.list"), "[Default Applications]\nvideo/mp4=mpv.desktop;\n");

        Assert.Equal((true, DefaultPlayer.Made), DefaultPlayer.Change(Desktop(), register: true));
        Assert.True(Desktop().IsDefault(ReelApp.DesktopId, ["video/mp4", "video/x-matroska"]));

        Assert.Equal((true, DefaultPlayer.Removed), DefaultPlayer.Change(Desktop(), register: false));
        Assert.Equal("mpv.desktop", Desktop().Default("video/mp4")!.Id);
    }

    [LinuxFact]
    public void RegisteringAReelThatIsNotInstalled_SaysSo()
    {
        var (ok, message) = DefaultPlayer.Change(Desktop(), register: true);

        Assert.False(ok);
        Assert.Equal("Reel isn't installed on this desktop (there is no org.hultui.Reel.desktop), so it can't be made the default.", message);
        Assert.False(DefaultPlayer.Change(null, register: false).Ok);
    }
}

/// <summary>A test of something only Linux has.</summary>
internal sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Linux-only: the freedesktop.org default applications";
    }
}
