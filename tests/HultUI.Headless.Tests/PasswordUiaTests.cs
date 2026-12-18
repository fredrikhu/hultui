using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// What UI Automation is told about a masked field, at the provider calls it makes. Any process
/// in the session can make them, not only a screen reader, so the value pattern handing out the
/// text was a password readable by anything that asked.
///
/// <para>The value comes two ways — the snapshot behind <c>GetPropertyValue</c>, and the live
/// element behind the value pattern — and both are checked, because they were two leaks.</para>
///
/// <para>A masked field answers as a Win32 password edit (ES_PASSWORD) does, measured with UI
/// Automation on a hidden EDIT (plan 17 round 22 step 10): IsPassword, no text pattern, a value that
/// is not supported, and a keystroke told as the text changed and the value changed with no value.
/// It gave the bullets, as text and as value, one a character typed.</para>
/// </summary>
[SupportedOSPlatform("windows")]
public class PasswordUiaTests
{
    [WindowsFact]
    public void APasswordFieldSaysSo_AndOffersNoTextAndNoValue_AsAWin32PasswordEdit()
    {
        using var hwnd = TestHwnd.Create();
        using var host = HandleWindowHost.Create(hwnd.Handle);
        var bridge = Assert.IsType<WindowsAccessibilityBridge>(AccessibilityBridgeFactory.Create(host.Application.PrimaryWindow));
        try
        {
            var username = TextInput.New("fredrik");
            var password = TextInput.New("hunter2").Password();
            var root = Box.New().Children(username, password);
            host.Application.SetRoot(root);
            var tree = AccessibilityTreeBuilder.Build(root);
            bridge.ApplyChanges(AccessibilityTreeDiffer.Diff(null, tree), tree);

            Assert.Equal((true, false, ReservedNotSupported, ""), Read(bridge, password));
            // The control: an ordinary field still gives its text, so the answers above are the
            // mask and not a bridge that gives nothing.
            Assert.Equal((false, true, "fredrik", "fredrik"), Read(bridge, username));
        }
        finally { bridge.Dispose(); }
    }

    /// <summary>A keystroke and a Backspace in a masked field: the text changed and the value changed,
    /// as a Win32 password edit tells them, and no caret move in text it offers no pattern for; a caret
    /// key, nothing. The value it answers stays not supported.</summary>
    [WindowsFact]
    public void AKeyInAPasswordField_IsToldAsTheTextChanged_WithNoValueAndNoCaret()
    {
        using var session = HeadlessSession.Create(400, 200);
        var password = TextInput.New("hunter2").Password();
        var plain = TextInput.New("fredrik");
        session.Window.SetRoot(Flex.Column().Children(plain, password));
        using var reader = HeadlessUiaReader.Install(session.Window);
        session.PumpFrames(3);
        password.Focus();
        password.CursorPosition = 7;
        session.PumpFrames(3);

        foreach (var key in new Action[] { () => session.Window.TypeText("x"), () => session.Window.PressKey(KeyCode.Backspace) })
        {
            reader.Clear();
            key();
            session.PumpFrames(2);
            var told = reader.Raised.Where(e => e.Element == password.Id).Select(e => (e.Kind, e.Id)).ToList();
            Assert.Equal(
            [
                (HeadlessUiaEventKind.Property, UiaInterop.UIA_ValueValuePropertyId),
                (HeadlessUiaEventKind.Event, UiaInterop.UIA_Text_TextChangedEventId),
            ], told);
        }
        Assert.Equal("hunter2", password.Text);

        reader.Clear();
        session.Window.PressKey(KeyCode.Left);
        session.PumpFrames(2);
        Assert.DoesNotContain(reader.Raised, e => e.Element == password.Id);

        // The plain field still tells its caret.
        plain.Focus();
        session.PumpFrames(2);
        reader.Clear();
        session.Window.TypeText("q");
        session.PumpFrames(2);
        Assert.Contains(reader.Raised, e => e.Element == plain.Id && e.Id == UiaInterop.UIA_Text_TextSelectionChangedEventId);
    }

    private const string ReservedNotSupported = "<not supported>";

    private static (bool IsPassword, bool OffersText, string? Property, string Pattern) Read(WindowsAccessibilityBridge bridge, Element element)
    {
        var native = bridge.NativeFragment(element.Id);
        UiaFragment fragment;
        try { fragment = Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native)); }
        finally { Marshal.Release(native); }

        Assert.Equal(0, fragment.GetPropertyValue(UiaInterop.UIA_IsPasswordPropertyId, out var isPassword));
        Assert.Equal(UiaVariant.VT_BOOL, isPassword.Vt);

        Assert.Equal(0, fragment.GetPatternProvider(UiaInterop.UIA_TextPatternId, out var text));
        Assert.Equal(0, fragment.GetPatternProvider(UiaInterop.UIA_TextPattern2Id, out var text2));
        Assert.Equal(text == IntPtr.Zero, text2 == IntPtr.Zero);
        if (text != IntPtr.Zero) Marshal.Release(text);
        if (text2 != IntPtr.Zero) Marshal.Release(text2);

        Assert.Equal(0, fragment.GetPropertyValue(UiaInterop.UIA_ValueValuePropertyId, out var value));
        string? property;
        if (value.Vt == UiaVariant.VT_UNKNOWN)
        {
            UiaInterop.UiaGetReservedNotSupportedValue(out var notSupported);
            Assert.Equal(notSupported, value.PointerValue);
            property = ReservedNotSupported;
        }
        else property = value.AsString();
        value.Free();

        Assert.Equal(0, fragment.GetPatternProvider(UiaInterop.UIA_ValuePatternId, out var pattern));
        Assert.NotEqual(IntPtr.Zero, pattern);
        string fromPattern;
        try
        {
            var provider = Assert.IsType<UiaValueProvider>(NativeProvider.LogicOf(pattern));
            Assert.Equal(0, provider.GetValue(out var bstr));
            fromPattern = Marshal.PtrToStringBSTR(bstr);
            Marshal.FreeBSTR(bstr);
        }
        finally { Marshal.Release(pattern); }

        return (isPassword.ShortValue != 0, text != IntPtr.Zero, property, fromPattern);
    }
}
