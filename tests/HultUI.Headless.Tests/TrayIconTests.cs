using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// <see cref="TrayIcon"/> on the simulated tray (<see cref="HeadlessSession.TrayIcons"/>; plan 25, A8): its text,
/// picture and menu, where what a click and an item run ends up, and a desktop with no tray.
/// </summary>
public sealed class TrayIconTests : IDisposable
{
    private readonly HeadlessSession _session = HeadlessSession.Create(300, 200);
    private readonly string _icon = Path.Combine(Path.GetTempPath(), $"hultui-tray-{Guid.NewGuid():N}.png");

    public TrayIconTests()
    {
        // Wider than high, red on the left and green on the right.
        using var bitmap = new SKBitmap(64, 32, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (int x = 0; x < 64; x++)
            for (int y = 0; y < 32; y++) bitmap.SetPixel(x, y, x < 32 ? SKColors.Red : SKColors.Lime);
        using var file = File.Create(_icon);
        bitmap.Encode(file, SKEncodedImageFormat.Png, 100);
    }

    public void Dispose()
    {
        _session.Dispose();
        File.Delete(_icon);
    }

    private HeadlessTrayIcon Shown => Assert.Single(_session.TrayIcons);

    [Fact]
    public void TheIcon_ShowsItsTooltip_AndGoesWhenDisposed()
    {
        Assert.True(TrayIcon.IsSupported);
        var tray = new TrayIcon(_icon, "Junction");
        Assert.Equal("Junction", Shown.Tooltip);

        tray.Tooltip = "Junction, 3 changes";
        Assert.Equal("Junction, 3 changes", Shown.Tooltip);
        Assert.Throws<ArgumentException>(() => tray.Tooltip = " ");
        Assert.Throws<ArgumentException>(() => new TrayIcon(_icon, ""));

        tray.Dispose();
        tray.Dispose();
        Assert.Empty(_session.TrayIcons);
    }

    [Fact]
    public void TheIcon_GoesWithTheApplication()
    {
        _ = new TrayIcon(_icon, "Junction");
        _session.Dispose();
        Assert.Empty(_session.TrayIcons);
    }

    /// <summary>The recipe of the documentation: closed to the tray, back with a click, and out.</summary>
    [Fact]
    public void AnAppInTheTray_ComesBackWithAClick_AndQuits()
    {
        var app = _session.Application;
        var window = _session.Window.Window;
        _session.Window.SetRoot(HultUI.Core.Builders.Box.New());
        _session.PumpFrame();
        window.CloseRequested += request =>
        {
            if (!TrayIcon.IsSupported) return;
            request.Cancel();
            window.Hide();
        };
        using var tray = new TrayIcon(_icon, "Junction")
        {
            Activated = window.Show,
            Menu = () => [new() { Label = "Quit", Action = app.Quit }],
        };

        _session.Window.AskToClose();
        _session.PumpFrame();
        Assert.True(window.IsHidden);

        Shown.Click();
        Assert.True(window.IsHidden);   // posted
        _session.PumpFrames(2);
        Assert.False(window.IsHidden);

        Shown.Press("Quit");
        _session.PumpFrame();
        Assert.False(app.IsRunning);
    }

    [Fact]
    public void TheMenu_IsAskedForEachTimeItOpens()
    {
        int changes = 3;
        using var tray = new TrayIcon(_icon, "Junction")
        {
            Menu = () => [new() { Label = $"{changes} changes", IsDisabled = true }],
        };
        Assert.Equal("3 changes", Assert.Single(Shown.OpenMenu()).Label);
        changes = 4;
        Assert.Equal("4 changes", Assert.Single(Shown.OpenMenu()).Label);
        tray.Menu = null;
        Assert.Empty(Shown.OpenMenu());
    }

    [Fact]
    public void APress_RunsTheItem_InASubmenuToo_AndNotADisabledOne()
    {
        List<string> ran = [];
        using var tray = new TrayIcon(_icon, "Junction")
        {
            Menu = () =>
            [
                new() { Label = "&Open", UseMnemonic = true, Action = () => ran.Add("open") },
                ContextMenuItem.Separator(),
                new() { Label = "Off", IsDisabled = true, Action = () => ran.Add("off") },
                new() { Label = "Pause", Children = [new() { Label = "One hour", Action = () => ran.Add("one hour") }] },
            ],
        };

        Shown.Press("Open");
        Shown.Press("Pause", "One hour");
        Assert.Throws<InvalidOperationException>(() => Shown.Press("Off"));
        Assert.Throws<InvalidOperationException>(() => Shown.Press("Pause"));
        Assert.Throws<InvalidOperationException>(() => Shown.Press("Nothing"));
        Assert.Throws<InvalidOperationException>(() => Shown.Click());
        Assert.Empty(ran);
        _session.PumpFrame();

        Assert.Equal(["open", "one hour"], ran);
    }

    [Fact]
    public void WhatAnActionThrows_GoesToUnhandledException_AndTheIconStays()
    {
        List<UnhandledExceptionReport> told = [];
        _session.Application.UnhandledException += e =>
        {
            told.Add(e);
            e.Handled = true;
        };
        bool broken = false;
        using var tray = new TrayIcon(_icon, "Junction")
        {
            Activated = () => throw new InvalidOperationException("click"),
            Menu = () => broken ? throw new InvalidOperationException("menu")
                : [new() { Label = "Fail", Action = () => throw new InvalidOperationException("item") }],
        };

        Shown.Press("Fail");
        _session.PumpFrame();
        Shown.Click();
        _session.PumpFrame();
        Assert.Equal([("item", UnhandledExceptionSource.PostedWork), ("click", UnhandledExceptionSource.PostedWork)],
            told.Select(t => (t.Exception.Message, t.Source)));

        // The menu's own function, which the system calls: told at once, and the last menu shows.
        broken = true;
        Assert.Equal("Fail", Assert.Single(Shown.OpenMenu()).Label);
        Assert.Equal(("menu", UnhandledExceptionSource.EventHandler), (told[2].Exception.Message, told[2].Source));
    }

    [Fact]
    public void AfterDispose_APressThatWasOnItsWay_RunsNothingMore()
    {
        int ran = 0;
        var tray = new TrayIcon(_icon, "Junction") { Activated = () => ran++ };
        var icon = Shown;
        tray.Dispose();
        icon.Click();
        _session.PumpFrame();
        Assert.Equal(0, ran);
    }

    [Fact]
    public void DisposedByItsOwnMenuFunction_TheIconGoesOnceTheSystemIsDoneWithIt()
    {
        TrayIcon tray = null!;
        tray = new TrayIcon(_icon, "Junction") { Menu = () => { tray.Dispose(); return [new() { Label = "Quit" }]; } };
        Assert.Equal("Quit", Assert.Single(Shown.OpenMenu()).Label);
        Assert.Single(_session.TrayIcons);
        _session.PumpFrame();
        Assert.Empty(_session.TrayIcons);
    }

    [Fact]
    public void WithoutATray_TheIconShowsNowhere_UntilThereIsOne()
    {
        _session.TrayIsSupported = false;
        Assert.False(TrayIcon.IsSupported);
        using var tray = new TrayIcon(_icon, "Junction");
        Assert.Empty(_session.TrayIcons);

        _session.TrayIsSupported = true;
        Assert.Equal("Junction", Shown.Tooltip);
    }

    [Fact]
    public void ThePicture_IsFittedInASquare_WithItsColoursInOrder()
    {
        using var tray = new TrayIcon(_icon, "Junction");
        var picture = Shown.Picture(16)!;
        Assert.Equal((16, 16, 16 * 16 * 4), (picture.Width, picture.Height, picture.Pixels.Length));

        (byte, byte, byte, byte) At(int x, int y)
        {
            int i = (y * 16 + x) * 4;
            return (picture.Pixels[i], picture.Pixels[i + 1], picture.Pixels[i + 2], picture.Pixels[i + 3]);
        }
        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)0), At(3, 1));   // above it
        Assert.Equal(((byte)255, (byte)0, (byte)0, (byte)255), At(2, 8));
        Assert.Equal(((byte)0, (byte)255, (byte)0, (byte)255), At(13, 8));
        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)0), At(3, 14));   // below it

        tray.SetIcon(_icon + ".missing");
        Assert.Null(Shown.Picture(16));
        Assert.Equal(1, Shown.PictureChanges);
        Assert.Null(TrayIconFrom(typeof(TrayIconTests).Assembly.Location));   // not a picture
    }

    private HultUI.Core.Platform.TrayPicture? TrayIconFrom(string path)
    {
        using var tray = new TrayIcon(path, "Other");
        return _session.TrayIcons[^1].Picture(16);
    }
}
