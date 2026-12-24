// The AT-SPI bridge is Linux's, but with its signals recorded instead of sent it runs anywhere:
// nothing here reaches a bus.
#pragma warning disable CA1416
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Localization;
using HultUI.Core.Reactivity;
using HultUI.Platform.Accessibility.Linux;
using HultUI.Platform.Accessibility.Windows;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// The language of the app's words and of a part in another, as the desktop bridges give it (plan 25, step
/// 3.4): UI Automation's Culture and AT-SPI's Locale, for an element, for what is inside it and for the
/// items of its lists; and of a field's text only what the app says of the field, since the user wrote it.
/// </summary>
public sealed class A11yLanguageTests : IDisposable
{
    private const int Swedish = 0x041D, French = 0x040C, German = 0x0407;

    public void Dispose() => Strings.Language = null;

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

    private sealed class NoSignals : IAtSpiSignals
    {
        public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) { }
        public void EmitPropertyChange(string path, string atSpiProperty, string newValue) { }
        public void EmitValueChanged(string path, double value) { }
        public void EmitRoleChange(string path, uint role) { }
        public void EmitStateChanged(string path, string state, bool active) { }
        public void EmitTextChanged(string path, bool insert, int offset, string text) { }
        public void EmitTextCaretMoved(string path, int offset) { }
        public void EmitTextSelectionChanged(string path) { }
        public void EmitAnnouncement(string path, string text, int politeness) { }
        public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) { }
        public void EmitCacheRemove(string path) { }
    }

    /// <summary>A page in the app's language with a part in <see cref="Part"/>: a layout box, which has no node
    /// of its own, with a text, a field and a list in it.</summary>
    private sealed class Page : Component
    {
        public string? Part = "fr";
        public int Items = 3;
        public bool Extra;
        public readonly Ref<TextElement> Title = new(), Quote = new();
        public readonly Ref<TextAreaElement> Note = new(), Translation = new();
        public readonly Ref<VirtualListElement<string>> List = new();

        public override Element Build()
        {
            var part = Flex.Column().Language(Part).Children(
                TextB.New("Bonjour").WithRef(Quote),
                TextArea.New("Bonne nuit").Height(60).WithRef(Translation),
                VirtualListElement<string>.New().ItemHeight(20).Height(100)
                    .RenderWith(t => Flex.Row().Children(TextB.New(t)))
                    .Items(Enumerable.Range(1, Items).Select(i => $"mot {i}").ToList()).WithRef(List));
            if (Extra) part.AddChild(TextB.New("Salut"));
            return Flex.Column().Children(TextB.New("Reports").WithRef(Title), TextArea.New("God natt").Height(60).WithRef(Note), part);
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
        public readonly Page Page = new();

        public UiaRig(int items = 3)
        {
            var window = Session.Window.Window;
            var router = new AccessibilityActionRouter(window);
            var host = new UiaHostBridge(window, router);
            window.SetUiaHostBridge(host);
            window.SetActionRouter(router);
            Bridge = new WindowsAccessibilityBridge(_hwnd.Handle, host) { Raised = Raised.Add };
            Session.Window.InstallAccessibilityBridge(new Active(Bridge));
            Page.Items = items;
            Session.Window.SetRoot(Page.Mount());
            Settle(Session);
        }

        private UiaFragment Fragment(ElementId id)
        {
            var native = Bridge.NativeFragment(id);
            Assert.NotEqual(IntPtr.Zero, native);
            try { return Assert.IsType<UiaFragment>(NativeProvider.LogicOf(native)); }
            finally { Marshal.Release(native); }
        }

        /// <summary>The element's Culture; null when the bridge leaves it to UI Automation, which says 0.</summary>
        public int? Culture(ElementId id)
        {
            Assert.Equal(0, Fragment(id).GetPropertyValue(UiaInterop.UIA_CulturePropertyId, out var value));
            return value.Vt == UiaVariant.VT_I4 ? value.IntValue : null;
        }

        /// <summary>The same of item <paramref name="index"/> of the page's list.</summary>
        public int? ItemCulture(int index)
        {
            Assert.Equal(0, new UiaVirtualItem(Bridge, Page.List.Current!.Id, index)
                .GetPropertyValue(UiaInterop.UIA_CulturePropertyId, out var value));
            return value.Vt == UiaVariant.VT_I4 ? value.IntValue : null;
        }

        /// <summary>The Culture of a field's text; null for UI Automation's "not supported".</summary>
        public int? TextCulture(ElementId id)
        {
            Assert.Equal(0, Fragment(id).GetPatternProvider(UiaInterop.UIA_TextPattern2Id, out var native));
            IntPtr range = IntPtr.Zero;
            try
            {
                Assert.Equal(0, Assert.IsType<UiaTextProvider>(NativeProvider.LogicOf(native)).GetDocumentRange(out range));
                Assert.Equal(0, Assert.IsType<UiaTextRange>(NativeProvider.LogicOf(range))
                    .GetAttributeValue(UiaInterop.UIA_CultureAttributeId, out var value));
                if (value.Vt == UiaVariant.VT_I4) return value.IntValue;
                UiaInterop.UiaGetReservedNotSupportedValue(out var notSupported);
                Assert.Equal((UiaVariant.VT_UNKNOWN, notSupported), (value.Vt, value.PointerValue));
                Marshal.Release(value.PointerValue);
                return null;
            }
            finally
            {
                Marshal.Release(native);
                if (range != IntPtr.Zero) Marshal.Release(range);
            }
        }

        public void Dispose()
        {
            Bridge.Dispose();
            Session.Dispose();
            _hwnd.Dispose();
        }
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_AnAppThatSaysNoLanguage_TellsNone()
    {
        using var rig = new UiaRig();
        Assert.Null(rig.Culture(rig.Page.Title.Current!.Id));
        Assert.Null(rig.Culture(rig.Page.Note.Current!.Id));
        Assert.Null(rig.TextCulture(rig.Page.Note.Current!.Id));
    }

    [WindowsTheory]
    [InlineData(3)]       // items with nodes of their own
    [InlineData(3000)]    // items served on demand
    [SupportedOSPlatform("windows")]
    public void UIA_ThePartInAnotherLanguage_SaysIt_AndTheRestTheApps(int items)
    {
        Strings.Language = "sv";
        using var rig = new UiaRig(items);
        var page = rig.Page;
        Assert.Equal((Swedish, French), (rig.Culture(page.Title.Current!.Id), rig.Culture(page.Quote.Current!.Id)));
        Assert.Equal((Swedish, French), (rig.Culture(page.Note.Current!.Id), rig.Culture(page.Translation.Current!.Id)));
        Assert.Equal((French, French), (rig.Culture(page.List.Current!.Id), rig.ItemCulture(1)));

        // The user may have written what a field holds, in any language.
        Assert.Equal((null, French), (rig.TextCulture(page.Note.Current!.Id), rig.TextCulture(page.Translation.Current!.Id)));
    }

    /// <summary>The part has no node, so what is told is told by those inside it.</summary>
    [WindowsTheory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public void UIA_APartThatChangesLanguage_IsToldByWhatIsInIt(bool withALine)
    {
        using var rig = new UiaRig();
        var page = rig.Page;
        var quote = page.Quote.Current!.Id;
        rig.Raised.Clear();

        page.Part = "de-DE";
        page.Extra = withALine;
        page.Rebuild();
        Settle(rig.Session);
        Assert.Contains(new UiaRaised(UiaRaisedKind.Property, UiaInterop.UIA_CulturePropertyId, quote), rig.Raised);
        Assert.DoesNotContain(rig.Raised, r => r.Id == UiaInterop.UIA_CulturePropertyId && r.Element == page.Title.Current!.Id);
        Assert.Equal((German, German), (rig.Culture(quote), rig.TextCulture(page.Translation.Current!.Id)));

        page.Part = null;
        page.Rebuild();
        Settle(rig.Session);
        Assert.Null(rig.Culture(quote));
    }

    /// <summary>Set on the element itself, with no rebuild: the elements are walked against the tree the
    /// readers have, and no tree is built for it.</summary>
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ALanguageSetInPlace_IsToldByWhatIsInIt()
    {
        using var rig = new UiaRig();
        var page = rig.Page;
        var quote = page.Quote.Current!.Id;
        rig.Raised.Clear();
        int trees = rig.Session.Window.AccessibilityTreesBuilt;

        page.Quote.Current!.Parent!.Language = "de";
        Settle(rig.Session);
        Assert.Equal([quote, page.Translation.Current!.Id, page.List.Current!.Id],
            rig.Raised.Where(r => r.Id == UiaInterop.UIA_CulturePropertyId).Select(r => r.Element!.Value).Take(3));
        Assert.Equal((German, German), (rig.Culture(quote), rig.ItemCulture(1)));
        Assert.Equal(trees, rig.Session.Window.AccessibilityTreesBuilt);
    }

    // ── A table, whose cells have no nodes but in the row that holds the focus ──

    private sealed class TablePage : Component
    {
        private TableView<string>? _table;
        public TableView<string> Table => _table ??= new(
        [
            new TableColumn<string> { Id = "word", Header = "Mot", Width = 120, Text = w => w },
            new TableColumn<string> { Id = "length", Header = "Longueur", Width = 90, Text = w => $"{w.Length}" },
        ], MarkDirty);
        public readonly Ref<VirtualListElement<string>> List = new();
        public override Element Build() => Flex.Column().FlexGrow(1).Language("fr").Children(
            Table.List(["pomme", "poire", "cerise"]).FlexGrow(1).WithRef(List));
    }

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void UIA_ATablesCells_AreInItsLanguage()
    {
        AccessibilityClients.Force = true;
        try
        {
            using var rig = new UiaRig();
            var page = new TablePage();
            rig.Session.Window.SetRoot(page.Mount());
            Settle(rig.Session);
            var table = page.List.Current!.Id;
            var cell = new UiaTableCell(rig.Bridge, table, 1, rig.Bridge.TableOf(table)!.Columns!.KeyOf(0));
            Assert.Equal(0, cell.GetPropertyValue(UiaInterop.UIA_NamePropertyId, out var name));
            Assert.Equal("poire", name.AsString());
            Assert.Equal(0, cell.GetPropertyValue(UiaInterop.UIA_CulturePropertyId, out var value));
            Assert.Equal((UiaVariant.VT_I4, French), (value.Vt, value.IntValue));
        }
        finally { AccessibilityClients.Force = null; }
    }

    [Fact]
    public void ATSPI_ATablesCells_AreInItsLanguage()
    {
        using var session = HeadlessSession.Create(800, 600);
        using var bridge = new LinuxAccessibilityBridge(new NoSignals());
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var page = new TablePage();
        session.Window.SetRoot(page.Mount());
        Settle(session);
        IAtSpiTree tree = bridge;
        var table = tree.Find(AtSpiConstants.AccessiblePathPrefix + page.List.Current!.Id.Value)!;
        var row = tree.Find(table.ChildPathAt(1)!)!;
        var cell = tree.Find(row.ChildPathAt(0)!)!;
        Assert.Equal(("poire", null, "fr"), (cell.Name, cell.Node, cell.Language));
    }

    [WindowsTheory]
    [InlineData("sv", Swedish)]
    [InlineData("sv-SE", Swedish)]
    [InlineData("zh-Hant-TW", 0x0404)]
    [InlineData("tlh", null)]      // Klingon: a language Windows has no number for
    [InlineData("sv-Qaaa", null)]
    [SupportedOSPlatform("windows")]
    public void UIA_ATag_IsWindowsNumberForIt(string tag, int? number) => Assert.Equal(number, UiaInterop.LocaleOf(tag));

    [Theory]
    [InlineData(3)]
    [InlineData(3000)]
    public void ATSPI_AnObjectsLocale_IsItsPartsLanguage_ElseTheApps_ElseNone(int items)
    {
        using var session = HeadlessSession.Create(800, 600);
        using var bridge = new LinuxAccessibilityBridge(new NoSignals());
        session.Window.InstallAccessibilityBridge(new Active(bridge));
        var page = new Page { Items = items };
        session.Window.SetRoot(page.Mount());
        Settle(session);
        AtSpiAccessible At(ElementId id) => ((IAtSpiTree)bridge).Find(AtSpiConstants.AccessiblePathPrefix + id.Value)!;
        string LocaleOf(ElementId id) => AtSpiAccessible.LocaleOf(At(id).Language);

        // It was the culture numbers are written in, for every object.
        Assert.Equal(("", "fr.UTF-8"), (LocaleOf(page.Title.Current!.Id), LocaleOf(page.Quote.Current!.Id)));
        Strings.Language = "pt-BR";
        Assert.Equal(("pt_BR.UTF-8", "fr.UTF-8"), (LocaleOf(page.Title.Current!.Id), LocaleOf(page.Quote.Current!.Id)));
        Assert.Equal("fr.UTF-8", LocaleOf(VirtualItemId.For(page.List.Current!.Id, 1)));

        // What a text run's "language" is: the field's own alone.
        Assert.Equal((null, "fr"), (At(page.Note.Current!.Id).Language, At(page.Translation.Current!.Id).Language));

        page.Part = "de";
        page.Rebuild();
        Settle(session);
        Assert.Equal("de.UTF-8", LocaleOf(page.Quote.Current!.Id));
    }

    [Theory]
    [InlineData("sv", "sv.UTF-8")]
    [InlineData("sv-se", "sv_SE.UTF-8")]
    [InlineData("es-419", "es_419.UTF-8")]
    [InlineData("zh-Hant-TW", "zh_TW.UTF-8")]
    [InlineData("zh-Hant", "zh.UTF-8")]
    [InlineData("de-1996", "de.UTF-8")]
    [InlineData("en-x-us", "en.UTF-8")]
    public void ATSPI_ATag_IsALocaleOfItsLanguageAndRegion(string tag, string locale) =>
        Assert.Equal(locale, AtSpiAccessible.LocaleOf(tag));
}
