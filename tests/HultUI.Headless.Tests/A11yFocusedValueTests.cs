using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// What UI Automation hears when a key changes the control that has the focus, for the two that a reader
/// on Windows was silent about (plan 25, step 3.6, heard in the reader VM). NVDA listens for a radio
/// button's ElementSelected event alone. Narrator reads a changed Value of a spinner, and of an Edit
/// only what its text pattern tells, which a time field has none of. That a list's row raises no
/// ElementSelected, <see cref="A11yListSelectionTests"/> holds.
/// </summary>
[SupportedOSPlatform("windows")]
public class A11yFocusedValueTests
{
    private static HeadlessSession Show(params Element[] elements)
    {
        var session = HeadlessSession.Create(400, 400);
        session.Window.SetRoot(Flex.Column(gap: 8).Children(elements));
        session.PumpFrames(2);
        return session;
    }

    private static int Raised(HeadlessUiaReader reader, HeadlessUiaEventKind kind, int id, Element element) =>
        reader.Raised.Count(e => e.Kind == kind && e.Id == id && e.Element == element.Id);

    private static int ControlType(HeadlessUiaReader reader, Element element)
    {
        var native = reader.Bridge.NativeFragment(element.Id);
        Assert.NotEqual(IntPtr.Zero, native);
        try
        {
            Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native))
                .GetPropertyValue(UiaInterop.UIA_ControlTypePropertyId, out var type);
            return type.IntValue;
        }
        finally { Marshal.Release(native); }
    }

    [WindowsFact]
    public void ARadioButtonChosen_IsToldSelected_Once_AndTheOneItReplaced_IsNot()
    {
        var off = RadioButton.New("g", true, "Off");
        var on = RadioButton.New("g", false, "On");
        using var session = Show(off, on);
        using var reader = HeadlessUiaReader.Install(session.Window);
        on.Focus();
        session.PumpFrames(2);
        reader.Clear();

        session.Window.PressKey(KeyCode.Space);
        session.PumpFrames(2);

        const int selected = UiaInterop.UIA_SelectionItem_ElementSelectedEventId;
        Assert.True(on.IsChecked);
        Assert.Equal(1, Raised(reader, HeadlessUiaEventKind.Event, selected, on));
        Assert.Equal(0, Raised(reader, HeadlessUiaEventKind.Event, selected, off));
        // The property change of both stays: other clients listen for that.
        Assert.Equal(1, Raised(reader, HeadlessUiaEventKind.Property, HeadlessUiaReader.IsSelectedProperty, on));
        Assert.Equal(1, Raised(reader, HeadlessUiaEventKind.Property, HeadlessUiaReader.IsSelectedProperty, off));
    }

    [WindowsFact]
    public void ATimeField_IsASpinner_WhoseNewTimeIsToldAsItsValue()
    {
        var time = TimePicker.New(new TimeOnly(9, 30)).AccessibleName("At");
        var none = TimePicker.New(null).AccessibleName("Until");
        using var session = Show(time, none);
        using var reader = HeadlessUiaReader.Install(session.Window);
        time.Focus();
        session.PumpFrames(2);
        Assert.Equal(UiaInterop.UIA_SpinnerControlTypeId, ControlType(reader, time));
        Assert.Equal(UiaInterop.UIA_SpinnerControlTypeId, ControlType(reader, none));
        reader.Clear();

        session.Window.PressKey(KeyCode.Up);
        session.PumpFrames(2);

        Assert.Equal(new TimeOnly(10, 30), time.Value);
        Assert.Equal(1, Raised(reader, HeadlessUiaEventKind.Property, UiaInterop.UIA_ValueValuePropertyId, time));
    }

    [WindowsFact]
    public void AFieldWithText_StaysAnEdit_EmptyOrNot()
    {
        Element[] fields =
        [
            TextInput.New("").AccessibleName("Name"), TextInput.New("abc").ReadOnly().AccessibleName("Fixed"),
            TextInput.New("secret").Password().AccessibleName("Password"), TextArea.New("one").AccessibleName("Notes"),
        ];
        using var session = Show(fields);
        using var reader = HeadlessUiaReader.Install(session.Window);
        session.PumpFrames(2);
        Assert.All(fields, f => Assert.Equal(UiaInterop.UIA_EditControlTypeId, ControlType(reader, f)));
    }
}
