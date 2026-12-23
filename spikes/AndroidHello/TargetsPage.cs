using System.Diagnostics;
using System.Globalization;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Log = Android.Util.Log;
// Android's implicit usings bring Android.App and Android.Widget, which clash with these.
using Application = HultUI.Application;
using Button = HultUI.Core.Builders.Button;
using RadioButton = HultUI.Core.Builders.RadioButton;
using Slider = HultUI.Core.Builders.Slider;

namespace AndroidHello;

/// <summary>
/// Plan 25 step 2.6 (<c>-e sample targets</c>): the small controls, to press with a finger just outside their
/// drawn box. A finger covers a whole 24 × 24, so the page says where each press landed: how far outside
/// the box, and what took it. A control is ticked off once a press from outside worked, and a press in a
/// control's frame that nothing took is a fault, in red. scripts/targets-check.ps1 does it on the emulator.
/// </summary>
internal sealed class TargetsPage
{
    private const float MinTarget = 24f;
    private static readonly Color Good = Color.FromHex("#15803D"), Bad = Color.FromHex("#B91C1C"), Frame = Color.FromHex("#9333EA");

    private readonly List<(string Name, Func<Element?> Element)> _controls = [];
    private readonly SortedDictionary<int, string> _fromOutside = [];
    private readonly TextElement _status = Text.New("Press a control at its edge.").FontSize(18f).FontWeight(FontWeight.SemiBold).Height(52);
    private readonly TextElement _done = Text.New("").FontSize(14f).Height(60);
    private TabsElement _tabs = null!;
    private PointerDownEvent? _taken;

    public static void Run(Stopwatch clock)
    {
        using var app = new Application("HultUI small targets", 400, 800);
        var page = new TargetsPage();
        app.SetRoot(page.Build());
        var window = app.PrimaryWindow;
        using var report = new Timer(_ => Application.InvokeOnMainThread(() =>
        {
            Info($"display scale {window.DisplayScale.ToString(CultureInfo.InvariantCulture)}, {window.LayoutWidth:0} x {window.LayoutHeight:0} DIP");
            foreach (var (name, element) in page._controls)
                if (element() is { } e) Info($"geometry {name}: {Dims(e.WindowBorderBox)}");
        }), null, 2000, Timeout.Infinite);
        Info($"targets sample made at {clock.ElapsedMilliseconds} ms");
        app.Run();
    }

