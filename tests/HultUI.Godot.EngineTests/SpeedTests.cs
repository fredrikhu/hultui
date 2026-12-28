using System.Diagnostics;
using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Button = HultUI.Core.Builders.Button;
using HColor = HultUI.Core.Primitives.Color;
using Slider = HultUI.Core.Builders.Slider;

namespace HultUI.Godot.EngineTests;

using Text = HultUI.Core.Builders.Text;

/// <summary>What a frame costs. Prints and checks nothing, and runs only when asked for: <c>run.py --filter Speed
/// --window</c>. The page is the one of the prototype (spikes/GodotHello), so the numbers compare.</summary>
public partial class SpeedTests : Stage
{
    private static readonly HColor Panel = new(20, 24, 32, 216);
    private VirtualListElement<int> _list = null!;
    private BoxElement _root = null!;
    private TextElement _status = null!;

    private Element Page()
    {
        _list = VirtualListElement<int>.New().ItemHeight(36).Items(Enumerable.Range(0, 1000).ToList()).RenderWith(Row).FlexGrow(1);
        return _root = Flex.Row(gap: 0).Width(Dimension.Percent(100)).Height(Dimension.Percent(100))
            .Padding(24).JustifyContent(JustifyContent.SpaceBetween).AlignItems(AlignItems.FlexStart).Children(
                Card(320, null).Children(
                    Text.New("Settings").FontSize(20f).FontWeight(FontWeight.Bold),
                    TextInput.New("").PlaceholderText("Player name").Width(260).Height(34),
                    Slider.New(70).Width(260), Dropdown.New(["Low", "Medium", "High"], 2).Width(260),
                    ToggleSwitch.New(true, "Subtitles"), Checkbox.New(false, "Invert the camera"),
                    Flex.Row(gap: 8).Children(Button.New("Apply"), Button.New("Quit game", ButtonVariant.Danger)),
                    _status = Text.New("Nothing done yet").FontSize(13f).MaxLines(1)),
                Card(420, 560).Children(Text.New("Inventory, 1,000 rows").FontSize(20f).FontWeight(FontWeight.Bold), _list));
    }

    private static BoxElement Card(float width, float? height)
    {
        var card = Flex.Column(gap: 10).Width(width).Padding(18).CornerRadius(12).Background(Panel)
            .BorderColor(new HColor(255, 255, 255, 40)).BorderWidth(1).BoxShadow(0, 10, 30, new HColor(0, 0, 0, 120));
        return height is { } h ? card.Height(h) : card;
    }

    private static Element Row(int i) =>
        Flex.Row(gap: 10).Padding(new Thickness(6, 10)).AlignItems(AlignItems.Center)
            .Background(i % 2 == 0 ? HColor.Transparent : new HColor(255, 255, 255, 12)).Children(
                Box.New().Width(22).Height(22).CornerRadius(5).Background(new HColor((byte)(80 + i * 37 % 150), (byte)(90 + i * 53 % 140), (byte)(110 + i * 71 % 130))),
                Text.New($"Item {i}: a sword and {i * 7 % 90} arrows").FontSize(14f).MaxLines(1).FlexGrow(1),
                Text.New($"{i * 13 % 400} g").FontSize(12f).TextColor(new HColor(163, 177, 196)));

