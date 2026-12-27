using System.Diagnostics;
using System.Globalization;
using System.Text;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Samples.Fluent;
using SkiaSharp;
using Label = HultUI.Core.Builders.Text;

namespace WasmHello;

/// <summary>A list of 10,000 rows, only the visible ones made: badge, label, detail.</summary>
internal static class ListPage
{
    private static readonly Color[] Badges =
        [Color.FromHex("#4F46E5"), Color.FromHex("#0EA5E9"), Color.FromHex("#10B981"), Color.FromHex("#F59E0B"), Color.FromHex("#EF4444")];

    public static Element Make()
    {
        var items = Enumerable.Range(0, 10_000).ToList();
        return Flex.Column().Background(Color.White).Children(
            Box.New().Padding(new Thickness(16, 20)).FlexShrink(0).Background(Color.FromHex("#4F46E5")).TextColor(Color.White)
                .Children(Label.New("10,000 rows").FontSize(22f).FontWeight(FontWeight.Bold)),
            VirtualListElement<int>.New().ItemHeight(48).Items(items).RenderWith(Row).FlexGrow(1));
    }

    private static Element Row(int i)
    {
        var stripe = i % 2 == 0 ? Color.Transparent : Color.FromHex("#F8FAFC");
        var row = Flex.Row(gap: 12).Padding(new Thickness(8, 16)).AlignItems(AlignItems.Center).Background(stripe).Children(
            Box.New().Width(64).Height(32).CornerRadius(6f).Background(Badges[i % Badges.Length]).TextColor(Color.White)
                .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center)
                .Children(Label.New($"#{i}").FontSize(12f).FontWeight(FontWeight.Bold)),
            Label.New($"Item number {i}, with a label of its own").FontSize(14f).FlexGrow(1),
            Label.New($"Row {i:N0}").FontSize(12f).TextColor(Color.FromHex("#94A3B8")));
        row.OnPointerEnter(_ => row.BackgroundColor = Color.FromHex("#EEF2FF"));
        row.OnPointerLeave(_ => row.BackgroundColor = stripe);
        return row;
    }
}

/// <summary>
/// The same work in the browser and on a desktop (spikes/WasmHello.Desktop), drawn in memory in both, so that the two differ only
/// in what runs the code. Medians, in milliseconds.
/// </summary>
internal static class Bench
{
    public static string Run(IReadOnlyList<SKTypeface> fonts)
    {
        var lines = new StringBuilder("{");
        void Add(string name, double ms) =>
            lines.Append(CultureInfo.InvariantCulture, $"{(lines.Length > 1 ? "," : "")}\"{name}\":{ms:0.###}");

        long start = Stopwatch.GetTimestamp();
        using (var app = Open(fonts, out _))
        {
            var fluent = new FluentApp(app, app.PrimaryWindow);
            app.SetRoot(fluent.Mount());
            app.RunFrame(TimeSpan.Zero);
            Add("fluentFirstFrame", Since(start));

            var pages = Enum.GetValues<HultUI.Samples.Fluent.Page>();
            var build = new List<double>();
            for (int round = 0; round < 9; round++)
            {
                foreach (var page in pages)
                {
                    if (page == fluent.Current) continue;
                    fluent.Current = page;
                    start = Stopwatch.GetTimestamp();
                    app.RunFrame(TimeSpan.FromSeconds(1));
                    // The first two rounds warm up.
                    if (round >= 2) build.Add(Since(start));
                }
            }
            Add("fluentPageSwitch", Median(build));
        }

        using (var app = Open(fonts, out var window))
        {
            app.SetRoot(ListPage.Make());
            app.RunFrame(TimeSpan.Zero);
            var frames = new List<double>();
            for (int i = 0; i < 360; i++)
            {
                window.Send(new InputEvent.MouseWheelInput(400, 400, 0, -1, KeyModifiers.None));
                start = Stopwatch.GetTimestamp();
                app.RunFrame(TimeSpan.FromMilliseconds(16));
                if (i >= 60) frames.Add(Since(start));
            }
            Add("listScrollFrame", Median(frames));

            var idle = new List<double>();
            for (int i = 0; i < 300; i++) app.RunFrame(TimeSpan.FromMilliseconds(16));
            for (int i = 0; i < 20; i++)
            {
                start = Stopwatch.GetTimestamp();
                for (int j = 0; j < 100; j++) app.RunFrame(TimeSpan.FromMilliseconds(16));
                idle.Add(Since(start) / 100);
            }
            Add("idleFrame", Median(idle));

            // Words not seen before, so each is shaped: per 1,000 of them.
            var measure = window.Surface.MeasureContext;
            var style = new ResolvedInheritedStyle { FontFamily = "sans-serif", FontSize = 14f };
            var text = new List<double>();
            for (int round = 0; round < 7; round++)
            {
                var words = Enumerable.Range(round * 1000, 1000).Select(i => $"w{i * 7919:x}q{i}").ToArray();
                start = Stopwatch.GetTimestamp();
                foreach (var word in words) measure.MeasureText(word, style, float.PositiveInfinity, 1);
                if (round >= 2) text.Add(Since(start));
            }
            Add("shape1000Words", Median(text));
        }
        return lines.Append('}').ToString();
    }

    private static Application Open(IReadOnlyList<SKTypeface> fonts, out BrowserWindow window)
    {
        var platform = new BrowserPlatform(fonts, inMemory: true) { Size = (1280, 800, 1f) };
        var app = new Application(platform, "bench", 1280, 800, WindowStyle.Borderless);
        window = platform.Window!;
        return app;
    }

    private static double Since(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    private static double Median(List<double> values)
    {
        values.Sort();
        return values[values.Count / 2];
    }
}
