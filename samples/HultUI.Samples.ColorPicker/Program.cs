using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;

// Colour pickers: the field that opens a panel, one whose colour can be see-through, and the
// panel in place. The card changes with every colour on the way.

using var app = new Application("HultUI - Colour picker", 720, 620);
app.SetRoot(new ColorPage().Mount());
app.Run();

internal sealed partial class ColorPage : Component
{
    private static readonly Color Heading = Color.FromHex("#1E293B");
    private static readonly Color Muted = Color.FromHex("#64748B");

    [Reactive] public partial Color Accent { get; set; }
    [Reactive] public partial Color Tint { get; set; }
    [Reactive] public partial Color Page { get; set; }

    public ColorPage()
    {
        Accent = Color.FromHex("#1D4ED8");
        Tint = Color.FromHex("#F59E0B40");
        Page = Color.FromHex("#EEF2F7");
    }

    public override Element Build() =>
        ScrollView.Vertical().Height(Dimension.Percent(100)).Background(Page).Children(
            Flex.Row(gap: 48).Padding(32).AlignItems(AlignItems.FlexStart).Children(
                Flex.Column(gap: 24).Width(300).Children(
                    Text.New("Colour picker").FontSize(28f).FontWeight(FontWeight.Bold).TextColor(Heading),
                    Field.New("Accent", ColorPicker.New(Accent).Changed(c => Accent = c))
                        .Hint("Enter or a press outside keeps the colour, Escape puts the old one back."),
                    Field.New("Tint", ColorPicker.New(Tint).AllowAlpha().Changed(c => Tint = c))
                        .Hint("AllowAlpha: with a strip for how see-through it is."),
                    Field.New("Brand", ColorPicker.New(Color.FromHex("#4F46E5")).ReadOnly())
                        .Hint("Read-only: it can be reached and read."),
                    Card()),
                Flex.Column(gap: 8).Children(
                    Text.New("The page, with the panel in place").FontWeight(FontWeight.SemiBold).TextColor(Heading),
                    ColorPanel.New(Page).Changed(c => Page = c).AccessibleName("The page's colour"))));

    /// <summary>What the two colours are for.</summary>
    private Element Card() =>
        Box.New().Background(Color.White).CornerRadius(12).BorderColor(Accent).BorderWidth(2).Children(
            Flex.Column(gap: 6).Padding(16).Background(Tint).CornerRadius(10).Children(
                Text.New("A card").FontSize(18f).FontWeight(FontWeight.Bold).TextColor(Accent),
                Text.New($"Accent {Accent.ToHex()}, tint {Tint.ToHex()}").FontSize(12f).TextColor(Muted)));
}
