using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>The segmented switch: one of a few choices, by a press, the keys, a D-pad and a screen reader.</summary>
public class SegmentedTests
{
    private static readonly string[] Views = ["Day", "Week", "Month"];

    private static HeadlessSession Show(Element element, bool dpad = false)
    {
        var session = HeadlessSession.Create(500, 300);
        session.Window.Window.ArrowKeysMoveFocus = dpad;
        session.Window.SetRoot(Flex.Column(gap: 12).Padding(new Thickness(20)).AlignItems(AlignItems.FlexStart).Children(
            Button.New("Before"), element, Button.New("After")));
        session.PumpFrame();
        return session;
    }

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;
    private static string? Name(Element? element) => element?.AccessibleName ?? (element as ButtonElement)?.Children.OfType<TextElement>().FirstOrDefault()?.Content;

    // ──── Pointer ────

    [Fact]
    public void APress_Chooses_AndTellsTheAppOnce()
    {
        var told = new List<int>();
        var view = Segmented.New(Views, 0).Changed(told.Add);
        using var session = Show(view);

        session.Window.Click(view.Children[2]);
        session.Window.Click(view.Children[2]);   // chosen already
        Assert.Equal(2, view.SelectedIndex);
        session.Window.Tap(view.Children[1]);
        Assert.Equal(1, view.SelectedIndex);
        Assert.Equal([2, 1], told);
    }

    [Fact]
    public void ADisabledSegment_IsNotChosen()
    {
        int told = 0;
        var view = Segmented.New([new SegmentItem { Label = "Day" }, new SegmentItem { Label = "Week", IsDisabled = true }], 0).Changed(_ => told++);
        using var session = Show(view);
        session.Window.Click(view.Children[1]);
        Assert.Equal(0, view.SelectedIndex);
        Assert.Equal(0, told);
    }

    // ──── Keyboard ────

    [Fact]
    public void ItIsOneTabStop_AtTheChosenSegment()
    {
        var view = Segmented.New(Views, 1);
        using var session = Show(view);
        var stops = new List<string?>();
        for (int i = 0; i < 3; i++)
        {
            session.Window.PressKey(KeyCode.Tab);
            stops.Add(Name(Focused(session)));
        }
        Assert.Equal(["Before", "Week", "After"], stops);
        session.Window.PressKey(KeyCode.Tab, KeyModifiers.Shift);
        Assert.Same(view.Children[1], Focused(session));
    }

    [Fact]
    public void Arrows_ChooseTheNext_AndGoRound_PastWhatIsDisabled()
    {
        var told = new List<int>();
        var view = Segmented.New([new SegmentItem { Label = "Day" }, new SegmentItem { Label = "Week", IsDisabled = true },
            new SegmentItem { Label = "Month" }, new SegmentItem { Label = "Year" }], 0).Changed(told.Add);
        using var session = Show(view);
        view.Children[0].Focus();

        foreach (var key in new[] { KeyCode.Right, KeyCode.Down, KeyCode.Right, KeyCode.Left, KeyCode.Home, KeyCode.End })
        {
            session.Window.PressKey(key);
            Assert.Same(view.Children[view.SelectedIndex], Focused(session));
        }
        Assert.Equal([2, 3, 0, 3, 0, 3], told);
        session.Window.PressKey(KeyCode.Left, KeyModifiers.Alt);   // the app's: back
        Assert.Equal(3, view.SelectedIndex);
    }

    /// <summary>Nothing chosen yet: Tab gets to the first that can be, which Space and Enter choose. Enter on
    /// the chosen one is the form's.</summary>
    [Fact]
    public void WithNothingChosen_TabStopsAtTheFirst_AndEnterChooses()
    {
        var view = Segmented.New([new SegmentItem { Label = "Day", IsDisabled = true }, new SegmentItem { Label = "Week" }, new SegmentItem { Label = "Month" }]);
        int entered = 0;
        using var session = Show(view);
        session.Window.Window.Root!.On<KeyDownEvent>(e => { if (e.Key == KeyCode.Enter && !e.Handled) entered++; });
        session.Window.PressKey(KeyCode.Tab);
        session.Window.PressKey(KeyCode.Tab);
        Assert.Same(view.Children[1], Focused(session));
        Assert.Equal(-1, view.SelectedIndex);

        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal((1, 0), (view.SelectedIndex, entered));
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal((1, 1), (view.SelectedIndex, entered));
    }

