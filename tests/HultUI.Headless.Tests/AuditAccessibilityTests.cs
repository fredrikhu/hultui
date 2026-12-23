using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <see cref="HeadlessWindow.AuditAccessibility"/>: each rule finds a fault planted for it, and says nothing
/// of the same page without it. The built-in controls are <see cref="AccessibilityGalleryTests"/>.
/// </summary>
public class AuditAccessibilityTests
{
    private static readonly Color Grey = new(0x99, 0x99, 0x99);   // 2.84 to 1 on white

    private static HeadlessSession Show(Element content, float scale = 1, Theme? theme = null, int height = 240)
    {
        var session = HeadlessSession.Create(320, height, scale);
        session.Application.Theme = theme ?? Theme.Light;
        session.Window.SetRoot(Box.New().Padding(24).Width(320).Height(height).AlignItems(AlignItems.FlexStart).Children(content));
        session.PumpFrames(3);
        return session;
    }

    private static IReadOnlyList<AccessibilityFinding> Audit(Element content, float scale = 1, Theme? theme = null)
    {
        using var session = Show(content, scale, theme);
        return session.Window.AuditAccessibility();
    }

    /// <summary>The one finding on a page with the fault, once the page without it has none at all.</summary>
    private static AccessibilityFinding Finds(AccessibilityRule rule, Element with, Element without, float scale = 1, Theme? theme = null)
    {
        Assert.Empty(Audit(without, scale, theme));
        var found = Assert.Single(Audit(with, scale, theme));
        Assert.Equal(rule, found.Rule);
        return found;
    }

    private static CanvasElement Icon(Color color) => Canvas.New(c => c.DrawRect(new Rect(4, 4, 8, 8), color)).Width(16).Height(16);

    private static Element Pair(float gap) => Flex.Row(gap: gap).Children(Small("Left"), Small("Right"));

    private static BoxElement Small(string name) => Focusable(Box.New().Width(16).Height(16).Background(Color.Black).OnClick(_ => { }).AccessibleName(name));

    private static BoxElement Focusable(BoxElement box)
    {
        box.IsFocusable = true;
        return box;
    }

    // ── Name ──

    [Fact]
    public void AnIconButtonWithoutAName()
    {
        ButtonElement Make() => Button.New(ButtonVariant.Secondary).Children(Icon(Color.Black));
        var found = Finds(AccessibilityRule.Name, Make(), Make().AccessibleName("Pin"));
        Assert.StartsWith("Name: Button at (24, 24, ", found.ToString());
        Assert.Contains("Set AccessibleName, or LabelFor", found.Message);
        Assert.IsAssignableFrom<ButtonElement>(found.Element);
    }

    [Fact]
    public void AFieldWithoutAName() =>
        Finds(AccessibilityRule.Name, TextInput.New("Ada").Width(120), TextInput.New("Ada").Width(120).AccessibleName("Name"));

    [Fact]
    public void APictureWithoutAName_UnlessItOnlyDecorates()
    {
        Finds(AccessibilityRule.Name, Image.New().Width(20).Height(20), Image.New().Width(20).Height(20).AccessibleName("A cat"));
        var decoration = Image.New().Width(20).Height(20);
        decoration.AccessibilityHidden = true;
        Assert.Empty(Audit(decoration));
        // A button's icon has the button's name, or the button has none.
        ButtonElement Pinned() => Button.New(ButtonVariant.Secondary).Children(Image.New().Width(20).Height(20), Text.New("Pin"));
        Assert.Empty(Audit(Pinned()));
    }

    [Fact]
    public void AChoiceWithALabel_IsNamedByIt()
    {
        var paper = new Ref<DropdownElement>();
        Assert.Empty(Audit(Flex.Row().Children(Text.New("Paper").LabelFor(paper), Dropdown.New(["A4", "A5"], 0).WithRef(paper))));
    }