    private Element Build()
    {
        var checkbox = Checkbox.New(false).OnCheckedChanged(on => Info($"checkbox {on}"));
        var toggle = ToggleSwitch.New().OnToggled(on => Info($"switch {on}"));
        var radio = RadioButton.New("one", true).OnRadioChanged(on => Info($"radio button {on}"));
        var other = RadioButton.New("one").OnRadioChanged(on => Info($"other radio button {on}"));
        var slider = Slider.New(30).OnValueChanged(v => Info($"slider {v:0}"));
        Watch("checkbox", checkbox);
        Watch("switch", toggle);
        Watch("radio button", radio);
        Watch("other radio button", other);
        Watch("slider", slider);

        // The tabs stay when they are closed, to be pressed again.
        _tabs = Tabs.New().ShowCloseButtons()
            .Tab(new TabItem { Label = "First", Content = Panel, OnClose = () => Info("closed First") })
            .Tab(new TabItem { Label = "Second", Content = Panel, OnClose = () => Info("closed Second") });
        // The first thing in the tabs that asks for a larger area is the first tab's close button.
        _controls.Add(("tab's close button", () => First(_tabs, e => e.ExtendsHitArea)));
        _tabs.OnPointerDown(e =>
        {
            for (Element? hit = e.Target; hit is not null && !ReferenceEquals(hit, _tabs); hit = hit.Parent)
                if (hit.ExtendsHitArea) { Took("tab's close button", hit, e); return; }
            Took("tab", e.Target, e);
        });

        var panes = new Panes(this).Mount().FlexShrink(0);
        _controls.Add(("splitter", () => First(panes, e => e is SplitterHandleElement)));

        // A neighbour keeps its own box: a press on the button's edge is the button's.
        var beside = Checkbox.New(false).OnCheckedChanged(on => Info($"checkbox beside the button {on}"));
        var button = Button.New("Button").OnClick(_ => Info("button clicked"));
        Watch("checkbox beside the button", beside);
        button.OnPointerDown(e => Took("button", button, e));

        var root = Flex.Column(gap: 12).Padding(16).Children(
            Text.New("Small targets").FontSize(22f).FontWeight(FontWeight.Bold).FlexShrink(0),
            Text.New("Press just outside a control, inside its frame. Drag the slider and the splitter from there too.")
                .FontSize(14f).FlexShrink(0),
            _status.FlexShrink(0),
            Flex.Row(gap: 28).AlignItems(AlignItems.Center).FlexShrink(0)
                .Children(Framed(checkbox), Framed(toggle), Framed(radio), Framed(other)),
            Framed(slider).AlignItems(AlignItems.Stretch),
            _tabs.Height(64).FlexGrow(0).FlexShrink(0),
            panes,
            Flex.Row(gap: 1).AlignItems(AlignItems.Center).FlexShrink(0).Children(beside, button),
            _done.FlexShrink(0));
        // Last on the way up: a press that no control reported.
        root.OnPointerDown(e =>
        {
            if (!ReferenceEquals(_taken, e)) Missed(e);
            _taken = null;
        });
        ShowDone();
        return root;

        static Element Panel() => Text.New("Close a tab by the × in it.").FontSize(14f);

        static BoxElement Framed(Element control) => Box.New().MinWidth(MinTarget).MinHeight(MinTarget).FlexShrink(0)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center).Outline(1f, Frame).Children(control);
    }

    private void Watch(string name, Element control)
    {
        _controls.Add((name, () => control));
        control.OnPointerDown(e => Took(name, control, e));
    }

    private static Element? First(Element under, Func<Element, bool> isIt)
    {
        foreach (var child in under.Children)
            if ((isIt(child) ? child : First(child, isIt)) is { } found) return found;
        return null;
    }

    /// <summary>Two panes and the splitter between them, built again as it moves.</summary>
    private sealed class Panes : Component
    {
        private readonly TargetsPage _page;
        private readonly PaneSplitter _splitter;

        public Panes(TargetsPage page)
        {
            _page = page;
            _splitter = new PaneSplitter(MarkDirty, () => Info($"splitter {_splitter!.Size:0}"), 60, 260, 150);
        }

        public override Element Build()
        {
            var handle = _splitter.Handle();
            handle.OnPointerDown(e => _page.Took("splitter", e.CurrentTarget, e));
            var row = Flex.Row().Height(80).AlignItems(AlignItems.Stretch).Children(
                Box.New().Background(Color.FromHex("#DBEAFE")).Width(_splitter.Size).FlexShrink(0), handle,
                Box.New().Background(Color.FromHex("#FEF3C7")).FlexGrow(1));
            _splitter.AttachDrag(row);
            return row;
        }
    }

    private void Took(string name, Element element, PointerDownEvent e)
    {
        _taken = e;
        float outside = Outside(element.WindowBorderBox, e.Position);
        if (outside > MinTarget)   // a tap picks a splitter up, and the next one, anywhere, puts it down
        {
            Show($"{Capital(name)}: put down.", null);
            return;
        }
        Show($"{Capital(name)}: {(outside > 0 ? $"{Px(outside)} px outside it, and it took the press" : "pressed on it")}.", outside > 0 ? Good : null);
        Info($"press {e.PointerType}: {name}, {Px(outside)} outside");
        int at = _controls.FindIndex(c => c.Name == name);
        if (outside <= 0 || at < 0 || !_fromOutside.TryAdd(at, name)) return;
        ShowDone();
    }

    private void Missed(PointerDownEvent e)
    {
        var (name, box, distance) = _controls.Where(c => c.Element() is not null)
            .Select(c => (c.Name, Box: c.Element()!.WindowBorderBox)).Select(c => (c.Name, c.Box, Outside: Outside(c.Box, e.Position)))
            .MinBy(c => c.Outside);
        float x = Math.Max(0, (MinTarget - box.Width) / 2), y = Math.Max(0, (MinTarget - box.Height) / 2);
        bool fault = new Rect(box.X - x, box.Y - y, box.Width + 2 * x, box.Height + 2 * y).Contains(e.Position);
        Show(fault ? $"FAULT: {Px(distance)} px outside the {name}, and it did not take the press."
            : $"Nothing there. The {name} is {Px(distance)} px away.", fault ? Bad : null);
        Info($"press {e.PointerType}: {(fault ? "FAULT" : "nothing")}, {Px(distance)} from the {name}");
    }

    private void Show(string text, Color? color)
    {
        _status.Content = text;
        _status.Inherited.TextColor = color;
        _status.MarkStyleDirty();
    }

    private void ShowDone() => _done.Content = _fromOutside.Count == _controls.Count
        ? "All done: every control took a press from outside."
        : "Left: " + string.Join(", ", _controls.Where((_, i) => !_fromOutside.ContainsKey(i)).Select(c => c.Name)) + ".";

    private static float Outside(Rect box, Point p)
    {
        float dx = Math.Max(0, Math.Max(box.X - p.X, p.X - box.Right)), dy = Math.Max(0, Math.Max(box.Y - p.Y, p.Y - box.Bottom));
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static string Capital(string name) => char.ToUpperInvariant(name[0]) + name[1..];
    private static string Px(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    private static string Dims(Rect r) => FormattableString.Invariant($"{r.X:0.##},{r.Y:0.##},{r.Width:0.##},{r.Height:0.##}");
    private static void Info(string message) => Log.Info(HelloApp.Tag, message);
}