    /// <summary>On a D-pad Left and Right choose and go on out at the ends; Down and Up leave at once.</summary>
    [Fact]
    public void OnADPad_ItCanBeLeft()
    {
        var view = Segmented.New(Views, 0);
        var beside = Button.New("Beside");
        using var session = Show(Flex.Row(gap: 8).Children(view, beside), dpad: true);

        session.Window.PressKey(KeyCode.Down);
        Assert.Same(view.Children[0], Focused(session));
        session.Window.PressKey(KeyCode.Right);
        session.Window.PressKey(KeyCode.Right);
        Assert.Equal(2, view.SelectedIndex);
        session.Window.PressKey(KeyCode.Right);
        Assert.Same(beside, Focused(session));
        Assert.Equal(2, view.SelectedIndex);
        session.Window.PressKey(KeyCode.Left);
        Assert.Same(view.Children[2], Focused(session));
        session.Window.PressKey(KeyCode.Down);
        Assert.Equal("After", Name(Focused(session)));
        session.Window.PressKey(KeyCode.Up);
        session.Window.PressKey(KeyCode.Up);
        Assert.Equal("Before", Name(Focused(session)));
        Assert.Equal(2, view.SelectedIndex);
    }

    // ──── Screen readers ────

    [Fact]
    public void AReader_MeetsAGroupOfRadioButtons_AndChoosesOne()
    {
        var told = new List<int>();
        var view = Segmented.New(Views, 0).Changed(told.Add);
        using var session = Show(Field.New("Show", view));
        var router = session.Window.InstallActionRouter();

        var group = session.Window.FindByRole(AccessibilityRole.Group, "Show")!;
        Assert.Equal(["Day", "Week", "Month"], group.Node.Children.Select(c => c.Name));
        Assert.All(group.Node.Children, c => { Assert.Equal(AccessibilityRole.RadioButton, c.Role); Assert.Empty(c.Children); });
        Assert.Equal([true, false, false], group.Node.Children.Select(c => c.IsSelected == true));

        router.SelectElement(view.Children[1].Id);
        session.PumpFrames(2);
        group = session.Window.FindByRole(AccessibilityRole.Group, "Show")!;
        Assert.Equal([false, true, false], group.Node.Children.Select(c => c.IsSelected == true));
        Assert.Equal([1], told);
    }

    /// <summary>A click on its label puts the keyboard on the chosen segment, and chooses nothing.</summary>
    [Fact]
    public void AClickOnItsLabel_FocusesTheChosenSegment()
    {
        var view = Segmented.New(Views, 1);
        using var session = Show(Field.New("Show", view));
        session.Window.Click(LayoutProbe.Descendants<TextElement>(session.Window.Window.Root!).Single(t => t.Content == "Show"));
        Assert.Same(view.Children[1], Focused(session));
        Assert.Equal(1, view.SelectedIndex);
    }

