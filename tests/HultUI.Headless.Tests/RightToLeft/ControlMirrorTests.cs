using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests.RightToLeft;

using Text = HultUI.Core.Builders.Text;

/// <summary>The controls that draw themselves, from right to left: each is its own mirror image, and the
/// pointer and the arrow keys do in it what they do at the same place from left to right.</summary>
public class ControlMirrorTests
{
    private static readonly Color Ink = new(40, 60, 120);

    // A tick is drawn as it is both ways, as on paper: here in the box's own colour, out of the comparison.
    private static readonly Theme NoTick = new() { Checkbox = new CheckboxTheme { CheckedBackground = Ink, CheckMarkColor = Ink } };

    private static Element Page(params Element[] children) =>
        Flex.Column(gap: 12).Padding(20).AlignItems(AlignItems.FlexStart).Children(children);

    private static (float X, float Y) In(MirrorHand hand, Element e, float x, float y)
    {
        var box = hand.BoxOf(e);
        return (box.X + box.Width * x, box.Y + box.Height * y);
    }

    private static void Click(MirrorHand hand, Element e, float x = 0.5f, float y = 0.5f)
    {
        var at = In(hand, e, x, y);
        hand.Click(at.X, at.Y);
    }

    private static T Find<T>(MirrorHand hand) where T : Element => LayoutProbe.Descendants<T>(hand.Root).First();

    [Fact]
    public void CheckBoxesRadioButtonsAndSwitches() => MirrorCheck.Same(
        () => Page(
            Checkbox.New(true, "Keep me signed in"), Checkbox.New(false, "Send the report"), Checkbox.New(true),
            RadioButton.New("g", true, "Once a day"), RadioButton.New("g", false, "Never"),
            ToggleSwitch.New(true, "Notifications"), ToggleSwitch.New(false, "Sound"), ToggleSwitch.New(true)),
        hand =>
        {
            hand.Look("as built");
            Click(hand, Find<ToggleSwitchElement>(hand));
            Click(hand, LayoutProbe.Descendants<RadioButtonElement>(hand.Root).Last(), 0.1f);
            hand.Look("clicked", Find<ToggleSwitchElement>(hand).IsOn);
            hand.Press(KeyCode.Left);
            hand.Look("an arrow key in the group");
        },
        setUp: s => s.Application.Theme = NoTick);

    [Fact]
    public void ASlider_ByThePointerAndTheKeys()
    {
        MirrorCheck.Same(
            () => Page(Slider.New(20).Width(200), Slider.New(5, 0, 10).Width(200)),
            hand =>
            {
                var slider = Find<SliderElement>(hand);
                hand.Look("as built");
                var at = In(hand, slider, 0.75f, 0.5f);
                hand.Click(at.X, at.Y);
                hand.Look("clicked at three quarters", slider.Value);
                hand.Drag(at.X, at.Y, at.X - 60, at.Y);
                hand.Look("dragged back", slider.Value);
                hand.Press(KeyCode.Right);
                hand.Press(KeyCode.Right);
                hand.Press(KeyCode.Left);
                hand.Look("one step on", slider.Value);
                hand.Press(KeyCode.Up);
                hand.Look("up is more both ways", slider.Value);
                hand.Press(KeyCode.Home);
                hand.Look("home", slider.Value);
            });
    }

    [Fact]
    public void AProgressBar() => MirrorCheck.Same(() => Page(
        ProgressBar.New(0.3).Width(200), ProgressBar.New(1).Width(200), ProgressBar.New(0).Width(200)));

    [Fact]
    public void AProgressBar_ThatOnlyMoves() => MirrorCheck.Same(
        () => Page(new ProgressBarElement { IsIndeterminate = true }.Width(200)),
        hand => hand.Look("on its way"));

    [Fact]
    public void ADropdown_AndItsList() => MirrorCheck.Same(
        () => Page(Dropdown.New(["Every day", "On working days only", "Never"], 1).Width(180), Dropdown.New(["One"]).Width(120)),
        hand =>
        {
            hand.Look("as built");
            Click(hand, Find<DropdownElement>(hand));
            hand.Look("open");
            hand.Move(60, 100);
            hand.Press(KeyCode.Down);
            hand.Press(KeyCode.Enter);
            hand.Look("chosen", Find<DropdownElement>(hand).SelectedIndex);
        });

    [Fact]
    public void ANumberField_AndItsButtons() => MirrorCheck.Same(
        () => Page(NumericUpDown.New(12).Width(140)),
        hand =>
        {
            var field = Find<NumericUpDownElement>(hand);
            hand.Look("as built");
            var box = hand.BoxOf(field);
            hand.Click(box.Right - 8, box.Y + 5);
            hand.Look("up", field.Value);
            hand.Click(box.Right - 8, box.Bottom - 5);
            hand.Click(box.Right - 8, box.Bottom - 5);
            hand.Look("down", field.Value);
            hand.Move(box.X + 20, box.Y + 10);
            hand.Look("pointer on the number");
        });

