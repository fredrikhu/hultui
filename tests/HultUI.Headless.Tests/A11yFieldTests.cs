// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Reactivity;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A form's fields as the desktop bridges give them (plan 25, step 1.5b): the label, that a field has to be
/// filled in, and what is wrong with it, answered as WinUI's fields answer (plan 24, 7.4) and told when they
/// change. Each change is made three ways, since each reaches the bridges by another path: in the frame's
/// rebuild of the page, on the element itself, and in a frame that also adds a line.
/// </summary>
public class A11yFieldTests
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
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) => Lines.Add($"{atSpiProperty} {Short(path)} {newValue}");
        public void EmitValueChanged(string path, double value) => Lines.Add($"accessible-value {Short(path)}");
        public void EmitRoleChange(string path, uint role) => Lines.Add($"accessible-role {Short(path)} {role}");
        public void EmitStateChanged(string path, string state, bool active) => Lines.Add($"{state} {Short(path)} {active}");
        public void EmitTextChanged(string path, bool insert, int offset, string text) => Lines.Add($"text-changed {Short(path)}");
        public void EmitTextCaretMoved(string path, int offset) => Lines.Add($"text-caret-moved {Short(path)}");
        public void EmitTextSelectionChanged(string path) => Lines.Add($"text-selection-changed {Short(path)}");
        public void EmitAnnouncement(string path, string text, int politeness) => Lines.Add($"announcement {Short(path)}");
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) => Lines.Add($"cache-add {Short(node.Path)}");
        public void EmitCacheRemove(string path) => Lines.Add($"cache-remove {Short(path)}");
    }

    public enum Way { Rebuild, OnTheElement, WithALine }

    /// <summary>A label and its field, among 40 lines of text.</summary>
    private sealed class Page : Component
    {
        public string? Words = "Age";
        public bool Required, ReadOnly, LabelHidden, Extra, TwoFields;
        public string? Error, Description;
        public readonly Ref<TextElement> Label = new();
        public readonly Ref<TextInputElement> Field = new(), Next = new();

        public override Element Build()
        {
            var column = Flex.Column();
            if (Words is not null)
            {
                var label = TextB.New(Words).LabelFor(Field);
                label.AccessibilityHidden = LabelHidden;
                column.AddChild(label.WithRef(Label));
            }
            var field = TextInput.New("12").AccessibleRequired(Required).AccessibleError(Error).ReadOnly(ReadOnly);
            field.AccessibleDescription = Description;
            column.AddChild(field.WithRef(Field));
            if (TwoFields) column.AddChild(TextInput.New("").WithRef(Next));
            for (int i = 0; i < 40; i++) column.AddChild(TextB.New($"Line {i}"));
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

    /// <summary>Makes a change of the page in <paramref name="way"/>, and runs the frames that tell it.</summary>
    private static void Change(HeadlessSession session, Page page, Way way, Action<Page> onThePage)
    {
        onThePage(page);
        if (way == Way.OnTheElement)
        {
            page.Label.Current?.Content = page.Words ?? "";
            var field = page.Field.Current!;
            field.AccessibleRequired = page.Required;
            field.ReadOnly = page.ReadOnly;
            field.AccessibleDescription = page.Description;
            field.AccessibleError = page.Error;
            field.MarkPaintDirty();   // a frame, as what the app draws for it asks for
        }
        else
        {
            page.Extra = way == Way.WithALine && !page.Extra;
            page.Rebuild();
        }
        Settle(session);
    }

    // ── UI Automation ──

    [SupportedOSPlatform("windows")]
    private sealed class UiaRig : IDisposable
    {
        private readonly TestHwnd _hwnd = TestHwnd.Create();
        public readonly HeadlessSession Session = HeadlessSession.Create(800, 600);
        public readonly WindowsAccessibilityBridge Bridge;
        public readonly List<UiaRaised> Raised = [];

        public UiaRig(Page page)
        {
            var window = Session.Window.Window;
            var router = new AccessibilityActionRouter(window);
            var host = new UiaHostBridge(window, router);
            window.SetUiaHostBridge(host);
            window.SetActionRouter(router);
            Bridge = new WindowsAccessibilityBridge(_hwnd.Handle, host) { Raised = Raised.Add };
            Session.Window.InstallAccessibilityBridge(new Active(Bridge));
            Session.Window.SetRoot(page.Mount());
            Settle(Session);
            Raised.Clear();
        }

        public UiaVariant Value(ElementId id, int property)
        {
            var native = Bridge.NativeFragment(id);
            Assert.NotEqual(IntPtr.Zero, native);
            try
            {
                Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native)).GetPropertyValue(property, out var value);
                return value;
            }
            finally { Marshal.Release(native); }
        }

        public bool? Bool(ElementId id, int property) =>
            Value(id, property) is { Vt: UiaVariant.VT_BOOL } value ? value.ShortValue != 0 : null;

        public string? Words(ElementId id, int property)
        {
            var value = Value(id, property);
            try { return value.AsString(); }
            finally { value.Free(); }
        }

        /// <summary>The element whose provider the field answers as its label.</summary>
        public ElementId? LabelOf(ElementId id)
        {
            var value = Value(id, UiaInterop.UIA_LabeledByPropertyId);
            if (value.Vt != UiaVariant.VT_UNKNOWN) return null;
            try { return Assert.IsType<UiaFragment>(NativeProvider.LogicOf(value.PointerValue)).ElementId; }
            finally { Marshal.Release(value.PointerValue); }
        }

        /// <summary>The properties told of <paramref name="id"/> since the last ask, as they were raised.</summary>
        public List<int> Told(ElementId id)
        {
            var told = Raised.Where(r => r.Kind == UiaRaisedKind.Property && r.Element == id).Select(r => r.Id).ToList();
            Raised.Clear();
            return told;
        }

        public void Dispose()
        {
            Bridge.Dispose();
            Session.Dispose();
            _hwnd.Dispose();
        }
    }

    [WindowsTheory]
    [InlineData(Way.Rebuild)]
    [InlineData(Way.OnTheElement)]
    [InlineData(Way.WithALine)]
    [SupportedOSPlatform("windows")]
    public void UIA_AFieldsLabel_IsItsName_AndItsLabeledBy(Way way)
    {
        var page = new Page();
        using var rig = new UiaRig(page);
        var (label, field) = (page.Label.Current!.Id, page.Field.Current!.Id);
        Assert.Equal(("Age", label), (rig.Words(field, UiaInterop.UIA_NamePropertyId), rig.LabelOf(field)));
        Assert.Null(rig.LabelOf(label));

        Change(rig.Session, page, way, p => p.Words = "Your age");
        Assert.Equal([UiaInterop.UIA_NamePropertyId], rig.Told(field));
        Assert.Equal(("Your age", label), (rig.Words(field, UiaInterop.UIA_NamePropertyId), rig.LabelOf(field)));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ALabelTakenAway_OrHiddenFromReaders()
    {
        var page = new Page { LabelHidden = true };
        using var rig = new UiaRig(page);
        var field = page.Field.Current!.Id;
        Assert.Equal(("Age", null), (rig.Words(field, UiaInterop.UIA_NamePropertyId), rig.LabelOf(field)));

        Change(rig.Session, page, Way.Rebuild, p => p.LabelHidden = false);
        Assert.Equal(page.Label.Current!.Id, rig.LabelOf(field));

        rig.Raised.Clear();
        Change(rig.Session, page, Way.Rebuild, p => p.Words = null);
        Assert.Equal(field, page.Field.Current!.Id);
        Assert.Equal([UiaInterop.UIA_NamePropertyId, UiaInterop.UIA_BoundingRectanglePropertyId], rig.Told(field));   // and moved up
        Assert.Equal((null, null), (rig.Words(field, UiaInterop.UIA_NamePropertyId), rig.LabelOf(field)));
    }

    /// <summary>A label's change that moves nothing: no layout walks the tree, and the field is another
    /// element than the one that changed.</summary>
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ALabelsChangeThatLaysOutNothing_IsToldOfItsField()
    {
        var page = new Page();
        using var rig = new UiaRig(page);
        var (label, field) = (page.Label.Current!, page.Field.Current!.Id);

        label.AccessibleName = "Age in years";
        label.MarkPaintDirty();
        Settle(rig.Session);
        Assert.Equal([UiaInterop.UIA_NamePropertyId], rig.Told(field));
        Assert.Equal("Age in years", rig.Words(field, UiaInterop.UIA_NamePropertyId));

        label.LabelFor(new Ref<TextInputElement>());
        label.MarkPaintDirty();
        Settle(rig.Session);
        Assert.Equal([UiaInterop.UIA_NamePropertyId], rig.Told(field));
        Assert.Equal((null, null), (rig.Words(field, UiaInterop.UIA_NamePropertyId), rig.LabelOf(field)));
    }

    [WindowsTheory]
    [InlineData(Way.Rebuild)]
    [InlineData(Way.OnTheElement)]
    [InlineData(Way.WithALine)]
    [SupportedOSPlatform("windows")]
    public void UIA_RequiredAndWhatIsWrong_AreAnswered_AndToldOnce(Way way)
    {
        var page = new Page();
        using var rig = new UiaRig(page);
        var field = page.Field.Current!.Id;
        (bool? Required, bool? Valid, string? Help) Now() => (rig.Bool(field, UiaInterop.UIA_IsRequiredForFormPropertyId),
            rig.Bool(field, UiaInterop.UIA_IsDataValidForFormPropertyId), rig.Words(field, UiaInterop.UIA_HelpTextPropertyId));
        // Every element says it, as WinUI's do.
        Assert.Equal((false, true, null), Now());
        Assert.True(rig.Bool(page.Label.Current!.Id, UiaInterop.UIA_IsDataValidForFormPropertyId));

        Change(rig.Session, page, way, p => p.Required = true);
        Assert.Equal([UiaInterop.UIA_IsRequiredForFormPropertyId], rig.Told(field));
        Assert.Equal((true, true, null), Now());

        Change(rig.Session, page, way, p => p.Error = "Enter your age.");
        Assert.Equal([UiaInterop.UIA_IsDataValidForFormPropertyId, UiaInterop.UIA_HelpTextPropertyId], rig.Told(field));
        Assert.Equal((true, false, "Enter your age."), Now());

        Change(rig.Session, page, way, p => p.Error = "Enter your age in years.");
        Assert.Equal([UiaInterop.UIA_HelpTextPropertyId], rig.Told(field));

        // Both at once: NVDA reads out each HelpText it is told of the focused field, so one.
        Change(rig.Session, page, way, p => (p.Error, p.Description) = (null, "In years."));
        Assert.Equal([UiaInterop.UIA_HelpTextPropertyId, UiaInterop.UIA_IsDataValidForFormPropertyId], rig.Told(field));
        Assert.Equal((true, true, "In years."), Now());

        Change(rig.Session, page, way, p => p.Error = "Enter your age.");
        Assert.Equal((true, false, "Enter your age. In years."), Now());
    }

    /// <summary>A field checked as it is left: its error comes in the frame that moves the focus, before the
    /// focus event, and NVDA read it as the focused field's, then again as the field announced it.</summary>
    [WindowsTheory]
    [InlineData(Way.Rebuild)]
    [InlineData(Way.OnTheElement)]
    [InlineData(Way.WithALine)]
    [SupportedOSPlatform("windows")]
    public void UIA_WhatIsWrongWithAFieldTheFocusLeaves_IsAnswered_AndNotTold(Way way)
    {
        var page = new Page { TwoFields = true };
        using var rig = new UiaRig(page);
        var field = page.Field.Current!.Id;
        string? Help() => rig.Words(field, UiaInterop.UIA_HelpTextPropertyId);
        page.Field.Current!.Focus();
        Settle(rig.Session);
        rig.Raised.Clear();

        page.Next.Current!.Focus();
        Change(rig.Session, page, way, p => p.Error = "Enter your age.");
        Assert.Equal("Enter your age.", Help());
        var told = rig.Told(field);
        Assert.Contains(UiaInterop.UIA_IsDataValidForFormPropertyId, told);
        Assert.DoesNotContain(UiaInterop.UIA_HelpTextPropertyId, told);

        // The same for a description, alone and with the error.
        page.Field.Current!.Focus();
        Settle(rig.Session);
        page.Next.Current!.Focus();
        rig.Raised.Clear();
        Change(rig.Session, page, way, p => (p.Error, p.Description) = (null, "In years."));
        Assert.Equal("In years.", Help());
        Assert.DoesNotContain(UiaInterop.UIA_HelpTextPropertyId, rig.Told(field));

        // Once it is left, and while it has the focus, it is told.
        Change(rig.Session, page, way, p => p.Error = "Enter your age.");
        Assert.Contains(UiaInterop.UIA_HelpTextPropertyId, rig.Told(field));
        page.Field.Current!.Focus();
        Settle(rig.Session);
        rig.Raised.Clear();
        Change(rig.Session, page, way, p => p.Error = "Enter your age in years.");
        Assert.Contains(UiaInterop.UIA_HelpTextPropertyId, rig.Told(field));
    }

    [WindowsTheory]
    [InlineData(Way.Rebuild)]
    [InlineData(Way.OnTheElement)]
    [InlineData(Way.WithALine)]
    [SupportedOSPlatform("windows")]
    public void UIA_ReadOnly_IsAnswered_AndTold(Way way)
    {
        var page = new Page();
        using var rig = new UiaRig(page);
        var field = page.Field.Current!.Id;
        Assert.False(rig.Bool(field, UiaInterop.UIA_ValueIsReadOnlyPropertyId));

        Change(rig.Session, page, way, p => p.ReadOnly = true);
        Assert.Equal([UiaInterop.UIA_ValueIsReadOnlyPropertyId], rig.Told(field));
        Assert.True(rig.Bool(field, UiaInterop.UIA_ValueIsReadOnlyPropertyId));
        Assert.True(rig.Bridge.IsValueReadOnly(field));   // the Value pattern's

        Change(rig.Session, page, way, p => p.ReadOnly = false);
        Assert.Equal([UiaInterop.UIA_ValueIsReadOnlyPropertyId], rig.Told(field));
        Assert.False(rig.Bridge.IsValueReadOnly(field));
    }

    // ── AT-SPI ──

    [Theory]
    [InlineData(Way.Rebuild)]
    [InlineData(Way.OnTheElement)]
    [InlineData(Way.WithALine)]
    public void ATSPI_AField_SaysItsLabel_ThatItIsRequired_AndWhatIsWrong(Way way)
    {
        using var session = HeadlessSession.Create(800, 600);
        var signals = new Signals();
        using var bridge = new LinuxAccessibilityBridge(signals);
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var page = new Page();
        session.Window.SetRoot(page.Mount());
        Settle(session);
        var (label, field) = (page.Label.Current!.Id, page.Field.Current!.Id);
        AtSpiAccessible Published(ElementId id) => ((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + id.Value)!;
        bool Has(int state) => (AtSpiMarshal.StateBits(Published(field)) >> state & 1) != 0;
        List<string> Told()
        {
            var told = signals.Lines.Where(l => l.Contains($" {field.Value} ")).Select(l => l.Replace($" {field.Value} ", ": ")).ToList();
            signals.Lines.Clear();
            return told;
        }
        signals.Lines.Clear();
        Assert.Equal("Age", Published(field).Name);
        Assert.Equal((AtSpiConstants.RelationLabelledBy, label), AtSpiAccessible.RelationOf(Published(field).Node!));
        Assert.Equal((AtSpiConstants.RelationLabelFor, field), AtSpiAccessible.RelationOf(Published(label).Node!));
        Assert.False(Has(AtSpiConstants.StateRequired) || Has(AtSpiConstants.StateInvalidEntry));

        Change(session, page, way, p => p.Words = "Your age");
        Assert.Equal(["accessible-name: Your age"], Told());

        Change(session, page, way, p => p.Required = true);
        Assert.Equal(["required: True"], Told());
        Assert.True(Has(AtSpiConstants.StateRequired));

        Change(session, page, way, p => p.Error = "Enter your age.");
        Assert.Equal(["invalid-entry: True", "accessible-description: Enter your age."], Told());
        Assert.True(Has(AtSpiConstants.StateInvalidEntry));
        Assert.Equal("Enter your age.", Published(field).Description);

        Change(session, page, way, p => (p.Error, p.Description) = (null, "In years."));
        Assert.Equal(["accessible-description: In years.", "invalid-entry: False"], Told());
        Assert.False(Has(AtSpiConstants.StateInvalidEntry));
        Assert.Equal("In years.", Published(field).Description);

        Change(session, page, way, p => p.ReadOnly = true);
        Assert.Equal(["read-only: True", "editable: False"], Told());
        Assert.True(Has(AtSpiConstants.StateReadOnly) && !Has(AtSpiConstants.StateEditable));
        Change(session, page, way, p => p.ReadOnly = false);
        Assert.Equal(["read-only: False", "editable: True"], Told());
    }

    // ── What it costs ──

    /// <summary>A field told wrong as it is typed in makes its one node again, and builds no tree; a label's
    /// new words walk the elements in place.</summary>
    [Fact]
    public void AChange_BuildsNoTree()
    {
        using var session = HeadlessSession.Create(800, 600);
        using var bridge = new LinuxAccessibilityBridge(new Signals());
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var page = new Page();
        session.Window.SetRoot(page.Mount());
        Settle(session);
        var window = session.Window.Window;
        int builds = window.AccessibilityTreesBuilt;
        Change(session, page, Way.OnTheElement, p => (p.Error, p.Required) = ("Enter your age.", true));
        Change(session, page, Way.OnTheElement, p => p.Words = "Your age");
        Change(session, page, Way.Rebuild, p => (p.Error, p.Words) = (null, "Age"));
        page.Label.Current!.LabelFor(new Ref<TextInputElement>()).MarkPaintDirty();
        Settle(session);
        Assert.Null(AtSpiAccessible.RelationOf(((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + page.Field.Current!.Id.Value)!.Node!));
        Assert.Equal(builds, window.AccessibilityTreesBuilt);
    }
}
