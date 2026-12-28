// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;
using HultUI.Core.RichText;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// Headings as the desktop bridges give them (plan 25, step 1.5a): a heading's level is UI Automation's
/// HeadingLevel and AT-SPI's <c>level</c> attribute, answered and told when it changes; a dialog's title
/// is one; and a heading in the rich text editor is told in its text, as Word (UIA's StyleId) and
/// LibreOffice (AT-SPI's <c>paragraph-style</c>) tell theirs.
/// </summary>
public class A11yHeadingTests
{
    private sealed class Active(IAccessibilityBridge inner) : IAccessibilityBridge, IEagerItemsLimit
    {
        public int MaxEagerVirtualItems => AccessibilityTreeBuilder.MaxEagerVirtualItemsOf(inner);
        public bool IsActive => true;
        public void ApplyChanges(TreeDiff diff, AccessibilityNode root) => inner.ApplyChanges(diff, root);
        public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root) => inner.ApplyPatchedProperties(patch, root);
        public void NotifyFocusChanged(AccessibilityNode? focused) => inner.NotifyFocusChanged(focused);
        public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous) => inner.NotifyFocusChanged(focused, previous);
        public void NotifyChangesApplied(AccessibilityNode root) => inner.NotifyChangesApplied(root);
    }

    private sealed class Signals : IAtSpiSignals
    {
        public readonly List<string> Lines = [];
        private static string Short(string path) => path[(path.LastIndexOf('/') + 1)..];
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) => Lines.Add($"children-changed {Short(childPath)}");
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) => Lines.Add($"property-change:{atSpiProperty} {Short(path)} {newValue}");
        public void EmitValueChanged(string path, double value) => Lines.Add($"property-change:accessible-value {Short(path)}");
        public void EmitRoleChange(string path, uint role) => Lines.Add($"property-change:accessible-role {Short(path)} {role}");
        public void EmitAttributeChange(string path, string attribute, string value) => Lines.Add($"attributes-changed:{attribute} {Short(path)} {value}");
        public void EmitStateChanged(string path, string state, bool active) => Lines.Add($"state-changed:{state} {Short(path)}");
        public void EmitTextChanged(string path, bool insert, int offset, string text) => Lines.Add($"text-changed {Short(path)}");
        public void EmitTextCaretMoved(string path, int offset) => Lines.Add($"text-caret-moved {Short(path)}");
        public void EmitTextSelectionChanged(string path) => Lines.Add($"text-selection-changed {Short(path)}");
        public void EmitAnnouncement(string path, string text, int politeness) => Lines.Add($"announcement {Short(path)}");
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) => Lines.Add($"cache-add {Short(node.Path)}");
        public void EmitCacheRemove(string path) => Lines.Add($"cache-remove {Short(path)}");
    }

    /// <summary>A page whose title's level a rebuild changes, as an app's does, with a line that comes and
    /// goes with it when asked: then the frame walks the elements in place.</summary>
    private sealed class Page : Component
    {
        public int Level = 1;
        public bool Extra;
        public readonly Ref<TextElement> Title = new();

        public override Element Build()
        {
            var column = Flex.Column().Children(TextB.New("Reports").Heading(Level).WithRef(Title), TextB.New("Body"));
            if (Extra) column.AddChild(TextB.New("Extra"));
            return column;
        }

        public void Rebuild() => MarkDirty();
    }

    private static void Settle(HeadlessSession session)
    {
        session.PumpFrames(2);
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
        session.PumpFrame(TimeSpan.FromMilliseconds(120));
    }

    [SupportedOSPlatform("windows")]
    private sealed class UiaRig : IDisposable
    {
        private readonly TestHwnd _hwnd = TestHwnd.Create();
        public readonly HeadlessSession Session = HeadlessSession.Create(800, 600);
        public readonly WindowsAccessibilityBridge Bridge;
        public readonly List<UiaRaised> Raised = [];

        public UiaRig()
        {
            var window = Session.Window.Window;
            var router = new AccessibilityActionRouter(window);
            var host = new UiaHostBridge(window, router);
            window.SetUiaHostBridge(host);
            window.SetActionRouter(router);
            Bridge = new WindowsAccessibilityBridge(_hwnd.Handle, host) { Raised = Raised.Add };
            Session.Window.InstallAccessibilityBridge(new Active(Bridge));
        }

        public UiaFragment Fragment(ElementId id)
        {
            var native = Bridge.NativeFragment(id);
            Assert.NotEqual(IntPtr.Zero, native);
            try { return Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native)); }
            finally { Marshal.Release(native); }
        }

        public int Property(ElementId id, int property)
        {
            Fragment(id).GetPropertyValue(property, out var value);
            Assert.Equal(UiaVariant.VT_I4, value.Vt);
            return value.IntValue;
        }

        public UiaTextProvider Text(ElementId id)
        {
            Assert.Equal(0, Fragment(id).GetPatternProvider(UiaInterop.UIA_TextPattern2Id, out var native));
            try { return Assert.IsType<UiaTextProvider>(NativeProvider.LogicOf(native)); }
            finally { Marshal.Release(native); }
        }

        public void Dispose()
        {
            Bridge.Dispose();
            Session.Dispose();
            _hwnd.Dispose();
        }
    }

    // ── A heading's level ──

    [WindowsTheory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public void UIA_AHeading_AnswersItsLevel_AndAChangeRaisesIt(bool withALine)
    {
        using var rig = new UiaRig();
        var page = new Page();
        rig.Session.Window.SetRoot(page.Mount());
        Settle(rig.Session);
        var title = page.Title.Current!.Id;
        // As WinUI's TextBlock with a HeadingLevel: a text, with 80051 to 80059 for level 1 to 9.
        Assert.Equal((UiaInterop.UIA_TextControlTypeId, 80051),
            (rig.Property(title, UiaInterop.UIA_ControlTypePropertyId), rig.Property(title, UiaInterop.UIA_HeadingLevelPropertyId)));
        rig.Raised.Clear();

        page.Level = 3;
        page.Extra = withALine;
        page.Rebuild();
        Settle(rig.Session);
        Assert.Contains(new UiaRaised(UiaRaisedKind.Property, UiaInterop.UIA_HeadingLevelPropertyId, title), rig.Raised);
        Assert.DoesNotContain(rig.Raised, r => r.Id == UiaInterop.UIA_ControlTypePropertyId);
        Assert.Equal(80053, rig.Property(title, UiaInterop.UIA_HeadingLevelPropertyId));

        // Anything else has none, and says so as WinUI's elements do.
        page.Level = 0;
        page.Rebuild();
        Settle(rig.Session);
        Assert.Equal(80050, rig.Property(title, UiaInterop.UIA_HeadingLevelPropertyId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATSPI_AHeading_HasALevel_AndAChangeSendsIt(bool withALine)
    {
        using var session = HeadlessSession.Create(800, 600);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var page = new Page();
        session.Window.SetRoot(page.Mount());
        Settle(session);
        var title = page.Title.Current!.Id;
        AtSpiAccessible Published() => ((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + title.Value)!;
        Assert.Equal((AtSpiConstants.RoleHeading, "1"), (Published().Role, AtSpiAccessible.LevelOf(Published().Node!)));
        signals.Lines.Clear();

        page.Level = 3;
        page.Extra = withALine;
        page.Rebuild();
        Settle(session);
        Assert.Contains($"attributes-changed:level {title.Value} 3", signals.Lines);
        Assert.DoesNotContain(signals.Lines, l => l.Contains("accessible-role"));
        Assert.Equal("3", AtSpiAccessible.LevelOf(Published().Node!));

        // No heading any more: the attribute is gone, told as 0. With no value, libatspi would tell a client
        // that caches attributes nothing of this object's again.
        signals.Lines.Clear();
        page.Level = 0;
        page.Rebuild();
        Settle(session);
        Assert.Equal([$"property-change:accessible-role {title.Value} {AtSpiConstants.RoleLabel}", $"attributes-changed:level {title.Value} 0"],
            signals.Lines.Where(l => l.Contains($" {title.Value}")));
        Assert.Null(AtSpiAccessible.LevelOf(Published().Node!));
    }

    // ── A dialog's title ──

    [Fact]
    public void ADialogsTitle_IsAHeading()
    {
        using var session = HeadlessSession.Create(800, 600);
        session.Window.SetRoot(TextB.New("Body"));
        session.PumpFrames(2);

        _ = Dialog.Confirm(session.Window.Window, "Delete the report?", "It cannot be undone.");
        Settle(session);

        var dialog = session.Window.FindByRole(AccessibilityRole.Dialog, "Delete the report?")!;
        var title = session.Window.FindByRole(AccessibilityRole.Heading, "Delete the report?")!;
        Assert.NotNull(dialog);
        Assert.Equal(2, title.Element.HeadingLevel);
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Heading, "It cannot be undone."));
    }

    // ── Headings in rich text ──

    private static readonly RichDocument Notes = new(
    [
        RichBlock.Heading(1, "Meeting"),
        RichBlock.Paragraph("First line."),
        RichBlock.Paragraph("Second line."),
        RichBlock.Heading(2, "Decisions"),
        RichBlock.Paragraph("Third line."),
        RichBlock.Heading(2, "To do"),
    ]);

    private const int Format = UiaInterop.TextUnit_Format, Paragraph = UiaInterop.TextUnit_Paragraph;
    private const int Start = UiaInterop.TextPatternRangeEndpoint_Start, End = UiaInterop.TextPatternRangeEndpoint_End;

    [SupportedOSPlatform("windows")]
    private static UiaTextRange Take(IntPtr native)
    {
        Assert.NotEqual(IntPtr.Zero, native);
        return Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(native));
    }

    [SupportedOSPlatform("windows")]
    private static string TextOf(UiaTextRange range)
    {
        Assert.Equal(0, range.GetText(-1, out var bstr));
        try { return Marshal.PtrToStringBSTR(bstr); }
        finally { Marshal.FreeBSTR(bstr); }
    }

    /// <summary>The range's StyleId: its number, or which of UIA's reserved objects.</summary>
    [SupportedOSPlatform("windows")]
    private static object Style(UiaTextRange range)
    {
        Assert.Equal(0, range.GetAttributeValue(UiaInterop.UIA_StyleIdAttributeId, out var value));
        if (value.Vt == UiaVariant.VT_I4) return value.IntValue;
        Assert.Equal(UiaVariant.VT_UNKNOWN, value.Vt);
        UiaInterop.UiaGetReservedMixedAttributeValue(out var mixed);
        UiaInterop.UiaGetReservedNotSupportedValue(out var notSupported);
        try { return value.PointerValue == mixed ? "mixed" : value.PointerValue == notSupported ? "not supported" : "?"; }
        finally { Marshal.Release(value.PointerValue); }
    }

    [SupportedOSPlatform("windows")]
    private static UiaTextRange Document(UiaRig rig, Element editor)
    {
        Assert.Equal(0, rig.Text(editor.Id).GetDocumentRange(out var native));
        return Take(native);
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ARichTextsHeadings_AreAStyleOfTheirParagraphs()
    {
        using var rig = new UiaRig();
        var editor = RichTextEditor.New(Notes).AccessibleName("Notes").Width(400).Height(400);
        rig.Session.Window.SetRoot(Flex.Column().Children(editor));
        Settle(rig.Session);

        var r = Document(rig, editor);
        Assert.Equal("mixed", Style(r));
        Assert.Equal(0, r.ExpandToEnclosingUnit(Paragraph));
        var read = new List<(string, object)>();
        int moved;
        do
        {
            read.Add((TextOf(r).TrimEnd('\n'), Style(r)));
            Assert.Equal(0, r.Move(Paragraph, 1, out moved));
        }
        while (moved == 1);
        Assert.Equal(
        [
            ("Meeting", 70001), ("First line.", 70012), ("Second line.", 70012),
            ("Decisions", 70002), ("Third line.", 70012), ("To do", 70002),
        ], read);

        // The caret's: a range of no length has the style of the paragraph it stands in.
        Assert.Equal(0, r.MoveEndpointByUnit(End, Paragraph, -10, out _));
        Assert.Equal(0, r.MoveEndpointByUnit(End, UiaInterop.TextUnit_Character, 3, out _));
        Assert.Equal(("Mee", 70001), (TextOf(r), Style(r)));
        Assert.Equal(0, r.MoveEndpointByUnit(Start, UiaInterop.TextUnit_Character, 3, out _));
        Assert.Equal(("", 70001), (TextOf(r), Style(r)));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ARichTextsFormatUnit_IsAHeading_OrTheTextBetweenTwo()
    {
        using var rig = new UiaRig();
        var editor = RichTextEditor.New(Notes).AccessibleName("Notes").Width(400).Height(400);
        rig.Session.Window.SetRoot(Flex.Column().Children(editor));
        Settle(rig.Session);

        var r = Document(rig, editor);
        Assert.Equal(0, r.ExpandToEnclosingUnit(Format));
        var read = new List<string>();
        int moved;
        do
        {
            read.Add(TextOf(r));
            Assert.NotEqual("mixed", Style(r));
            Assert.Equal(0, r.Move(Format, 1, out moved));
        }
        while (moved == 1);
        string[] parts = ["Meeting\n", "First line.\nSecond line.\n", "Decisions\n", "Third line.\n", "To do"];
        Assert.Equal(parts, read);

        Assert.Equal(0, r.Move(Format, -3, out moved));
        Assert.Equal((3, parts[1]), (moved, TextOf(r)));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ARichTextsHeadings_AreFoundByLevel()
    {
        using var rig = new UiaRig();
        var editor = RichTextEditor.New(Notes).AccessibleName("Notes").Width(400).Height(400);
        rig.Session.Window.SetRoot(Flex.Column().Children(editor));
        Settle(rig.Session);
        var r = Document(rig, editor);

        string? Find(int style, bool backward)
        {
            Assert.Equal(0, r.FindAttribute(UiaInterop.UIA_StyleIdAttributeId, UiaVariant.FromInt(style), backward ? 1 : 0, out var native));
            return native == IntPtr.Zero ? null : TextOf(Take(native));
        }
        Assert.Equal("Meeting\n", Find(70001, backward: false));
        Assert.Equal("Decisions\n", Find(70002, backward: false));
        Assert.Equal("To do", Find(70002, backward: true));
        Assert.Null(Find(70003, backward: false));

        // Within the range only, and as much of a heading as is in it.
        Assert.Equal(0, r.MoveEndpointByUnit(Start, UiaInterop.TextUnit_Character, 4, out _));
        Assert.Equal("ing\n", Find(70001, backward: false));
        Assert.Equal(0, r.MoveEndpointByUnit(Start, Paragraph, 1, out _));
        Assert.Null(Find(70001, backward: false));
    }

    /// <summary>The other attributes of a rich text, each in the VARIANT UI Automation gives it, and the format
    /// unit, which walks the runs: a reader's "next change of format".</summary>
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ARichTextsFonts_AreAttributes_AndTheirRunsAreItsFormatUnit()
    {
        using var rig = new UiaRig();
        var bold = new RichMarks(InlineStyle.Bold);
        var editor = RichTextEditor.New(new RichDocument(
        [
            RichBlock.Paragraph("One bold word", new RichSpan(4, 4, bold)), RichBlock.Paragraph("Bold", new RichSpan(0, 4, bold)),
            RichBlock.Paragraph("plain"),
        ])).FontFamily("Inter, sans-serif").FontSize(16).AccessibleName("Letter").Width(400).Height(400);
        rig.Session.Window.SetRoot(Flex.Column().Children(editor));
        Settle(rig.Session);

        object Get(UiaTextRange range, int id)
        {
            Assert.Equal(0, range.GetAttributeValue(id, out var value));
            if (value.AsObject() is { } told)
            {
                value.Free();
                return told;
            }
            Assert.Equal(UiaVariant.VT_UNKNOWN, value.Vt);
            Marshal.Release(value.PointerValue);
            return "reserved";
        }
        var r = Document(rig, editor);
        Assert.Equal("Inter", Get(r, UiaInterop.UIA_FontNameAttributeId));
        Assert.Equal(12.0, Get(r, UiaInterop.UIA_FontSizeAttributeId));
        Assert.Equal(false, Get(r, UiaInterop.UIA_IsItalicAttributeId));
        Assert.Equal("Paragraph", Get(r, UiaInterop.UIA_StyleNameAttributeId));
        Assert.Equal("reserved", Get(r, UiaInterop.UIA_FontWeightAttributeId));

        Assert.Equal(0, r.ExpandToEnclosingUnit(Format));
        var read = new List<(string, object)>();
        int moved;
        do
        {
            read.Add((TextOf(r), Get(r, UiaInterop.UIA_FontWeightAttributeId)));
            Assert.Equal(0, r.Move(Format, 1, out moved));
        }
        while (moved == 1);
        Assert.Equal([("One ", 400), ("bold", 700), (" word\n", 400), ("Bold\n", 700), ("plain", 400)], read);

        r = Document(rig, editor);
        Assert.Equal(0, r.FindAttribute(UiaInterop.UIA_FontWeightAttributeId, UiaVariant.FromInt(700), 1, out var native));
        Assert.Equal("Bold\n", TextOf(Take(native)));
        Assert.Equal(0, r.FindAttribute(UiaInterop.UIA_IsItalicAttributeId, UiaVariant.FromBool(true), 0, out native));
        Assert.Equal(IntPtr.Zero, native);
    }

    /// <summary>Text with no kinds of paragraph says so, and its format unit stays a word.</summary>
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_AnyOtherText_HasNoStyle()
    {
        using var rig = new UiaRig();
        var area = TextArea.New("one two\nthree").AccessibleName("Area").Width(400).Height(200);
        rig.Session.Window.SetRoot(Flex.Column().Children(area));
        Settle(rig.Session);

        var r = Document(rig, area);
        Assert.Equal("not supported", Style(r));
        Assert.Equal(0, r.FindAttribute(UiaInterop.UIA_StyleIdAttributeId, UiaVariant.FromInt(70001), 0, out var none));
        Assert.Equal(IntPtr.Zero, none);
        Assert.Equal(0, r.ExpandToEnclosingUnit(Format));
        Assert.Equal("one ", TextOf(r));
    }

    private static (string? Style, int Start, int End) StyleRun(AccessibleText text, int offset)
    {
        var (attributes, start, end) = AtSpiText.GetAttributeRun(text, offset, includeDefaults: true);
        return (attributes.FirstOrDefault(a => a.Name == "paragraph-style").Value, start, end);
    }

    [Fact]
    public void ATSPI_ARichTextsHeadings_AreAParagraphStyle_AndAnEditMovesThem()
    {
        using var session = HeadlessSession.Create(800, 600);
        using var bridge = new LinuxAccessibilityBridge(new Signals());
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var editor = RichTextEditor.New(Notes).AccessibleName("Notes").Width(400).Height(400);
        session.Window.SetRoot(Flex.Column().Children(editor));
        Settle(session);

        AccessibleText Text() => ((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + editor.Id.Value)!.CurrentText!;
        Assert.Equal(("Heading 1", 0, 8), StyleRun(Text(), 3));
        Assert.Equal((null, 8, 33), StyleRun(Text(), 8));
        Assert.Equal(("Heading 2", 33, 43), StyleRun(Text(), 40));
        Assert.Equal(("Heading 2", 55, 60), StyleRun(Text(), 999));

        // A caret move's text shares the tables of the one before it; an edit's has its own.
        editor.Focus();
        session.Window.PressKey(KeyCode.End, KeyModifiers.Ctrl);
        Settle(session);
        Assert.Equal(60, Text().Caret);
        Assert.Equal(("Heading 1", 0, 8), StyleRun(Text(), 3));
        session.Window.PressKey(KeyCode.Home, KeyModifiers.Ctrl);
        Settle(session);
        Assert.Equal(0, Text().Caret);
        session.Window.TypeText("The ");
        Settle(session);
        Assert.Equal("The Meeting", Text().Text.Split('\n')[0]);
        Assert.Equal(("Heading 1", 0, 12), StyleRun(Text(), 10));
    }
}
