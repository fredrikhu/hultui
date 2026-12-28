using Godot;
using HultUI.Core.Builders;

namespace GodotHello;

/// <summary>Drives the game from the command line (<c>-- --probe=name</c>), prints what it saw and quits.</summary>
public partial class Probe : Node
{
    public Main Main { get; init; } = null!;
    public string What { get; init; } = "";
    private int _failed;

    public override async void _Ready()
    {
        try
        {
            if (Main.Arg("check") is not null) OpenGLCard.CheckState = true;
            if (Main.Arg("prepare") is not null) await PrepareFirst();
            // The window, the first layout and the first upload.
            await Frames(10);
            GD.Print($"runtime {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; Godot {Engine.GetVersionInfo()["string"]}; "
                + $"{RenderingServer.GetCurrentRenderingMethod()} on {RenderingServer.GetCurrentRenderingDriverName()}; display {DisplayServer.GetName()}; "
                + $"window {GetWindow().Size}; hdr2d {GetViewport().UseHdr2D}; route {Main.Ui.RouteInUse}; "
                + $"ui {Main.Ui.Platform.PixelWidth}x{Main.Ui.Platform.PixelHeight} at {Main.Ui.Platform.DisplayScale:0.###}");
            if (OpenGLCard.Shared is { } card) GD.Print($"     {card.About}");
            switch (What)
            {
                case "selftest": await SelfTest(); break;
                case "picture": await Picture(); break;
                case "upload": await Upload(); break;
                case "pace": await Pace(); break;
                case "first": await First(); break;
                case "icu": await Icu(); break;
                case "undisturbed": await Undisturbed(); break;
                case "windows": await TwoWindows(); break;
                case "change": await ContextChange(); break;
                default: throw new ArgumentException($"No probe called {What}.");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(e.ToString());
            _failed++;
        }
        if (Direct3DSurface.ValidationMessages(Main.Arg("fault") is not null) is { } said)
        {
            foreach (var kind in said.GroupBy(m => m)) GD.Print($"     {kind.Count()} times {kind.Key}");
            Check("Direct3D has no complaint", !said.Any(m => m.StartsWith("error") || m.StartsWith("corruption")), said.Count);
        }
        if (OpenGLCard.Shared?.Messages(Main.Arg("fault") is not null) is { } heard)
        {
            foreach (var kind in heard.GroupBy(m => m)) GD.Print($"     {kind.Count()} times {kind.Key}");
            Check("OpenGL has no complaint", !heard.Any(m => m.StartsWith("error") || m.StartsWith("undefined")), heard.Count);
        }
        if (OpenGLCard.CheckState && OpenGLCard.Shared is not null)
            Check("Godot's context is as Godot left it", OpenGLCard.Left.Count == 0, string.Join("; ", OpenGLCard.Left.Take(12)));
        GD.Print(_failed == 0 ? "PROBE OK" : $"PROBE FAILED ({_failed})");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    // Which ICU the game found, and what lines break like: a paragraph of Japanese has no spaces to break at.
    private async Task Icu()
    {
        var text = Text.New("東京の天気は晴れです。明日は雨が降るでしょう。").FontSize(16f);
        Main.Pages.Root.Children(Box.New().Width(120).Children(text));
        await Frames(20);
        GD.Print($"RESULT Japanese in a box 120 wide: {text.WindowBorderBox.Width:0} by {text.WindowBorderBox.Height:0}");
        if (File.Exists("/proc/self/maps"))
        {
            var loaded = File.ReadLines("/proc/self/maps").Where(l => l.Contains("libicu")).Select(l => l[l.LastIndexOf('/')..]).Distinct();
            GD.Print($"RESULT ICU loaded: {string.Join(" ", loaded)}");
        }
        Check("measured", text.WindowBorderBox.Height > 0);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Check(string what, bool ok, object? saw = null)
    {
        if (!ok) _failed++;
        GD.Print($"{(ok ? "ok  " : "FAIL")} {what}{(saw is null ? "" : $" [{saw}]")}");
    }
}