    [Fact]
    public void AChoiceNamedOnlyByWhatIsChosen()
    {
        var found = Finds(AccessibilityRule.Name, Dropdown.New(["A4", "A5"], 0), Dropdown.New(["A4", "A5"], 0).AccessibleName("Paper"));
        Assert.Contains("\"A4\"", found.Message);
        Finds(AccessibilityRule.Name, DatePicker.New(new DateOnly(2026, 12, 22)), DatePicker.New(new DateOnly(2026, 12, 22)).AccessibleName("From"));
    }

    // ── Label in name ──

    [Fact]
    public void ANameWithoutTheTextThatShows()
    {
        var found = Finds(AccessibilityRule.LabelInName, Button.New("Save").AccessibleName("Store the file"), Button.New("Save").AccessibleName("save the file"));
        Assert.Contains("shows \"Save\"", found.Message);
        Assert.Empty(Audit(Button.New("Open file…").AccessibleName("Open file (F3)")));
        Finds(AccessibilityRule.LabelInName, Checkbox.New(true, "Wrap").AccessibleName("Long lines"), Checkbox.New(true, "Wrap").AccessibleName("Wrap long lines"));
    }

    // ── Text contrast ──

    [Theory, InlineData(1), InlineData(1.5f), InlineData(2)]
    public void PaleText(float scale)
    {
        var found = Finds(AccessibilityRule.TextContrast, Text.New("Hello there").TextColor(Grey), Text.New("Hello there").TextColor(new(0x70, 0x70, 0x70)), scale);
        Assert.Equal(2.849, found.Measured!.Value, 2);   // by hand: 1.05 / (0.3185 + 0.05)
        Assert.Equal(4.5, found.Limit);
        Assert.Contains("\"Hello there\"", found.Message);
        Assert.Contains("2.84 to 1 (#999999 on #FFFFFF). At 16 px it needs 4.5 to 1.", found.Message);
    }

    [Fact]
    public void LargeText_NeedsLess()
    {
        var grey = new Color(0x88, 0x88, 0x88);   // 3.54
        Finds(AccessibilityRule.TextContrast, Text.New("Hello").FontSize(23).TextColor(grey), Text.New("Hello").FontSize(24).TextColor(grey));
        Finds(AccessibilityRule.TextContrast, Text.New("Hello").FontSize(18).FontWeight(FontWeight.Bold).TextColor(grey),
            Text.New("Hello").FontSize(19).FontWeight(FontWeight.Bold).TextColor(grey));
        Assert.Equal(3, Finds(AccessibilityRule.TextContrast, Text.New("Hello").FontSize(24).TextColor(Grey), Text.New("Hello").FontSize(24)).Limit);
    }

    [Fact]
    public void TextTheColourOfItsGround()
    {
        var found = Finds(AccessibilityRule.TextContrast, Text.New("Hello").TextColor(Color.White), Text.New("Hello"));
        Assert.Equal(1, found.Measured!.Value, 3);
    }

    [Fact]
    public void WhatIsMeasured_IsWhatShows()
    {
        // A group's opacity over the text's own colour, and a see-through colour.
        Finds(AccessibilityRule.TextContrast, Box.New().Opacity(0.4f).Children(Text.New("Hello")), Box.New().Opacity(0.9f).Children(Text.New("Hello")));
        Finds(AccessibilityRule.TextContrast, Text.New("Hello").TextColor(new(0, 0, 0, 90)), Text.New("Hello").TextColor(new(0, 0, 0, 200)));
        // On a fill, not the page.
        Finds(AccessibilityRule.TextContrast, Box.New().Background(Color.Black).Children(Text.New("Hello").TextColor(new(0x44, 0x44, 0x44))),
            Box.New().Background(Color.Black).Children(Text.New("Hello").TextColor(Color.White)));
    }

