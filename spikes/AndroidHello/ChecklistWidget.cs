using Android.Content;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Widgets;
using HultUI.Platform.Android;
using SkiaSharp;
using Application = HultUI.Application;
using Button = HultUI.Core.Builders.Button;
using Text = HultUI.Core.Builders.Text;
using Log = Android.Util.Log;

namespace AndroidHello;

/// <summary>
/// The widgets build's check (docs/design/WIDGETS.md §8): a widget made with HultUI's API, not by hand
/// as <see cref="HelloWidget"/> is. A count with a +1 button, three items with ticks, a bar and a
/// poster drawn with Skia, in three sizes. Its state is a file in the app's folder, so the app and a
/// receiver with the app closed share it. Logs go under <see cref="HelloApp.Tag"/> as "checklist: …".
/// </summary>
public sealed class ChecklistWidget : WidgetContent
{
    private static WidgetImage? s_poster;

    // Each height is what its tree needs, measured on One UI (S25), whose text is a little taller than
    // the Pixel launcher's: the root's 24 dp of padding, the title row 22 dp, the count 19 dp, a row of
    // buttons or a check 40 dp, the poster's row 48 dp. A size that claims less is cut off at the bottom:
    // the large tree claimed 190 dp, and One UI's 2 × 2 (194 dp) cut its last row.
    public override IReadOnlyList<WidgetSize> Sizes => [new(110, 65), new(120, 110), new(120, 235)];

    public override WidgetNode Build(WidgetSize size)
    {
        var state = ChecklistState.Read();
        int done = state.Done.Count(d => d);
        var parts = new List<WidgetNode>
        {
            // A spacer between the title and a count at the row's end.
            Widget.Row(
                Widget.Text("HultUI checklist").Style(WidgetTextStyle.Title),
                Widget.Spacer(),
                Widget.Text($"{done}/{state.Done.Length}").Style(WidgetTextStyle.Caption).Color(WidgetColor.Accent)),
            Widget.Text($"Count {state.Count}, {done} of {state.Done.Length} done").Color(WidgetColor.Muted),
        };
        if (size.Height >= 110)
            parts.Add(Widget.Row(
                    Widget.Button("+1", WidgetAction.Background("add")).Description("Add one"),
                    Widget.Check(ChecklistState.Items[0], state.Done[0], WidgetAction.Background("toggle", "0")))
                .Align(WidgetAlign.Center));
        if (size.Height >= 235)
        {
            for (int i = 1; i < state.Done.Length; i++)
                parts.Add(Widget.Check(ChecklistState.Items[i], state.Done[i], WidgetAction.Background("toggle", $"{i}")));
            // A stack: a caption centred on the poster.
            parts.Add(Widget.Row(
                    Widget.Stack(
                            Widget.Image(Poster(), WidgetImageSize.Thumbnail).Description("A poster"),
                            Widget.Text("UI").Style(WidgetTextStyle.Caption).Color(WidgetColor.OnAccent))
                        .Align(WidgetAlign.Center),
                    Widget.Progress((double)done / state.Done.Length).Padding(8))
                .Align(WidgetAlign.Center));
        }
        return Widget.Column(parts).OnTap(WidgetAction.Open("list", "from-widget"));
    }

    /// <summary>With no HultUI app listening: the same change the app makes.</summary>
    public override Task OnAction(WidgetPress press)
    {
        Log.Info(HelloApp.Tag, $"checklist: OnAction {press.Name} {press.Argument} checked {press.Checked}");
        ChecklistState.Apply(press);
        return Task.CompletedTask;
    }

    /// <summary>A poster drawn with Skia once per process, encoded as PNG.</summary>
    private static WidgetImage Poster()
    {
        if (s_poster is { } known) return known;
        var info = new SKImageInfo(192, 288);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(192, 288), [new SKColor(0x4F, 0x46, 0xE5), new SKColor(0xDB, 0x27, 0x77)], SKShaderTileMode.Clamp) };
        canvas.DrawRect(0, 0, 192, 288, paint);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return s_poster = WidgetImage.FromEncoded(png.AsSpan());
    }
}

