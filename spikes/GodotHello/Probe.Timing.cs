using System.Diagnostics;
using Godot;

namespace GodotHello;

public partial class Probe
{
    // What a frame costs with the whole UI drawn again and handed over, against the same frame with the UI left alone.
    // The three kinds of block take turns, so a drift of the machine falls on all of them.
    private async Task Upload()
    {
        Main.Still = true;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        if (Main.Arg("ui") is { } size)
        {
            // The same page at another size, as the stretch mode would give it. Larger than the window is fine: the
            // drawing and the upload are the same, only what the graphics card puts on the screen is less.
            var wh = size.Split('x').Select(int.Parse).ToArray();
            Main.Ui.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            Main.Ui.Size = new Vector2(1280, 720);
            Main.Ui.Scale = Vector2.One * (wh[0] / 1280f);
        }
        string change = Main.Arg("change") ?? "list";
        int step = 0;
        for (int i = 0; i < 120; i++) { Change(); await Frames(1); }
        var p = Main.Ui.Platform;
        List<double> idle = [], drawn = [], uploaded = [], draw = [], call = [], sent = [], changed = [];
        for (int round = 0; round < 6; round++)
        {
            await Block(false, false, idle);
            await Block(true, false, drawn);
            await Block(true, true, uploaded);
        }
        HultUIHost.SkipUpload = false;
        if (p.Painter is { } painter)
        {
            // How long the card paints. At 60 frames a second, so that it is not still busy with Godot's last frame.
            Engine.MaxFps = 60;
            CardSurface.WaitForPaint = true;
            List<double> painted = [], copied = [], asked = [];
            for (int i = 0; i < 150; i++) { Change(); await Frames(1); if (i < 30) continue; painted.Add(painter.LastSubmitMs); if (painter.CopyMs() is { } ms) copied.Add(ms); }
            CardSurface.WaitForPaint = false;
            for (int i = 0; i < 60; i++)
            {
                Change();
                await Frames(1);
                long from = Stopwatch.GetTimestamp();
                p.AlphaAt(100 + i, 100);
                asked.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            }
            GD.Print($"RESULT Godot's copy, on the card: {(copied.Count > 0 ? Median(copied) : -1):0.000} ms ({copied.Count} frames); reading one pixel back: {Median(asked):0.00} (p95 {At(asked, 0.95):0.00}) ms");
            GD.Print($"RESULT handed over and waited for: {Median(painted):0.00} (p95 {At(painted, 0.95):0.00}) ms; card memory {Direct3DSurface.MemoryInUse():0} MB");
        }
        double a = Median(idle), b = Median(drawn), c = Median(uploaded);
        GD.Print($"RESULT upload {p.PixelWidth}x{p.PixelHeight} {Main.Ui.RouteInUse} {RenderingServer.GetCurrentRenderingDriverName()}, {change} changing: "
            + $"draw {Median(draw):0.00} (p95 {At(draw, 0.95):0.00}) ms, upload call {Median(call):0.00} (p95 {At(call, 0.95):0.00}) ms; "
            + $"frame idle {a:0.00}, drawn {b:0.00}, drawn and uploaded {c:0.00} ms; upload in all {c - b:0.00} ms, {Median(sent) / 1e6:0.0} MB");
        if (OpenGLCard.Shared is not null) GD.Print($"RESULT of that, changing contexts and back: {Median(changed):0.000} (p95 {At(changed, 0.95):0.000}) ms");
        Check("measured", uploaded.Count > 0);

        async Task Block(bool changing, bool upload, List<double> into)
        {
            HultUIHost.SkipUpload = !upload;
            await Frames(10);
            long last = Stopwatch.GetTimestamp();
            for (int i = 0; i < 100; i++)
            {
                if (changing) Change();
                await Frames(1);
                long now = Stopwatch.GetTimestamp();
                into.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
                if (!upload) continue;
                draw.Add(HultUIHost.LastFrameMs);
                changed.Add(OpenGLCard.LastChangeMs);
                call.Add(Main.Ui.LastUploadMs);
                sent.Add(Main.Ui.LastUploadBytes);
            }
        }

        void Change()
        {
            step++;
            if (change == "all") Main.Pages.Root.BackgroundColor = new HultUI.Core.Primitives.Color(0, 0, 0, (byte)(40 + step % 2));
            else Main.Pages.List.ScrollOffsetY += step % 1600 < 800 ? 3 : -3;
        }
    }

    // What appears for the first time: Skia makes its shaders for the graphics card as it meets them.
    private async Task First()
    {
        GD.Print("RESULT first frames: " + string.Join(", ", HultUIHost.FirstFrames.Select(ms => ms.ToString("0.0"))) + " ms");
        await Frames(120);
        for (int time = 1; time <= 3; time++)
        {
            HultUIHost.SlowestFrameMs = 0;
            await Click(Centre(Main.Pages.Quit));
            await Frames(60);
            double open = HultUIHost.SlowestFrameMs;
            await Click(new Vector2(640, 700));
            await Frames(60);
            GD.Print($"RESULT dialog opened, time {time}: slowest frame {open:0.0} ms");
        }
        Check("measured", Main.Pages.DialogAnswers == 3, Main.Pages.DialogAnswers);
    }

    // Vsync on, the 3D scene moving: are the frames as even while the list scrolls as while it stands still?
    private async Task Pace()
    {
        var list = Main.Pages.List;
        GD.Print($"screen {DisplayServer.ScreenGetRefreshRate(DisplayServer.WindowGetCurrentScreen()):0.0} Hz, vsync {DisplayServer.WindowGetVsyncMode()}");
        await Frames(120);
        var still = await Run(false);
        var scroll = await Run(true);
        GD.Print("RESULT pace still:     " + Line(still));
        GD.Print("RESULT pace scrolling: " + Line(scroll));
        Check("measured", list.ScrollOffsetY > 0, list.ScrollOffsetY);

        async Task<List<double>> Run(bool scrolling)
        {
            var times = new List<double>();
            int from = Main.Ui.Uploads;
            long last = Stopwatch.GetTimestamp();
            for (int i = 0; i < 900; i++)
            {
                if (scrolling) list.ScrollOffsetY += 5;
                await Frames(1);
                long now = Stopwatch.GetTimestamp();
                times.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
            }
            GD.Print($"     {(scrolling ? "scrolling" : "still")}: {Main.Ui.Uploads - from} uploads in {times.Count} frames");
            return times;
        }

        static string Line(List<double> t)
        {
            double m = Median(t);
            return $"median {m:0.00}, p95 {At(t, 0.95):0.00}, p99 {At(t, 0.99):0.00}, largest {t.Max():0.00} ms; {t.Count(x => x > m * 1.5)} of {t.Count} over 1.5 times the median";
        }
    }

    private static double Median(List<double> t) => At(t, 0.5);
    private static double At(List<double> t, double q)
    {
        var s = t.Order().ToArray();
        return s[(int)Math.Min(s.Length - 1, s.Length * q)];
    }
}
