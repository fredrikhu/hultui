using System.Runtime.Versioning;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// What UI Automation hears when Space chooses a radio button that has the focus. NVDA listens for the
/// ElementSelected event alone and said nothing (plan 25, step 3.6, heard in the reader VM). That a list's row
/// raises none, <see cref="A11yListSelectionTests"/> holds.
/// </summary>
[SupportedOSPlatform("windows")]
public class A11yRadioButtonTests
{
    private const int ElementSelected = UiaInterop.UIA_SelectionItem_ElementSelectedEventId;

    private static int Selected(HeadlessUiaReader reader, Element element) =>
        reader.Raised.Count(e => e.Kind == HeadlessUiaEventKind.Event && e.Id == ElementSelected && e.Element == element.Id);

    [WindowsFact]
    public void Chosen_IsToldSelected_Once_AndTheOneItReplaced_IsNot()
    {
        using var session = HeadlessSession.Create(400, 300);
        var off = RadioButton.New("g", true, "Off");
        var on = RadioButton.New("g", false, "On");
        session.Window.SetRoot(Flex.Column().Children(off, on));
        session.PumpFrames(2);
        using var reader = HeadlessUiaReader.Install(session.Window);
        session.PumpFrames(2);
        on.Focus();
        session.PumpFrames(2);
        reader.Clear();

        session.Window.PressKey(KeyCode.Space);
        session.PumpFrames(2);

        Assert.True(on.IsChecked);
        Assert.Equal(1, Selected(reader, on));
        Assert.Equal(0, Selected(reader, off));
        // The property change of both stays: other clients listen for that.
        Assert.Equal(2, reader.Raised.Count(e => e.Kind == HeadlessUiaEventKind.Property && e.Id == HeadlessUiaReader.IsSelectedProperty));
    }
}