/// <summary>The checklist's receiver: one line, as an app's would be. Exported only so the check script's
/// shell can send it the update (a real app's is not).</summary>
[BroadcastReceiver(Label = "HultUI checklist", Exported = true, Name = "org.hultui.spike.ChecklistWidgetReceiver")]
[IntentFilter(["android.appwidget.action.APPWIDGET_UPDATE"])]
[MetaData("android.appwidget.provider", Resource = "@xml/checklist_widget")]
public sealed class ChecklistWidgetReceiver : HultUIWidget<ChecklistWidget>;

/// <summary>The checklist's state: "count d0 d1 d2" in files/checklist.txt.</summary>
internal sealed record ChecklistState(int Count, bool[] Done)
{
    public static readonly string[] Items = ["Walk", "Read", "Stretch"];
    private static readonly Lock s_gate = new();

    private static string PathOf() => Path.Combine(Android.App.Application.Context.FilesDir!.AbsolutePath, "checklist.txt");

    public static ChecklistState Read()
    {
        lock (s_gate)
        {
            string[] parts = File.Exists(PathOf()) ? File.ReadAllText(PathOf()).Split(' ') : [];
            int count = parts.Length > 0 && int.TryParse(parts[0], out int c) ? c : 0;
            return new(count, [.. Enumerable.Range(0, Items.Length).Select(i => parts.Length > i + 1 && parts[i + 1] == "1")]);
        }
    }

    /// <summary>A press's change: +1, or an item ticked or not.</summary>
    public static void Apply(WidgetPress press)
    {
        lock (s_gate)
        {
            var state = Read();
            var done = state.Done.ToArray();
            int count = state.Count;
            if (press.Name == "add") count++;
            else if (press.Name == "toggle" && int.TryParse(press.Argument, out int i) && i >= 0 && i < done.Length)
                done[i] = press.Checked ?? !done[i];
            File.WriteAllText(PathOf(), $"{count} {string.Join(' ', done.Select(d => d ? "1" : "0"))}");
        }
    }

    /// <summary>The "widgets" sample (<c>-e sample widgets</c>): the app's own page, listening to
    /// <c>Widgets.Pressed</c> and <c>Widgets.Opened</c>, so a press with it open takes the app's path.</summary>
    public static void RunApp()
    {
        using var app = new Application("Checklist", 400, 800);
        var status = Text.New(Describe()).FontSize(14f);
        void OnPressed(WidgetPress press)
        {
            Log.Info(HelloApp.Tag, $"checklist: Pressed in the app {press.Name} {press.Argument} checked {press.Checked}, thread {Environment.CurrentManagedThreadId}");
            Apply(press);
            status.Content = Describe();
            Widgets.Update<ChecklistWidget>();
        }
        void OnOpened(WidgetPress press)
        {
            Log.Info(HelloApp.Tag, $"checklist: Opened {press.Widget.Name} {press.Name} {press.Argument}");
            status.Content = $"Opened from {press.Name}. " + Describe();
        }
        Widgets.Pressed += OnPressed;
        Widgets.Opened += OnOpened;
        app.SetRoot(Flex.Column(gap: 8).Padding(16).Children(
            status,
            Button.New("Add to home screen").OnClick(_ => Log.Info(HelloApp.Tag, $"checklist: RequestPin {Widgets.RequestPin<ChecklistWidget>()}")),
            Button.New("+1 in the app").OnClick(_ =>
            {
                Apply(new WidgetPress(typeof(ChecklistWidget), "add", null, null));
                status.Content = Describe();
                Widgets.Update<ChecklistWidget>();
            })));
        Log.Info(HelloApp.Tag, "checklist: app running, listening");
        app.Run();
        Widgets.Pressed -= OnPressed;
        Widgets.Opened -= OnOpened;
    }

    private static string Describe()
    {
        var state = Read();
        return $"Count {state.Count}; " + string.Join(", ", Items.Select((item, i) => $"{item} {(state.Done[i] ? "done" : "open")}"));
    }
}
