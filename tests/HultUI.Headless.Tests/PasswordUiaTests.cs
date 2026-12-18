using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Platform.Accessibility.Windows;
using HultUI.Testing;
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
/// Automation on a hidden EDIT (plan 17 round 22 step 10): IsPassword, a value that is not supported,
/// and a keystroke told as the text changed and the value changed with no value. It gave the bullets
/// as value, one a character typed. Its text pattern is a WPF PasswordBox's (step 24): the mask
/// characters only, so NVDA's Backspace reads and says one, where with none it said nothing.</para>
/// </summary>
[SupportedOSPlatform("windows")]
public class PasswordUiaTests
{
    [WindowsFact]
    public void APasswordFieldSaysSo_AndOffersItsMaskAsText_ButNoValue_AsAWin32PasswordEdit()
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

            Assert.Equal((true, true, ReservedNotSupported, ""), Read(bridge, password));
            // The control: an ordinary field still gives its text, so the answers above are the
            // mask and not a bridge that gives nothing.
            Assert.Equal((false, true, "fredrik", "fredrik"), Read(bridge, username));
        }
        finally { bridge.Dispose(); }
    }

    /// <summary>A keystroke and a Backspace in a masked field: the text changed and the value changed,
    /// as a Win32 password edit tells them, and no caret move; a caret key, nothing. The value it answers
    /// stays not supported.</summary>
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

    /// <summary>
    /// NVDA's Backspace in a password field, at the provider calls it makes: the caret from the selection,
    /// a copy moved back a character and expanded to it, read; the key; the caret again, moved. The text is
    /// the mask characters, one a character typed, so what it reads and says is a bullet ("circle"), as in
    /// a WPF PasswordBox. With no text pattern (step 10) it read nothing, and said nothing.
    /// </summary>
    [WindowsFact]
    public void BackspaceInAPasswordField_ReadsAMaskCharacter_FromTextOfOneMaskCharacterACharacter()
    {
        using var session = HeadlessSession.Create(400, 200);
        var password = TextInput.New("").Password();
        session.Window.SetRoot(Flex.Column().Children(password));
        using var reader = HeadlessUiaReader.Install(session.Window);
        session.PumpFrames(3);
        password.Focus();
        session.PumpFrames(2);
        session.Window.TypeText("abc");
        session.PumpFrames(2);
        Assert.Equal("abc", password.Text);

        string bullet = TextInputElement.MaskGlyph.ToString();
        Assert.Equal(("●●●", 3, bullet), OtherThread.Run(() => BackspaceReads(reader.Bridge, password)));

        session.Window.PressKey(KeyCode.Backspace);
        session.PumpFrames(2);
        Assert.Equal("ab", password.Text);
        Assert.Equal(("●●", 2, bullet), OtherThread.Run(() => BackspaceReads(reader.Bridge, password)));
        Assert.True(Read(reader.Bridge, password).IsPassword);
    }

    /// <summary>
    /// Question 92's rule over everything UI Automation can ask a password field holding "secret": every
    /// property, every pattern it offers and all each gives (the value; the document's text, the selection's,
    /// the visible text's, every unit's at every place; every attribute; a search for the value), and the
    /// node behind them. None holds the value or a piece of it: the text is six mask characters.
    /// </summary>
    [WindowsFact]
    public void NothingAPasswordFieldAnswers_HoldsItsValue()
    {
        using var session = HeadlessSession.Create(400, 200);
        var password = TextInput.New("").Password();
        session.Window.SetRoot(Flex.Column().Children(password));
        using var reader = HeadlessUiaReader.Install(session.Window);
        session.PumpFrames(3);
        password.Focus();
        session.PumpFrames(2);
        session.Window.TypeText("secret");
        session.PumpFrames(2);
        Assert.Equal("secret", password.Text);

        var (strings, texts, offered, found) = OtherThread.Run(() => Everything(reader.Bridge, password));
        Assert.All(offered, id => Assert.Contains(id, new[]
        {
            UiaInterop.UIA_ValuePatternId, UiaInterop.UIA_TextPatternId, UiaInterop.UIA_TextPattern2Id, UiaInterop.UIA_ScrollItemPatternId,
        }));
        Assert.Contains(UiaInterop.UIA_TextPatternId, offered);
        Assert.Contains(UiaInterop.UIA_ValuePatternId, offered);
        Assert.False(found);
        Assert.Contains("●●●●●●", texts);
        // Text is only mask characters; nothing else holds the value or three letters of it.
        Assert.All(texts, t => Assert.True(t.All(c => c == TextInputElement.MaskGlyph), $"text '{t}'"));
        var node = reader.Node(password.Id)!;
        strings.AddRange(new[] { node.Name, node.Description, node.Value, node.AutomationId, node.CurrentText?.Text }.OfType<string>());
        string[] pieces = ["sec", "ecr", "cre", "ret"];
        Assert.All(strings.Concat(texts), s => Assert.DoesNotContain(pieces, p => s.Contains(p, StringComparison.OrdinalIgnoreCase)));
        Assert.True(node.IsPassword);
    }

    /// <summary>What NVDA's Backspace reads before the key: the document's text, the caret, and the character
    /// before the caret.</summary>
    private static (string Text, int Caret, string Before) BackspaceReads(WindowsAccessibilityBridge bridge, Element element)
    {
        var provider = TextProvider(bridge, element);
        Assert.Equal(0, provider.GetDocumentRange(out var document));
        string text;
        try { text = TextOf(Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(document))); }
        finally { Marshal.Release(document); }

        var caret = Caret(provider);
        try
        {
            var range = Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(caret));
            int at = range.Start;
            Assert.Equal(at, range.End);
            Assert.Equal(0, range.Move(UiaInterop.TextUnit_Character, -1, out int moved));
            // One character back: this bridge counts a move back as positive, which NVDA turns negative.
            Assert.Equal(1, Math.Abs(moved));
            Assert.Equal(0, range.ExpandToEnclosingUnit(UiaInterop.TextUnit_Character));
            return (text, at, TextOf(range));
        }
        finally { Marshal.Release(caret); }
    }

    /// <summary>Every string UI Automation can have of the field: its properties' (not its text), its value
    /// pattern's, its text pattern's texts, which patterns it offers, and whether a search for the value
    /// found it.</summary>
    private static (List<string> Strings, List<string> Texts, List<int> Offered, bool Found) Everything(
        WindowsAccessibilityBridge bridge, Element element)
    {
        var strings = new List<string>();
        var texts = new List<string>();
        var offered = new List<int>();
        var native = bridge.NativeFragment(element.Id);
        UiaFragment fragment;
        try { fragment = Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native)); }
        finally { Marshal.Release(native); }

        for (int id = 30000; id <= 30200; id++)
        {
            if (fragment.GetPropertyValue(id, out var value) != 0) continue;
            if (value.Vt == 8) strings.Add(value.AsString()!);
            value.Free();
        }
        for (int id = 10000; id <= 10040; id++)
        {
            if (fragment.GetPatternProvider(id, out var pattern) != 0 || pattern == IntPtr.Zero) continue;
            offered.Add(id);
            try
            {
                if (NativeProvider.LogicOf(pattern) is UiaValueProvider valueProvider)
                {
                    Assert.Equal(0, valueProvider.GetValue(out var bstr));
                    strings.Add(Marshal.PtrToStringBSTR(bstr));
                    Marshal.FreeBSTR(bstr);
                }
            }
            finally { Marshal.Release(pattern); }
        }

        var provider = TextProvider(bridge, element);
        Assert.Equal(0, provider.GetDocumentRange(out var document));
        bool found = false;
        try
        {
            var doc = Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(document));
            texts.Add(TextOf(doc));
            for (int attribute = 40000; attribute <= 40050; attribute++)
            {
                if (doc.GetAttributeValue(attribute, out var value) != 0) continue;
                if (value.Vt == 8) strings.Add(value.AsString()!);
                value.Free();
            }
            foreach (var needle in new[] { "secret", "s", "e" })
            {
                var bstr = Marshal.StringToBSTR(needle);
                try
                {
                    Assert.Equal(0, doc.FindText(bstr, 0, 1, out var hit));
                    if (hit != IntPtr.Zero) { found = true; Marshal.Release(hit); }
                }
                finally { Marshal.FreeBSTR(bstr); }
            }
            int length = texts[0].Length;
            for (int unit = UiaInterop.TextUnit_Character; unit <= UiaInterop.TextUnit_Document; unit++)
                for (int at = 0; at <= length; at++)
                {
                    Assert.Equal(0, doc.Clone(out var copy));
                    try
                    {
                        var range = Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(copy));
                        range.MoveEndpointByUnit(UiaInterop.TextPatternRangeEndpoint_End, UiaInterop.TextUnit_Document, -1, out _);
                        range.Move(UiaInterop.TextUnit_Character, at, out _);
                        Assert.Equal(0, range.ExpandToEnclosingUnit(unit));
                        texts.Add(TextOf(range));
                    }
                    finally { Marshal.Release(copy); }
                }
        }
        finally { Marshal.Release(document); }

        var caret = Caret(provider);
        try { texts.Add(TextOf(Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(caret)))); }
        finally { Marshal.Release(caret); }
        Assert.Equal(0, provider.GetVisibleRanges(out var visible));
        foreach (var range in Ranges(visible)) texts.Add(TextOf(range));
        return (strings, texts, offered, found);
    }

    private static UiaTextProvider TextProvider(WindowsAccessibilityBridge bridge, Element element)
    {
        var native = bridge.NativeFragment(element.Id);
        try
        {
            var fragment = Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native));
            Assert.Equal(0, fragment.GetPatternProvider(UiaInterop.UIA_TextPatternId, out var pattern));
            Assert.NotEqual(IntPtr.Zero, pattern);
            try { return Assert.IsType<UiaTextProvider>(NativeProvider.LogicOf(pattern)); }
            finally { Marshal.Release(pattern); }
        }
        finally { Marshal.Release(native); }
    }

    /// <summary>The caret as NVDA takes it: the selection's first range, copied (a native pointer the caller
    /// releases).</summary>
    private static IntPtr Caret(UiaTextProvider provider)
    {
        Assert.Equal(0, provider.GetSelection(out var array));
        var ranges = Ranges(array);
        Assert.Single(ranges);
        Assert.Equal(0, ranges[0].Clone(out var copy));
        return copy;
    }

    /// <summary>A SAFEARRAY of ranges, read and destroyed: the ranges' logic, which outlives the array.</summary>
    private static List<UiaTextRange> Ranges(IntPtr array)
    {
        var ranges = new List<UiaTextRange>();
        try
        {
            Assert.Equal(0, SafeArrayGetUBound(array, 1, out int upper));
            Assert.Equal(0, SafeArrayAccessData(array, out var data));
            for (int i = 0; i <= upper; i++)
                ranges.Add(Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(Marshal.ReadIntPtr(data, i * IntPtr.Size))));
            SafeArrayUnaccessData(array);
        }
        finally { SafeArrayDestroy(array); }
        return ranges;
    }

    private static string TextOf(UiaTextRange range)
    {
        Assert.Equal(0, range.GetText(-1, out var bstr));
        try { return Marshal.PtrToStringBSTR(bstr); }
        finally { Marshal.FreeBSTR(bstr); }
    }

    [DllImport("oleaut32.dll")] private static extern int SafeArrayGetUBound(IntPtr psa, uint dim, out int bound);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayAccessData(IntPtr psa, out IntPtr data);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayUnaccessData(IntPtr psa);
    [DllImport("oleaut32.dll")] private static extern int SafeArrayDestroy(IntPtr psa);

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
