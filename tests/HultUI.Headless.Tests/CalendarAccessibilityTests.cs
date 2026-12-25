// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere: nothing
// here reaches a bus.
#pragma warning disable CA1416
using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A calendar's days, to a reader. The calendar draws them itself, and told a reader only the chosen date:
/// nothing said which day the arrow keys were on, and a finger with TalkBack found no day to press (plan 25,
/// step 3.6). They are a list's items now: the month's days in order, and after them the two arrows.
/// </summary>
public class CalendarAccessibilityTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static CalendarElement Calendar(DateOnly? selected = null)
    {
        var calendar = MonthCalendar.New(selected ?? Today);
        calendar.Culture = CultureInfo.InvariantCulture;
        calendar.Today = Today;
        return calendar;
    }

    private static HeadlessSession Show(Element element, out HeadlessAccessibilityBridge bridge)
    {
        var session = HeadlessSession.Create(500, 500);
        bridge = session.Window.InstallAccessibilityBridge(new HeadlessAccessibilityBridge());
        session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(element));
        session.PumpFrames(2);
        return session;
    }

    /// <summary>What a day is called, where it is and whether it can be chosen all change with a property set
    /// from code.</summary>
    [Fact]
    public void ANewRangeCultureOrFirstDay_IsToldToo()
    {
        var calendar = Calendar();
        using var session = Show(calendar, out var bridge);
        Assert.True(Node(bridge, calendar).Children[30].IsEnabled);
        calendar.MaxDate = new DateOnly(2026, 12, 30);
        session.PumpFrame();
        Assert.False(Node(bridge, calendar).Children[30].IsEnabled);

        float x = Node(bridge, calendar).Children[0].BoundingRect.X;
        calendar.FirstDayOfWeek = DayOfWeek.Tuesday;   // the 1st is a Tuesday
        session.PumpFrame();
        Assert.True(Node(bridge, calendar).Children[0].BoundingRect.X < x);

        calendar.Culture = CultureInfo.GetCultureInfo("sv-SE");
        session.PumpFrame();
        Assert.Equal("tisdag 1 december 2026", Node(bridge, calendar).Children[0].Name);
    }

    private static AccessibilityNode Node(HeadlessAccessibilityBridge bridge, Element element) =>
        Find(bridge.CurrentTree!, element.Id) ?? throw new Xunit.Sdk.XunitException("no node for the calendar");

    private static AccessibilityNode? Find(AccessibilityNode node, ElementId id)
    {
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    private static string? Current(AccessibilityNode node) => node.CurrentItem < 0 ? null : node.Children[node.CurrentItem].Name;

    [Fact]
    public void ItsDays_AreItsItems_WhereTheyAreDrawn()
    {
        var calendar = Calendar(new DateOnly(2026, 12, 9));
        calendar.MaxDate = new DateOnly(2026, 12, 30);
        using var session = Show(calendar, out var bridge);
        var node = Node(bridge, calendar);

        Assert.Equal(31 + 2, node.Children.Count);
        Assert.Equal("Tuesday, 01 December 2026", node.Children[0].Name);
        Assert.Equal("Wednesday, 23 December 2026, today", node.Children[22].Name);
        Assert.Equal(["Previous month", "Next month"], node.Children.Skip(31).Select(c => c.Name));
        Assert.Equal([8], node.Children.Index().Where(c => c.Item.IsSelected == true).Select(c => c.Index));
        Assert.Equal([30], node.Children.Index().Where(c => !c.Item.IsEnabled).Select(c => c.Index));

        // A press in the middle of an item's box is a press on that day, or on that arrow.
        foreach (int item in new[] { 0, 22, 29 })
        {
            Press(session, node.Children[item]);
            Assert.Equal(new DateOnly(2026, 12, item + 1), calendar.SelectedDate);
        }
        Press(session, node.Children[31]);
        Assert.Equal(new DateOnly(2026, 11, 1), calendar.DisplayMonth);
        Press(session, node.Children[32]);
        Press(session, node.Children[32]);
        Assert.Equal(new DateOnly(2027, 1, 1), calendar.DisplayMonth);
    }

    /// <summary>A press in the middle of a node's box.</summary>
    private static void Press(HeadlessSession session, AccessibilityNode node)
    {
        var box = node.BoundingRect;
        session.Window.Click(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    [Fact]
    public void TheDayTheKeyboardIsOn_IsItsCurrentItem()
    {
        var calendar = Calendar();
        using var session = Show(calendar, out var bridge);
        calendar.Focus();
        session.PumpFrame();
        Assert.Equal("Wednesday, 23 December 2026, today", Current(Node(bridge, calendar)));

        int trees = session.Window.AccessibilityTreesBuilt;
        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Equal("Thursday, 24 December 2026", Current(Node(bridge, calendar)));
        // Within the month one item's place changes, and no tree is built for it.
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);

        session.Window.PressKey(KeyCode.PageDown);
        session.PumpFrame();
        Assert.Equal("Sunday, 24 January 2027", Current(Node(bridge, calendar)));
        session.Window.PressKey(KeyCode.Down);
        session.PumpFrame();
        Assert.Equal("Sunday, 31 January 2027", Current(Node(bridge, calendar)));
        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Equal("Monday, 01 February 2027", Current(Node(bridge, calendar)));
        Assert.Equal(28 + 2, Node(bridge, calendar).Children.Count);
    }

    /// <summary>An open date field keeps the keyboard focus and hands the calendar its keys: a reader's focus
    /// is on the day, as it is on the row of a dropdown's open list, and back on the field once it closes.</summary>
    [Fact]
    public void AnOpenDateFieldsCalendar_HasTheReadersFocus()
    {
        var field = DatePicker.New(Today);
        field.Culture = CultureInfo.InvariantCulture;
        field.Today = Today;
        using var session = HeadlessSession.Create(500, 500);
        var bridge = session.Window.InstallAccessibilityBridge(new HeadlessAccessibilityBridge());
        session.Window.SetRoot(Flex.Column().Children(field.AccessibleName("From")));
        session.PumpFrames(2);
        field.Focus();
        session.PumpFrame();
        Assert.Equal(field.Id, bridge.FocusedNode?.ElementId);

        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(3);
        Assert.Equal(field.Calendar!.Id, bridge.FocusedNode?.ElementId);
        session.Window.PressKey(KeyCode.Left);
        session.PumpFrame();
        Assert.Equal("Tuesday, 22 December 2026", Current(Node(bridge, field.Calendar!)));

        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(3);
        Assert.Equal(new DateOnly(2026, 12, 22), field.Value);
        Assert.Equal(field.Id, bridge.FocusedNode?.ElementId);
    }

    /// <summary>An app that rebuilds its view hands the calendar a new one with the same date: that told the
    /// reader of a change, and with days as items it would build the whole tree again each time.</summary>
    [Fact]
    public void ARebuildThatChangesNothing_BuildsNoTree()
    {
        var calendar = Calendar();
        using var session = Show(calendar, out var bridge);
        int trees = session.Window.AccessibilityTreesBuilt;
        calendar.PatchFrom(Calendar());
        session.PumpFrame();
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);

        calendar.PatchFrom(Calendar(new DateOnly(2026, 12, 9)));
        session.PumpFrame();
        Assert.Equal([8], Node(bridge, calendar).Children.Index().Where(c => c.Item.IsSelected == true).Select(c => c.Index));
    }

    [Fact]
    public void AReader_PicksADay_AndTurnsTheMonth()
    {
        var calendar = Calendar();
        using var session = Show(calendar, out _);
        var router = session.Window.InstallActionRouter();
        router.InvokeElement(VirtualItemId.For(calendar.Id, 4));
        session.PumpFrame();
        Assert.Equal(new DateOnly(2026, 12, 5), calendar.SelectedDate);

        router.InvokeElement(VirtualItemId.For(calendar.Id, 32));   // "Next month"
        session.PumpFrame();
        Assert.Equal(new DateOnly(2027, 1, 1), calendar.DisplayMonth);
    }
}