    [Fact]
    public void ACalendar_ByThePointerAndTheKeys() => MirrorCheck.Same(
        () => Page(new CalendarElement { Today = new DateOnly(2027, 3, 4), SelectedDate = new DateOnly(2027, 3, 17) }),
        hand =>
        {
            var calendar = Find<CalendarElement>(hand);
            hand.Look("as built");
            var box = hand.BoxOf(calendar);
            hand.Click(box.Right - 20, box.Y + 20);
            hand.Look("the next month", calendar.DateAt(0, 0));
            hand.Click(box.X + 20, box.Y + 20);
            hand.Click(box.X + 20, box.Y + 20);
            hand.Look("two months back", calendar.DateAt(0, 0));
            hand.Click(box.X + 60, box.Y + 120);
            hand.Press(KeyCode.Right);
            hand.Look("the day after", calendar.DateAt(0, 0));
            hand.Press(KeyCode.Enter);
            hand.Look("chosen");
        }, height: 340);

    [Fact]
    public void ADateField_AndItsCalendar() => MirrorCheck.Same(
        () => Page(new DatePickerElement { Value = new DateOnly(2027, 3, 17), Today = new DateOnly(2027, 3, 4) }.Width(160)),
        hand =>
        {
            var field = Find<DatePickerElement>(hand);
            hand.Look("as built");
            var box = hand.BoxOf(field);
            hand.Click(box.Right - 12, box.Y + box.Height / 2);
            hand.Look("its calendar");
        }, height: 420);

    [Fact]
    public void AColourPicker_ByThePointerAndTheKeys() => MirrorCheck.Same(
        () => Page(ColorPicker.New(new Color(200, 80, 40)).Width(160)),
        hand =>
        {
            hand.Look("as built");
            Click(hand, Find<ColorPickerElement>(hand));
            hand.Look("open");
        }, height: 460);

    [Fact]
    public void AColourPanel_ByThePointerAndTheKeys() => MirrorCheck.Same(
        () => Page(ColorPanel.New(new Color(200, 80, 40))),
        hand =>
        {
            var panel = Find<ColorPanelElement>(hand);
            var area = Find<ColorAreaElement>(hand);
            var at = In(hand, area, 0.25f, 0.4f);
            hand.Click(at.X, at.Y);
            hand.Look("pale", panel.Value);
            hand.Press(KeyCode.Right);
            hand.Press(KeyCode.Right);
            hand.Look("a little less", panel.Value);
            var strip = Find<ColorStripElement>(hand);
            at = In(hand, strip, 0.3f, 0.5f);
            hand.Click(at.X, at.Y);
            hand.Press(KeyCode.Right);
            hand.Look("another hue", panel.Value);
        }, height: 460);

    [Fact]
    public void AnExpander() => MirrorCheck.Same(
        () => Page(
            Expander.New("More choices", Text.New("What is under it")).DefaultExpanded().Width(240),
            Expander.New("Closed", Text.New("x")).Actions(Box.New().Size(12, 12).Background(Ink)).Width(240)),
        hand =>
        {
            hand.Look("as built");
            Click(hand, LayoutProbe.Descendants<ExpanderElement>(hand.Root).Last(), 0.3f);
            hand.Look("both open");
        },
        setUp: s => s.Application.Theme = new Theme { Expander = new ExpanderTheme { Border = Ink, BorderWidth = 2, HeaderPadding = new Thickness(6, 4, 6, 20) } });

    // ──── Tabs ────

    private static TabsElement Strip(int count, List<string> said, TabPlacement placement = TabPlacement.Top)
    {
        var tabs = Tabs.New().Placement(placement).OnTabChanged(i => said.Add($"open {i}")).OnTabMoved((from, to) => said.Add($"{from} to {to}"));
        for (int i = 0; i < count; i++)
        {
            int n = i;
            tabs.Tab(new TabItem { Label = i == 1 ? "A long name" : $"Tab {i}", Badge = i == 0 ? "3" : null, OnClose = i == 2 ? () => said.Add($"close {n}") : null, Content = () => Text.New($"page {n}") });
        }
        return tabs;
    }

