using Aperture.Theme;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;

namespace Aperture;

/// <summary>
/// The pieces that every page shares and that a narrow window (<see cref="Halide.Narrow"/>) lays out
/// another way: a phone at a large font size, down to about 200 units wide. What stands in one row in a
/// wider window is several rows there, so nothing is off the screen or squeezed to nothing.
/// </summary>
public sealed partial class ApertureApp
{
    /// <summary>A page's top bar, 56 high; in a narrow window as high as a title of two lines
    /// needs.</summary>
    private static BoxElement PageBar()
    {
        var bar = Flex.Row(gap: Halide.S3).FlexShrink(0)
            .AlignItems(AlignItems.Center)
            .Padding(new Thickness(0, Halide.PageSide, 0, Halide.PageSide))
            .BorderColor(Halide.Border).BorderWidth(new Thickness(0, 0, 1, 0));
        if (Halide.Narrow) bar.MinHeight(Dimension.Px(56)).Padding(new Thickness(Halide.S1, Halide.PageSide));
        else bar.Height(56);
        return bar;
    }

    /// <summary>A page's title in its bar with a count beside it: under it in a narrow window, where
    /// the two in one row left nothing of the title.</summary>
    private static void AddBarTitle(BoxElement bar, string title, Element? count = null, bool oneLine = false)
    {
        var name = Text.New(title).FontSize(Halide.Narrow ? 16f : 18f).FontWeight(FontWeight.SemiBold)
            .TextColor(Halide.Text).AccessibleRole(AccessibilityRole.Heading);
        if (!Halide.Narrow)
        {
            if (oneLine) name.MaxLines(1).TextOverflow(TextOverflow.Ellipsis);
            bar.AddChild(name);
            if (count is not null) bar.AddChild(count);
            return;
        }
        var column = Flex.Column(gap: 2).FlexGrow(1).FlexShrink(1).MinWidth(Dimension.Px(0));
        column.AddChild(name.MaxLines(2).TextOverflow(TextOverflow.Ellipsis));
        if (count is not null) column.AddChild(count);
        bar.AddChild(column);
    }

    /// <summary>
    /// A bar with its chips in a strip of their own under it, swiped sideways: in the bar beside the
    /// title they ran off a phone's screen or were squeezed to nothing.
    /// </summary>
    private static Element BarOverChips(BoxElement bar, BoxElement chips, float side)
    {
        bar.BorderWidth(0f);
        var strip = ScrollView.Horizontal().FlexShrink(0).Height(44)
            .Padding(new Thickness(0, side, 0, side))
            .Children(chips);
        return Flex.Column(gap: 0).FlexShrink(0)
            .BorderColor(Halide.Border).BorderWidth(new Thickness(0, 0, 1, 0))
            .Children(bar, strip);
    }

