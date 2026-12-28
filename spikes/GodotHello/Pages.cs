using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace GodotHello;

/// <summary>What the game shows: a settings page, an inventory of 1,000 rows, a dialog and a HUD strip. HultUI only.</summary>
public sealed class Pages
{
    private static readonly Color Panel = new(20, 24, 32, 216);
    private readonly TextElement _status = Text.New("Nothing done yet").FontSize(13f).MaxLines(1);

    public VirtualListElement<int> List { get; private set; } = null!;
    public TextInputElement Name { get; private set; } = null!;
    public ButtonElement Quit { get; private set; } = null!;
    public ButtonElement First { get; private set; } = null!;
    public SliderElement Volume { get; private set; } = null!;
    public TextElement Fps { get; } = Text.New("").FontSize(13f).MaxLines(1);
    public BoxElement Root { get; private set; } = null!;
    public int Clicks { get; private set; }
    public bool? DialogAnswer { get; private set; }
    public int DialogAnswers { get; private set; }
    public int DialogThread { get; private set; }
    public string Status => _status.Content;

    public Element Build(HultUIControl control)
    {
        First = Button.New("Apply").OnClick(_ => { Clicks++; _status.Content = $"Applied {Clicks} times"; });
        Quit = Button.New("Quit game", ButtonVariant.Danger).OnClick(async _ =>
        {
            DialogAnswer = await Dialog.Confirm(control.Window, "Quit the game?", "What you have not saved is lost.", "Quit", "Stay", destructive: true);
            DialogAnswers++;
            DialogThread = Environment.CurrentManagedThreadId;
            _status.Content = DialogAnswer == true ? "Would quit" : "Stayed";
        });
        Name = TextInput.New("").PlaceholderText("Player name").Width(260).Height(34);
        Volume = Slider.New(70).Width(260).OnValueChanged(v => _status.Content = $"Volume {v:0}");

        List = VirtualListElement<int>.New()
            .ItemHeight(36)
            .Items(Enumerable.Range(0, 1000).ToList())
            .RenderWith(Row)
            .AccessibleItemLabel(i => $"Item {i}")
            .FlexGrow(1);

        // The root fills the screen and draws nothing: the game shows, and takes the clicks, between the panels.
        return Root = Flex.Row(gap: 0).Width(Dimension.Percent(100)).Height(Dimension.Percent(100))
            .Padding(24).JustifyContent(JustifyContent.SpaceBetween).AlignItems(AlignItems.FlexStart).Children(
                Card(320, null).Children(
                    Title("Settings"),
                    Label("Name"), Name,
                    Label("Volume"), Volume,
                    Label("Quality"), Dropdown.New(["Low", "Medium", "High"], 2).Width(260),
                    ToggleSwitch.New(true, "Subtitles"),
                    Checkbox.New(false, "Invert the camera"),
                    Flex.Row(gap: 8).Children(First, Quit),
                    _status, Fps),
                Card(420, 560).Children(Title("Inventory, 1,000 rows"), List));
    }

    private static BoxElement Card(float width, float? height)
    {
        var card = Flex.Column(gap: 10).Width(width).Padding(18).CornerRadius(12).Background(Panel)
            .BorderColor(new Color(255, 255, 255, 40)).BorderWidth(1).BoxShadow(0, 10, 30, new Color(0, 0, 0, 120));
        return height is { } h ? card.Height(h) : card;
    }

    private static Element Title(string text) => Text.New(text).FontSize(20f).FontWeight(FontWeight.Bold);
    private static Element Label(string text) => Text.New(text).FontSize(12f).TextColor(new Color(163, 177, 196));

    private static Element Row(int i) =>
        Flex.Row(gap: 10).Padding(new Thickness(6, 10)).AlignItems(AlignItems.Center)
            .Background(i % 2 == 0 ? Color.Transparent : new Color(255, 255, 255, 12)).Children(
                Box.New().Width(22).Height(22).CornerRadius(5).Background(new Color((byte)(80 + i * 37 % 150), (byte)(90 + i * 53 % 140), (byte)(110 + i * 71 % 130))),
                Text.New($"Item {i}: a sword and {i * 7 % 90} arrows").FontSize(14f).MaxLines(1).FlexGrow(1),
                Text.New($"{i * 13 % 400} g").FontSize(12f).TextColor(new Color(163, 177, 196)));
}