    [Fact]
    public void AFewWordsOfTheText_AndAHighlight()
    {
        TextElement Make(Color color, Color highlight = default)
        {
            var text = Text.New("Read the terms before you go on");
            text.Spans = [new TextSpan(9, 5, color, highlight)];
            return text;
        }
        Finds(AccessibilityRule.TextContrast, Make(Grey), Make(new(0xAA, 0, 0)));
        Finds(AccessibilityRule.TextContrast, Make(Color.Black, new(0, 0, 0x99)), Make(Color.Black, new(0xFF, 0xEE, 0)));

        // However little of the whole it is.
        TextElement Long(Color color)
        {
            var text = Text.New(string.Concat(Enumerable.Repeat("Read the terms before you go on. ", 8)));
            text.Spans = [new TextSpan(0, 4, color)];
            return text;
        }
        Finds(AccessibilityRule.TextContrast, Long(Grey), Long(new(0xAA, 0, 0)));
    }

    [Fact]
    public void ADisabledNeighboursPaleText_IsNotCountedAgainstTheTextNextToIt() =>
        // The lines touch, and a "g" hangs out of its own.
        Assert.Empty(Audit(Flex.Column(gap: 0).Children(ToggleSwitch.New(true, "ggggggggggg").Enabled(false), Text.New("Next to it"))));

    [Fact]
    public void TextInADrawing_AndAcrossTwoGrounds()
    {
        CanvasElement Make(Color color) => Canvas.New(c =>
        {
            c.DrawRect(new Rect(0, 0, 40, 30), Color.Black);
            c.DrawText("Hello there", new Point(4, 4), color, 16);
        }).Width(100).Height(30);
        // Half of it is black on black, whatever the rest is.
        Assert.Equal(1, Finds(AccessibilityRule.TextContrast, Make(Color.Black), Make(new(0x76, 0x76, 0x76))).Measured!.Value, 3);
    }

    [Fact]
    public void AnIconWrittenAsText_NeedsWhatAnIconNeeds()
    {
        var grey = new Color(0x88, 0x88, 0x88);   // 3.54
        Assert.Equal(3, Finds(AccessibilityRule.TextContrast, Text.New("×").TextColor(Grey), Text.New("×").TextColor(grey)).Limit);

        // An emoji has pale parts too: what shows it is enough.
        TextElement Half(Color pale)
        {
            var text = Text.New("××××").TextColor(pale);
            text.Spans = [new TextSpan(0, 2, grey)];
            return text;
        }
        Assert.Empty(Audit(Half(Grey)));
    }

    // ── The contrast of controls ──

    [Fact]
    public void AFieldWithAPaleOutline_UnlessSomethingRoundItHasAStrongOne()
    {
        TextInputElement Make(Color outline) => TextInput.New("Ada").Width(120).AccessibleName("Name").Style(new TextInputStyle { Border = outline });
        var found = Finds(AccessibilityRule.ControlContrast, Make(new(0xDD, 0xDD, 0xDD)), Make(new(0x77, 0x77, 0x77)));
        Assert.Contains("The outline or fill of TextInput \"Name\"", found.Message);
        Assert.Contains("(#DDDDDD on #FFFFFF). It needs 3 to 1.", found.Message);
        Assert.Equal(3, found.Limit);

        Element Framed(Color frame) => Flex.Row().Padding(4).BorderWidth(1).BorderColor(frame).Children(Icon(Color.Black), Make(Color.Transparent));
        Finds(AccessibilityRule.ControlContrast, Framed(new(0xDD, 0xDD, 0xDD)), Framed(new(0x77, 0x77, 0x77)));
    }

    [Fact]
    public void AFieldHalfScrolledAway_IsNotMeasured()
    {
        var field = TextInput.New("Ada").AccessibleName("Name").Width(200).Height(36).FlexShrink(0);
        var view = ScrollView.Horizontal().Width(60).Height(90).Children(field);
        Assert.Empty(Audit(view));
        Assert.True(field.WindowBorderBox.Width > view.WindowBorderBox.Width * 2);
    }