    /// <summary>The row a <see cref="BarOverChips"/> strip holds.</summary>
    private static BoxElement ChipStripRow() =>
        Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center).FlexShrink(0);

    /// <summary>A row that goes on to a second line on a phone, rather than off the screen.</summary>
    private static T WrapsOnPhone<T>(T row) where T : BoxElement
    {
        if (Halide.Phone) row.Flex.Wrap = FlexWrap.Wrap;
        return row;
    }

    /// <summary>
    /// The verbs at the foot of a card or a dialog, held at its right end. In a narrow window they go on
    /// to more lines, each still at the right.
    /// </summary>
    private static BoxElement FootVerbs()
    {
        var verbs = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.FlexEnd);
        if (Halide.Narrow) verbs.Flex.Wrap = FlexWrap.Wrap;
        return verbs;
    }

    /// <summary>How high a dialog's card may be: most of the window's height. A dialog that reads it in
    /// its build follows the window as it is turned (<see cref="OnWindowResize"/>).</summary>
    private readonly Signal<float> _dialogRoom = new(0f);

    private void MeasureDialogRoom() => _dialogRoom.Value = MathF.Max(120f, _window.LayoutHeight * 0.92f);

    /// <summary>
    /// A dialog's card: what it says goes into <paramref name="words"/>, its verbs into the card itself,
    /// under them. On a phone the words scroll when the card would be higher than
    /// <paramref name="room"/> (<see cref="_dialogRoom"/>), so the verbs stay on the screen.
    /// </summary>
    private static BoxElement DialogCard(float room, out BoxElement words, float gap = Halide.S3)
    {
        var card = Flex.Column(gap: gap)
            .Padding(new Thickness(Halide.Narrow ? Halide.S4 : Halide.S5))
            .CornerRadius(Halide.Radius3)
            .Background(Halide.Float)
            .BorderColor(Halide.BorderStrong).BorderWidth(1f)
            .Width(Dimension.Percent(92)).MaxWidth(Dimension.Px(460));
        words = card;
        if (!Halide.Phone) return card;
        // Not in per cent: a dialog's card is measured in a box as high as the card is.
        card.MaxHeight(Dimension.Px(room));
        words = Flex.Column(gap: gap);
        card.AddChild(ScrollView.Vertical().FlexShrink(1).Children(words));
        return card;
    }

    /// <summary>
    /// One of a dialog's choices, as a radio button with what it means under its name:
    /// <paramref name="trailing"/> at its right end, or under the rest in a narrow window.
    /// </summary>
    private static Element ChoiceRow(string label, string what, string? trailing, bool chosen, Action choose,
        string automationId, string accessibleName, int whatLines = 1)
    {
        var dot = Box.New().Width(16f).Height(16f).CornerRadius(8f).FlexShrink(0)
            .BorderColor(chosen ? Halide.Accent : Halide.TextMuted).BorderWidth(1.5f)
            .JustifyContent(JustifyContent.Center).AlignItems(AlignItems.Center);
        if (chosen) dot.AddChild(Box.New().Width(8f).Height(8f).CornerRadius(4f).Background(Halide.Accent));

        var row = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center)
            .Padding(new Thickness(Halide.S2, Halide.S3, Halide.S2, Halide.S3))
            .CornerRadius(Halide.Radius1)
            .Cursor(CursorType.Pointer)
            .AccessibleRole(AccessibilityRole.RadioButton)
            .AccessibleName(accessibleName)
            .AccessibleSelected(chosen)
            .AutomationId(automationId);
        if (chosen) row.Background(Halide.Raised);
        row.AddChild(dot);
        var words = Flex.Column(gap: 2).FlexGrow(1).FlexShrink(1).MinWidth(Dimension.Px(0));
        words.AddChild(Ui.Line(label, 13f, Halide.Text));
        words.AddChild(Ui.Line(what, 11.5f, Halide.TextMuted).MaxLines(whatLines));
        row.AddChild(words);
        if (trailing is not null)
            (Halide.Narrow ? words : row).AddChild(Ui.Line(trailing, 12f, Halide.TextDim).FlexShrink(0));
        row.Pressable(choose);
        return row.HoverBg(Halide.Raised);
    }

    /// <summary>
    /// A row of a list: a picture and what it is about, then what stands at its right end (its state, its
    /// verbs). <paramref name="stacked"/>, those are a line of their own under it: beside the words they
    /// left them no width, and the last verbs were off the screen.
    /// </summary>
    private static BoxElement ListRowBox(bool stacked, out BoxElement about, out BoxElement ends)
    {
        var row = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center);
        about = ends = row;
        if (!stacked) return row;
        row = Flex.Column(gap: Halide.S2);
        about = Flex.Row(gap: Halide.S3).AlignItems(AlignItems.Center);
        ends = Flex.Row(gap: Halide.S2).AlignItems(AlignItems.Center);
        ends.Flex.Wrap = FlexWrap.Wrap;
        row.AddChild(about);
        row.AddChild(ends);
        return row;
    }

    /// <summary>
    /// The box at the top of a title's page: its picture, <see cref="HeroHeight"/> high, with the title
    /// and the verbs over it. <paramref name="picture"/> takes the picture and its scrims,
    /// <paramref name="words"/> what is over them, at the foot. On a phone the words can be taller than
    /// the picture, and they were cut off at its edges: there the box grows with them and the picture
    /// stays at its top.
    /// </summary>
    private BoxElement HeroBox(float side, out BoxElement picture, out BoxElement words)
    {
        var hero = Box.New().FlexShrink(0).AlignItems(AlignItems.Stretch);
        words = Flex.Row(gap: Halide.S5).AlignItems(AlignItems.FlexEnd);
        if (!Halide.Phone)
        {
            hero.Height(HeroHeight).Background(Halide.Raised);
            picture = hero;
            words.Padding(new Thickness(side)).Size(Dimension.Percent(100), Dimension.Percent(100));
            words.Position.Type = PositionType.Absolute;
            words.Position.Left = Dimension.Px(0);
            words.Position.Bottom = Dimension.Px(0);
            return hero;
        }
        hero.MinHeight(Dimension.Px(HeroHeight));
        picture = Box.New().AlignItems(AlignItems.Stretch).Background(Halide.Raised)
            .Width(Dimension.Percent(100)).Height(HeroHeight);
        picture.Position.Type = PositionType.Absolute;
        picture.Position.Left = Dimension.Px(0);
        picture.Position.Top = Dimension.Px(0);
        hero.AddChild(picture);
        // Clear of the Back button at the top when the words reach that far.
        words.Padding(new Thickness(Halide.S4 + 32f + Halide.S2, side, side, side))
            .MinHeight(Dimension.Px(HeroHeight));
        return hero;
    }

    /// <summary>
    /// A panel down the right-hand side of the player, <paramref name="width"/> wide, or as wide as a
    /// window that has less: wider than the window, its left side was off the screen.
    /// </summary>
    private static BoxElement PlayerPanel(float width)
    {
        var panel = Flex.Column(gap: 0)
            .Width(width).MaxWidth(Dimension.Percent(100))
            .Background(Halide.Surface)
            .BorderColor(Halide.Border).BorderWidth(new Thickness(0, 0, 0, 1));
        panel.Position.Type = PositionType.Absolute;
        panel.Position.Right = Dimension.Px(0);
        panel.Position.Top = Dimension.Px(0);
        panel.Box.Height = Dimension.Percent(100);
        panel.ZIndex(12);
        return panel;
    }
}
