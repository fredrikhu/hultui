using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// What a virtual list's row holds opens its popups as it does anywhere else. The list styles a row it
/// makes itself, and did not hand the row's children their window: a dropdown in a row took a click and
/// opened nothing, and a tooltip never came.
/// </summary>
public sealed class VirtualListRowPopupTests
{
    private static HeadlessSession Show(Func<int, Element> cell, out VirtualListElement<int> list)
    {
        var session = HeadlessSession.Create(400, 300);
        list = VirtualListElement<int>.New().ItemHeight(30).Items(Enumerable.Range(0, 200).ToList())
            .RenderWith(i => Flex.Row().Height(30).Children(cell(i)));
        list.Width(400).Height(300);
        session.Window.SetRoot(Box.New().Children(list));
        session.PumpFrames(2);
        return session;
    }

    private static T Shown<T>(VirtualListElement<int> list, string id) where T : Element =>
        list.Children.SelectMany(row => row.Children).OfType<T>().Single(e => e.AutomationId == id);

    [Theory]
    [InlineData(2)]
    [InlineData(100)]   // a row the list made as it scrolled
    public void ADropdownInARow_Opens(int row)
    {
        using var session = Show(i => Dropdown.New(["One", "Two"], 0).Width(120).AutomationId($"d{i}"), out var list);
        list.ScrollRangeIntoView(row * 30, 30);
        session.PumpFrames(2);

        var dropdown = Shown<DropdownElement>(list, $"d{row}");
        session.Window.Click(dropdown);
        session.PumpFrame();
        Assert.True(dropdown.IsOpen);
    }

    [Fact]
    public void ATooltipInARow_Opens()
    {
        using var session = Show(i => Button.New("Remove").Tooltip($"Removes row {i}").AutomationId($"b{i}"), out var list);
        var at = Shown<ButtonElement>(list, "b3").WindowBorderBox;
        session.Window.MoveMouse(at.X + 5, at.Y + 5);
        session.PumpFrame(TimeSpan.FromMilliseconds(600));
        session.PumpFrame();
        Assert.Contains(session.Window.OverlayContents.SelectMany(o => o.Children).OfType<TextElement>(), t => t.Content == "Removes row 3");
    }
}