    [Fact]
    public void ACheckboxWithAPaleBox_OrATickNobodySees()
    {
        Theme Look(Color box, Color tick) => Theme.Light.With(new CheckboxTheme { BorderColor = box, CheckedBackground = box, CheckMarkColor = tick });
        Assert.Empty(Audit(Checkbox.New(true, "Wrap"), theme: Look(new(0, 0, 0x99), Color.White)));
        Assert.Contains("The box of Checkbox \"Wrap\"", Assert.Single(Audit(Checkbox.New(false, "Wrap"), theme: Look(new(0xDD, 0xDD, 0xDD), Color.White))).Message);
        Assert.Contains("The mark that says it is on", Assert.Single(Audit(Checkbox.New(true, "Wrap"), theme: Look(new(0, 0, 0x99), new(0, 0, 0x66)))).Message);
    }

    [Fact]
    public void AnIconButtonWithAPaleIcon_OrNoneAtAll()
    {
        ButtonElement Make(Color icon) => Button.New(ButtonVariant.Ghost).Children(Icon(icon)).AccessibleName("Pin");
        Assert.Contains("The icon of Button \"Pin\"", Finds(AccessibilityRule.ControlContrast, Make(Grey), Make(new(0x77, 0x77, 0x77))).Message);
        // A colour to pick is its own icon.
        BoxElement Swatch(Color color) => Focusable(Box.New().Width(30).Height(30).Background(color).OnClick(_ => { }).AccessibleName("Colour"));
        Finds(AccessibilityRule.ControlContrast, Swatch(new(0xEE, 0xEE, 0)), Swatch(new(0, 0, 0xEE)));
    }

    [Fact]
    public void APaleSpinner_WhereverItIsInItsTurn()
    {
        IReadOnlyList<AccessibilityFinding> Audited(Color color) => Audit(Spinner.New(), theme: Theme.Light.With(new SpinnerTheme { Color = color }));
        Assert.Empty(Audited(new(0x90, 0x90, 0x90)));   // 3.19, and 2.84
        Assert.Contains("The colour of ProgressBar \"Loading\" at (24, 24, 16 x 16) has 2.84 to 1 (#999999", Assert.Single(Audited(Grey)).Message);
    }

    // ── Target size ──

    [Fact]
    public void SmallTargetsCloseTogether()
    {
        // 16 px each, so centres 18 and 26 px apart; alone, one has all the room it wants.
        var found = Audit(Pair(gap: 2));
        Assert.Equal(2, found.Count);
        Assert.All(found, f => Assert.Equal(AccessibilityRule.TargetSize, f.Rule));
        Assert.All(found, f => Assert.Equal((16, 24), (f.Measured, f.Limit)));
        Assert.Contains("Button \"Left\"", found[0].Message);
        Assert.Contains("Button \"Right\"", found[0].Message);
        Assert.Equal(2, Audit(Pair(gap: 5)).Count);   // 21 px: the circles meet, though neither meets the other's box
        Assert.Empty(Audit(Pair(gap: 10)));
        Assert.Empty(Audit(Small("Alone")));
    }

    /// <summary>A box that takes a press 6 px round it.</summary>
    private sealed class Roomy : BoxElement
    {
        public override bool HitTest(Point p) => Layout.AbsoluteBorderBox is var b && new Rect(b.X - 6, b.Y - 6, b.Width + 12, b.Height + 12).Contains(p);
    }

    [Fact]
    public void WhatTakesThePress_IsMeasured_NotWhatIsDrawn()
    {
        Element Make(BoxElement one)
        {
            Focusable(one.Width(16).Height(16).Background(Color.Black).OnClick(_ => { }).AccessibleName("One"));
            return Flex.Row(gap: 3).Padding(8).Children(one, Focusable(Box.New().Width(40).Height(40).Background(Color.Black).OnClick(_ => { }).AccessibleName("Two")));
        }
        Finds(AccessibilityRule.TargetSize, Make(Box.New()), Make(new Roomy()));
    }

    [Fact]
    public void ASmallTargetInALargeOne()
    {
        Element Row(int size) => Focusable(Box.New().Background(new Color(0xCC, 0xDD, 0xFF)).Width(200).Height(40).Padding(4).OnClick(_ => { }).AccessibleName("Row")
            .Children(Small("Close").Width(size).Height(size)));
        Finds(AccessibilityRule.TargetSize, Row(16), Row(24));
    }