    // Before the other: what is drawn for the first time may need shaders that are not made yet.
    [EngineTest(Window = true)]
    public async Task What_the_first_dialog_costs()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var ui = await Show(Page, new Rect2(0, 0, 1280, 720), c => c.Scale = Vector2.One * (1920 / 1280f / GetViewport().GetStretchTransform().X.Length()));
        await Still(ui);
        for (int i = 1; i <= 3; i++)
        {
            Application.InvokeOnMainThread(async () => await HultUI.Core.Dialogs.Dialog.Confirm(ui.Window!, "Quit?", "Really?", "Quit", "Stay"));
            List<double> took = [];
            for (long last = Stopwatch.GetTimestamp(); took.Count < 60;)
            {
                await Frames(1);
                long now = Stopwatch.GetTimestamp();
                took.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
            }
            GD.Print($"TESTS dialog {i}: the longest frames {string.Join(", ", took.OrderDescending().Take(4).Select(t => $"{t:0.0}"))} ms");
            await Press(Key.Escape);
            await Still(ui);
        }
        Engine.MaxFps = 120;
    }

    [EngineTest(Window = true)]
    public async Task What_a_frame_costs()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        foreach (int width in new[] { 1920, 3840 })
        {
            // Larger than the window is fine: the drawing and what is sent are the same.
            var ui = await Show(Page, new Rect2(0, 0, 1280, 720), c => c.Scale = Vector2.One * (width / 1280f / GetViewport().GetStretchTransform().X.Length()));
            int step = 0;
            var changes = new (string Name, Action Change)[]
            {
                ("one line of text", () => _status.Content = $"Applied {step} times"),
                ("a list scrolls", () => _list.ScrollOffsetY = 1000 + Math.Abs(step % 600 - 300) * 3),
                ("everything", () => _root.Background(new HColor(0, 0, 0, (byte)(40 + step % 2)))),
            };
            foreach (var (name, change) in changes)
            {
                for (int i = 0; i < 60; i++) { step++; change(); await Frames(1); }
                List<double> idle = [], busy = [];
                int sent = 0;
                // By turns, so a drift of the computer falls on both.
                for (int round = 0; round < 5; round++)
                {
                    await Frames(10);
                    await Time(idle, null);
                    int before = ui.Picture!.Uploads;
                    await Time(busy, change);
                    sent += ui.Picture.Uploads - before;
                }
                // Or it measured frames in which nothing changed.
                Check(sent >= busy.Count - 5, $"{name}: {sent} pictures sent in {busy.Count} frames");
                double a = Median(idle), b = Median(busy);
                GD.Print($"TESTS {ui.PlatformWindow!.PixelWidth}x{ui.PlatformWindow.PixelHeight}, {name}: {(ui.PlatformWindow.Card is null ? "in memory" : "on the card")}: {b - a:0.00} ms a frame (p95 {busy[busy.Count * 95 / 100] - a:0.00}) over the {a:0.00} of an idle one; "
                    + $"{ui.Picture!.LastBytes / 1e6:0.0} MB sent");
            }
            ui.QueueFree();
            await Frames(3);

            async Task Time(List<double> into, Action? change)
            {
                long last = Stopwatch.GetTimestamp();
                for (int i = 0; i < 60; i++)
                {
                    step++;
                    change?.Invoke();
                    await Frames(1);
                    long now = Stopwatch.GetTimestamp();
                    into.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                    last = now;
                }
            }
        }
        Engine.MaxFps = 120;

        static double Median(List<double> of) { of.Sort(); return of[of.Count / 2]; }
    }

    [EngineTest(Window = true)]
    public async Task What_panels_in_the_world_cost()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var camera = new Camera3D { Current = true };
        World.AddChild(camera);
        List<HultUIPanel3D> panels = [];
        TextElement status = null!;
        double none = (await Time(null)).Ms;
        foreach (int count in new[] { 1, 10, 50 })
        {
            while (panels.Count < count)
            {
                int i = panels.Count;
                panels.Add(await ShowPanel(() => Flex.Column(gap: 10).Padding(30).Children(
                        status = Text.New($"Panel {i}").FontSize(30f), Button.New("Open the door").Height(60), Slider.New(50).Width(400), Text.New("Nothing yet")),
                    count == 1 ? new Vector3(0, 0, -0.8f) : new Vector3(i % 10 - 4.5f, i / 10 - 2, -5), with: p => p.TransparentBackground = i % 2 == 0));
            }
            await Frames(60);
            var rest = await Time(null);
            int step = 0;
            var turning = await Time(() => camera.RotationDegrees = new Vector3(0, 3 * MathF.Sin(++step * 0.05f), 0));
            var changing = await Time(() => status.Content = $"Step {++step}");
            GD.Print($"TESTS {count} panels: {rest.Ms - none:0.000} ms a frame at rest ({rest.Bytes} bytes), {turning.Ms - none:0.000} while the player turns ({turning.Bytes} bytes), "
                + $"{changing.Ms - none:0.000} with a change in one; over the {none:0.000} without any");
        }
        Engine.MaxFps = 120;

        async Task<(double Ms, long Bytes)> Time(Action? change)
        {
            List<double> took = [];
            List<long> bytes = [];
            for (int i = 0; i < 400; i++)
            {
                long from = GC.GetAllocatedBytesForCurrentThread(), at = Stopwatch.GetTimestamp();
                change?.Invoke();
                await Frames(1);
                took.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
                bytes.Add(GC.GetAllocatedBytesForCurrentThread() - from);
            }
            took.Sort();
            bytes.Sort();
            return (took[200], bytes[200]);
        }
    }
}
