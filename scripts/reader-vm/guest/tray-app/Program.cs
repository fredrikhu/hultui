using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using SkiaSharp;

// An app that lives in the tray, for the reader VM: closing its window hides it, and the icon's click and menu
// bring it back. guest\tray-reference.ps1 is the same in Windows Forms.
static class App
{
    [STAThread]
    static void Main()
    {
        var icon = Path.Combine(Path.GetTempPath(), "tray-app.png");
        using (var bitmap = new SKBitmap(64, 64))
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = new SKColor(255, 140, 0), IsAntialias = true })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawCircle(32, 32, 30, paint);
            using var file = File.Create(icon);
            bitmap.Encode(file, SKEncodedImageFormat.Png, 100);
        }

        using var app = new Application("Tray sample", 700, 400) { ExitMode = ExitMode.OnQuit };
        var window = app.PrimaryWindow;
        window.SetRoot(Flex.Column().Padding(30).Gap(20).AlignItems(AlignItems.FlexStart).Children(
            Button.New("Fetch now").OnClick(_ => window.Progress += 0.2), Button.New("Settings")));
        window.CloseRequested += request => { request.Cancel(); window.Hide(); };
        window.Progress = 0.4;
        bool sound = true;
        using var tray = new TrayIcon(icon, "Tray sample, 3 changes")
        {
            Activated = window.Show,
            Menu = () =>
            [
                new() { Label = "Open window", Action = window.Show },
                new() { Label = "Nothing to send", IsDisabled = true },
                new() { Label = "Sound & light", IsChecked = sound, Action = () => sound = !sound },
                ContextMenuItem.Separator(),
                new() { Label = "Pause", Children = [new() { Label = "One hour" }, new() { Label = "All day" }] },
                ContextMenuItem.Separator(),
                new() { Label = "Quit", Action = app.Quit },
            ],
        };
        app.Run();
    }
}