    [Fact]
    public void AListWithLowRows_IsOneFinding()
    {
        Element List(int height)
        {
            var list = VirtualListElement<int>.New().ItemHeight(height).Items([1, 2, 3, 4]).RenderWith(i => Text.New($"Row {i}").FontSize(12)).AccessibleName("Rows").Width(200).Height(100);
            list.IsFocusable = true;
            return list;
        }
        Assert.Equal(18, Finds(AccessibilityRule.TargetSize, List(18), List(24)).Measured);
    }

    // ── The keyboard ──

    [Fact]
    public void ABoxOnlyTheMouseCanPress()
    {
        BoxElement Make() => Box.New().Padding(8).OnClick(_ => { }).Children(Text.New("Open"));
        Assert.Contains("Button \"Open\"", Finds(AccessibilityRule.Keyboard, Make(), Focusable(Make())).Message);
        // Its text without a click is only text.
        Assert.Empty(Audit(Box.New().Padding(8).Children(Text.New("Open"))));
    }

    [Fact]
    public void TheButtonsOfATitleBarTheAppDraws()
    {
        Element Make(bool maximize)
        {
            BoxElement Caption(string name) => Box.New().Width(46).Height(32).Background(Color.Black).OnClick(_ => { }).AccessibleName(name);
            var middle = Caption("Maximize");
            middle.IsWindowMaximizeButton = maximize;
            return Flex.Row(gap: 0).Children(Caption("Minimize"), middle, Caption("Close"));
        }
        Assert.Empty(Audit(Make(maximize: true)));
        Assert.Equal(3, Audit(Make(maximize: false)).Count(f => f.Rule == AccessibilityRule.Keyboard));
    }

    [Fact]
    public void AScrollViewTheKeyboardCannotScroll()
    {
        Element Make(int lines, int tabIndex, params Element[] more)
        {
            var view = ScrollView.Vertical().Width(200).Height(60).AccessibleName("Notes")
                .Children([Text.New(string.Join('\n', Enumerable.Range(1, lines))), .. more]);
            view.TabIndex = tabIndex;
            return view;
        }
        Finds(AccessibilityRule.Keyboard, Make(20, -1), Make(20, 0));
        Assert.Empty(Audit(Make(2, -1)));
        Assert.Empty(Audit(Make(20, -1, Button.New("Save"))));
    }

    [Fact]
    public void ALinkInText()
    {
        TextElement Make(int tabIndex) { var text = Text.New("Read the terms"); text.Links = [new TextLink(9, 5, "https://a")]; text.TabIndex = tabIndex; return text; }
        Finds(AccessibilityRule.Keyboard, Make(-1), Make(0));
    }

    [Fact]
    public void RowsTheArrowKeysGoThrough_WhileAFieldHasTheFocus()
    {
        Element Make(bool keys)
        {
            var list = VirtualListElement<int>.New().ItemHeight(30).Items([1, 2]).SelectedIndex(0).SelectionHighlight(new Color(0xCC, 0xDD, 0xFF)).Width(200).Height(60)
                .RenderWith(i => Flex.Row().Height(30).OnClick(_ => { }).AccessibleSelected(false).Children(Text.New($"Row {i}")));
            list.RowsAreComposite = true;
            var page = Flex.Column(gap: 4).Children(TextInput.New().AccessibleName("Find").Width(200), list);
            if (keys) page.On<KeyDownEvent>(_ => { });
            return page;
        }
        Assert.Empty(Audit(Make(keys: true)));
        Assert.Equal(2, Audit(Make(keys: false)).Count(f => f.Rule == AccessibilityRule.Keyboard));
    }

    // ── The window, and what is not looked at ──