    [Theory]
    [InlineData(TabPlacement.Top, TabStyle.Underline)] [InlineData(TabPlacement.Bottom, TabStyle.Enclosed)]
    [InlineData(TabPlacement.Left, TabStyle.Enclosed)] [InlineData(TabPlacement.Right, TabStyle.Underline)]
    [InlineData(TabPlacement.Left, TabStyle.Pill)]
    public void Tabs_ByThePointerTheKeysAndADrag(TabPlacement placement, TabStyle style)
    {
        List<string> said = [];
        MirrorCheck.Same(
            () => Box.New().Width(400).Height(200).Children(Strip(4, said, placement).Style(style).FlexGrow(1)),
            hand =>
            {
                said.Clear();
                hand.Look("as built");
                var headers = LayoutProbe.Descendants<Element>(hand.Root).Where(e => e.Role == AccessibilityRole.Tab).ToList();
                Click(hand, headers[1]);
                hand.Press(KeyCode.Right);
                hand.Press(KeyCode.Right);
                hand.Press(KeyCode.Left);
                hand.Look("by the keys", [.. said]);
                // The close button, at the end of its tab.
                var box = hand.BoxOf(headers[2]);
                hand.Click(box.Right - 20, box.Y + box.Height / 2);
                var from = In(hand, headers[0], 0.5f, 0.5f);
                var to = In(hand, headers[2], 0.8f, 0.8f);
                hand.Down(from.X, from.Y);
                hand.Move((from.X + to.X) / 2, (from.Y + to.Y) / 2);
                hand.Move(to.X, to.Y);
                hand.Look("dragged", [.. said]);
                hand.Up(to.X, to.Y);
                hand.Look("dropped", [.. said]);
            }, height: 200);
    }

    [Fact]
    public void TabsThatDoNotFit_AndTheirButtons()
    {
        List<string> said = [];
        MirrorCheck.Same(
            () => Box.New().Width(300).Height(160).Children(
                Strip(14, said).StripOverflow(TabStripOverflow.Scroll).LabelWidth(40, 80).OnNewTab(() => said.Add("new")).FlexGrow(1)),
            hand =>
            {
                said.Clear();
                hand.Look("as built");
                // By place: the one that goes on is named for the side the tabs go on to.
                var buttons = LayoutProbe.Descendants<Element>(hand.Root).Where(e => e.Role == AccessibilityRole.Button).ToList();
                Element Step(bool on) => buttons.Where(b => b.AccessibleName!.StartsWith("Scroll tabs")).OrderBy(b => hand.BoxOf(b).X).ElementAt(on ? 1 : 0);
                Click(hand, Step(on: true));
                Click(hand, Step(on: true));
                hand.Look("two steps on");
                Click(hand, Step(on: false));
                hand.Look("one back");
                var tabs = Find<TabsElement>(hand);
                tabs.Selected(9);
                hand.Look("an open tab shown");
                hand.Wheel(60, 15, 0, 120);
                hand.Look("the wheel");
                // Held at the end of the strip, which scrolls it on.
                var from = LayoutProbe.Descendants<Element>(hand.Root).Where(e => e.Role == AccessibilityRole.Tab)
                    .First(e => hand.BoxOf(e).X is > 20 and < 100);
                var at = In(hand, from, 0.5f, 0.5f);
                hand.Down(at.X, at.Y);
                hand.Move(at.X + 30, at.Y);
                var scroller = LayoutProbe.Descendants<ScrollViewElement>(hand.Root).First();
                var view = hand.BoxOf(scroller);
                for (int i = 0; i < 6; i++) hand.Move(view.Right - 5 - i, at.Y);
                hand.Look("held at the end", scroller.ScrollOffsetX);
                hand.Up(view.Right - 10, at.Y);
                hand.Look("dropped there", [.. said]);
            }, width: 300, height: 160);
    }

    [Fact]
    public void WhatTabsSayOfASide_IsTheSideOnScreen()
    {
        using var session = HeadlessSession.Create(300, 160);
        session.Application.LayoutDirection = LayoutDirection.Rtl;
        session.Window.SetRoot(Box.New().Width(300).Height(160).Children(
            Strip(14, []).StripOverflow(TabStripOverflow.Scroll).LabelWidth(40, 80).FlexGrow(1)));
        session.PumpFrames(4);
        var buttons = LayoutProbe.Descendants<Element>(session.Window.Window.Root!)
            .Where(e => e.Role == AccessibilityRole.Button && e.AccessibleName!.StartsWith("Scroll tabs"))
            .OrderBy(e => e.WindowBorderBox.X).ToList();
        Assert.Equal(["Scroll tabs left", "Scroll tabs right"], buttons.Select(b => b.AccessibleName));
        Assert.Equal(["‹", "›"], buttons.Select(b => ((TextElement)b.Children[0]).Content));

        var second = LayoutProbe.Descendants<Element>(session.Window.Window.Root!).Where(e => e.Role == AccessibilityRole.Tab).ElementAt(1);
        Assert.Equal([("Move right", KeyCode.PageUp), ("Move left", KeyCode.PageDown)],
            second.ContextMenuItems!().Where(i => i.Chord is not null).Select(i => (i.Label, i.Chord!.Value.Key)));
    }