    [Fact]
    public void AnIconWithoutItsLabel_IsReadAndHasATooltip()
    {
        var asked = new List<Color>();
        var icon = new OnePixel();
        IImageSource? Icon(Color color) { asked.Add(color); return icon; }
        var view = Segmented.New([new SegmentItem { Label = "List", Icon = Icon, IconOnly = true }, new SegmentItem { Label = "Grid", Icon = Icon }], 0);
        using var session = Show(view);

        Assert.Empty(LayoutProbe.Descendants<TextElement>(view.Children[0]));
        Assert.Equal("List", view.Children[0].TooltipText);
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.RadioButton, "List"));
        Assert.Null(view.Children[1].TooltipText);
        Assert.Equal(2, LayoutProbe.Descendants<ImageElement>(view).Count);
        Assert.Contains(Theme.Light.Segmented.SelectedTextColor, asked);
        Assert.Contains(Theme.Light.Segmented.TextColor, asked);
    }

    private sealed class OnePixel : IImageSource
    {
        public Size IntrinsicSize => new(16, 16);
        public bool IsLoaded => true;
        public string? AlternateText => null;
    }

    // ──── Sizes ────

    [Fact]
    public void ItIsAsWideAsItsLabels_SharesMoreRoom_AndCutsLabelsInLess()
    {
        var own = Segmented.New(Views, 0);
        var wide = Segmented.New(Views, 0).Width(360);
        var narrow = Segmented.New(["A long label here", "Another long label"], 0).Width(120);
        var inRow = Segmented.New(Views, 0);
        var stretched = Segmented.New(Views, 0);
        using var session = Show(Flex.Column(gap: 8).AlignItems(AlignItems.FlexStart).Children(own, wide, narrow,
            Flex.Row(gap: 8).Width(400).Children(inRow, Button.New("Beside")), Flex.Column().Width(300).Children(stretched)));

        float Of(Element e) => e.Layout.AbsoluteBorderBox.Width;
        Assert.InRange(Of(own), 100, 240);
        Assert.Equal(Of(own), Of(inRow));
        Assert.Equal(300, Of(stretched), 1);
        Assert.Equal(360, Of(wide), 1);
        Assert.Equal(360 - 2 - 4 - 4, wide.Children.Sum(Of), 1);   // its edges, its padding and two gaps
        Assert.Equal(120, Of(narrow), 1);
        Assert.All(narrow.Children, s => Assert.InRange(s.Layout.AbsoluteBorderBox.Right, 0, narrow.Layout.AbsoluteBorderBox.Right));
        Assert.Equal(own.Layout.AbsoluteBorderBox.Height, narrow.Layout.AbsoluteBorderBox.Height);   // one line

        // Choosing moves nothing.
        var before = own.Children.Select(Of).ToArray();
        own.SelectedIndex = 2;
        session.PumpFrames(2);
        Assert.Equal(before, own.Children.Select(Of));
    }

    [Fact]
    public void AStyle_LiesOverTheTheme()
    {
        var style = new SegmentedStyle { SelectedBackground = new Color(1, 2, 3), SegmentPadding = new Thickness(1, 2), FontSize = 10f };
        var view = Segmented.New(Views, 0).Style(style);
        using var session = Show(view);
        Assert.Equal(new Color(1, 2, 3), Fill(view.Children[0]));
        Assert.Equal(new Thickness(1, 2), view.Children[1].BoxRead.Padding);
        Assert.Equal(Theme.Light.Segmented.Background, view.BackgroundColor);
        float height = view.Layout.AbsoluteBorderBox.Height;

        session.Application.Theme = Theme.Dark;
        session.PumpFrames(30);
        Assert.Equal(new Color(1, 2, 3), Fill(view.Children[0]));
        Assert.Equal(Theme.Dark.Segmented.Background, view.BackgroundColor);
        view.Style = null;
        session.PumpFrames(30);
        Assert.Equal(Theme.Dark.Segmented.SelectedBackground, Fill(view.Children[0]));
        Assert.True(view.Layout.AbsoluteBorderBox.Height > height);
    }

    private static Color Fill(Element segment) => ((BoxElement)segment).BackgroundColor;

    // ──── Builds ────

    private sealed class Page : Component
    {
        public IReadOnlyList<string> Labels = Views;
        public int Chosen = 1;
        public void Refresh() => MarkDirty();
        public override Element Build() => Segmented.New(Labels, Chosen).Changed(i => { Chosen = i; MarkDirty(); });
    }

    [Fact]
    public void Rebuilt_ItsSegmentsStay_AndSoDoesTheFocus()
    {
        var page = new Page();
        using var session = Show(page.Mount());
        var view = LayoutProbe.Descendants<SegmentedElement>(session.Window.Window.Root!).Single();
        var segments = view.Children.ToArray();
        view.Children[1].Focus();
        session.Window.PressKey(KeyCode.Right);
        session.PumpFrames(2);
        Assert.Equal((2, 2), (page.Chosen, view.SelectedIndex));
        Assert.Equal(segments, view.Children);
        Assert.Same(segments[2], Focused(session));

        // The last goes while the keyboard is on it: the choice and the keyboard are on the one before.
        page.Labels = ["Today", "Week"];
        page.Refresh();
        session.PumpFrames(2);
        Assert.Equal(["Today", "Week"], view.Children.Select(s => s.AccessibleName));
        Assert.Equal(1, view.SelectedIndex);
        Assert.Same(segments[1], Focused(session));

        page.Labels = ["Today", "Week", "Month", "Year"];
        page.Refresh();
        session.PumpFrames(2);
        Assert.Equal(4, view.Children.Count);
        Assert.Same(segments[1], Focused(session));
    }
}