    [Theory, InlineData(""), InlineData("HultUI Application")]
    public void AWindowWithoutATitleOfItsOwn(string title)
    {
        using var session = Show(Text.New("Hello"));
        Assert.Empty(session.Window.AuditAccessibility());
        session.Window.Window.Title = title;
        Assert.Equal(AccessibilityRule.WindowTitle, Assert.Single(session.Window.AuditAccessibility()).Rule);
    }

    [Fact]
    public void ADisabledControl_NeedsOnlyAName()
    {
        ButtonElement Make() => Button.New("Save").Style(new ButtonStyle { Background = Color.White, Text = Grey });
        Assert.NotEmpty(Audit(Make()));
        Assert.Empty(Audit(Make().Enabled(false)));
        Assert.Equal(AccessibilityRule.Name, Assert.Single(Audit(Button.New(ButtonVariant.Secondary).Children(Icon(Grey)).Enabled(false))).Rule);
    }

    [Fact]
    public void UnderAModalDialog_NothingIsLookedAt()
    {
        using var session = Show(Flex.Column(gap: 30).Children(Text.New("Hello").TextColor(Grey), TextInput.New().Width(60)), height: 600);
        Assert.Equal(2, session.Window.AuditAccessibility().Count);
        _ = Dialog.Alert(session.Window.Window, "Done", "It is saved.", options: new DialogOptions { ShowScrim = false });
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        Assert.Empty(session.Window.AuditAccessibility());
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        Assert.Equal(2, session.Window.AuditAccessibility().Count);
    }

    [Fact]
    public void WhatAPopupShades_IsNotCountedAgainstWhatIsUnderIt()
    {
        var button = Button.New("Filter");
        var popover = new Popover(() => Text.New("Inside").Width(100).Height(60));
        using var session = Show(Flex.Column(gap: 0).Children(button, Text.New("Half under the popup and half beside it"),
            TextInput.New("Ada").AccessibleName("Name").Width(120)));
        popover.Open(button);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        session.PumpFrame();
        Assert.NotEmpty(session.Window.OverlayContents);
        Assert.Empty(session.Window.AuditAccessibility());
    }

    // ── What an app leaves out ──

    [Fact]
    public void AnExemption_LeavesOutARule_AnElement_OrBoth()
    {
        var brand = Box.New().Children(Text.New("Brand").TextColor(Grey));
        using var session = Show(Flex.Column(gap: 30).Children(brand, Text.New("Pale").TextColor(Grey), TextInput.New().Width(100)));
        string[] Left(params AuditExemption[] exemptions) =>
            [.. session.Window.AuditAccessibility(exemptions).Select(f => $"{f.Rule} {(f.Element as TextElement)?.Content}".Trim()).Order()];

        Assert.Equal(["Name", "TextContrast Brand", "TextContrast Pale"], Left());
        Assert.Equal(["Name"], Left(new AuditExemption("The palette is the client's.") { Rule = AccessibilityRule.TextContrast }));
        // An element is left out with all that is in it.
        Assert.Equal(["Name", "TextContrast Pale"], Left(new AuditExemption("A logotype.") { Element = e => e == brand }));
        Assert.Equal(["Name", "TextContrast Brand", "TextContrast Pale"], Left(new AuditExemption("A logotype.") { Element = e => e == brand, Rule = AccessibilityRule.Name }));
        Assert.Throws<ArgumentException>(() => new AuditExemption(" "));
    }

    [Fact]
    public void TheAudit_ChangesNothing()
    {
        using var session = Show(Flex.Column(gap: 8).Children(Text.New("Hello"), TextInput.New("Ada").AccessibleName("Name").Width(120)));
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(2);
        byte[] before = Pixels();
        string tree = session.Window.DumpAccessibilityTree();
        session.Window.AuditAccessibility();
        Assert.Equal(before, Pixels());
        Assert.Equal(tree, session.Window.DumpAccessibilityTree());

        byte[] Pixels()
        {
            using var image = session.Window.CapturePixels();
            using var pixels = image.PeekPixels();
            return pixels.GetPixelSpan().ToArray();
        }
    }
}