    // ──── Panes ────

    private sealed class Panes : Component
    {
        public readonly PaneSplitter Split;
        public Panes(bool trailing) => Split = new PaneSplitter(MarkDirty, null, 60, 300, 120, trailing: trailing);

        public override Element Build()
        {
            var sized = Box.New().Width(Split.Size).FlexShrink(0).Background(Ink);
            var rest = Box.New().FlexGrow(1);
            var row = Flex.Row(gap: 0).AlignItems(AlignItems.Stretch).Height(200)
                .Children(Split.Trailing ? [rest, Split.Handle(), sized] : [sized, Split.Handle(), rest]);
            Split.AttachDrag(row);
            return row;
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ThePanesOfASplitter(bool trailing)
    {
        Panes? panes = null;
        MirrorCheck.Same(
            () => (panes = new Panes(trailing)).Mount(),
            hand =>
            {
                var handle = In(hand, Find<SplitterHandleElement>(hand), 0.5f, 0.5f);
                hand.Drag(handle.X, handle.Y, handle.X + 50, handle.Y);
                hand.Look("dragged", panes!.Split.Size);
                Find<SplitterHandleElement>(hand).Focus();
                hand.Press(KeyCode.Right);
                hand.Press(KeyCode.Right, KeyModifiers.Shift);
                hand.Press(KeyCode.Left);
                hand.Look("by the keys", panes.Split.Size);
                // Picked up with a click, which the next one places.
                handle = In(hand, Find<SplitterHandleElement>(hand), 0.5f, 0.5f);
                hand.Click(handle.X, handle.Y);
                hand.Move(handle.X - 40, handle.Y);
                hand.Look("picked up", panes.Split.Size);
                hand.Click(handle.X - 30, handle.Y);
                hand.Look("placed", panes.Split.Size);
            }, height: 200);
    }

    // ──── What keeps its own order: digits ────

    private static (HeadlessSession Session, T Field) Show<T>(T field) where T : Element
    {
        var session = HeadlessSession.Create(300, 200);
        session.Application.LayoutDirection = LayoutDirection.Rtl;
        session.Window.SetRoot(Page(field));
        session.PumpFrames(2);
        if (field is DatePickerElement date) date.AllowTyping = true;
        field.Focus();
        session.PumpFrame();
        return (session, field);
    }

    /// <summary>"31.12.2026" has the day on the left in a Hebrew text too, and an Arabic date has it on the
    /// right: the arrow keys go to the part on that side of the screen in both.</summary>
    [Theory]
    [InlineData("he-IL", true)] [InlineData("ar-EG", false)]
    public void ADatesParts_StandAsTheLanguageWritesThem(string culture, bool dayOnTheLeft)
    {
        var (session, field) = Show(new DatePickerElement { Culture = CultureInfo.GetCultureInfo(culture), Value = new DateOnly(2026, 12, 31) }.Width(180));
        using var _ = session;
        var box = field.WindowBorderBox;

        // The date begins where a line does, on the right, and the chevron is at the left.
        session.Window.Click(box.Right - 16, box.Y + box.Height / 2);
        var right = field.ActiveSegment;
        Assert.False(field.IsOpen);
        Assert.Equal(dayOnTheLeft ? DatePickerElement.Segment.Year : DatePickerElement.Segment.Day, right);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(DatePickerElement.Segment.Month, field.ActiveSegment);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(dayOnTheLeft ? DatePickerElement.Segment.Day : DatePickerElement.Segment.Year, field.ActiveSegment);
        session.Window.PressKey(KeyCode.Right);
        Assert.Equal(DatePickerElement.Segment.Month, field.ActiveSegment);

        session.Window.Click(box.X + 10, box.Y + box.Height / 2);
        Assert.True(field.IsOpen);
    }

    /// <summary>The digits of a time read from the left, and an Arabic word for the afternoon stands on
    /// their left.</summary>
    [Fact]
    public void ATimesParts_StandAsTheLanguageWritesThem()
    {
        var (session, field) = Show(new TimePickerElement { Culture = CultureInfo.GetCultureInfo("ar-EG"), Value = new TimeOnly(14, 30) }.Width(180));
        using var _ = session;
        field.FocusSegment(TimePickerElement.Segment.Minute);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(TimePickerElement.Segment.Hour, field.ActiveSegment);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(TimePickerElement.Segment.Meridiem, field.ActiveSegment);
        session.Window.PressKey(KeyCode.Right);
        session.Window.PressKey(KeyCode.Right);
        Assert.Equal(TimePickerElement.Segment.Minute, field.ActiveSegment);
    }
}
