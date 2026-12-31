using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Platform.Accessibility.Linux;
using Xunit;

namespace HultUI.Platform.Accessibility.Linux.Tests;

/// <summary>
/// The state set an accessible reports. Expandable and expanded were defined and never sent,
/// so Orca read an expander, a tree folder, a dropdown and a menu-bar title as plain buttons,
/// open or not.
/// </summary>
public class AtSpiStateTests
{
    private static ulong Bits(Element element)
    {
        var root = BoxElement.New();
        root.AddChild(element);
        var tree = AccessibilityTreeBuilder.Build(root);
        var node = tree.Children[0];
        return AtSpiMarshal.StateBits(AtSpiAccessible.From(node, isWindow: false, AtSpiConstants.WindowPath, 0, 1f));
    }

    private static bool Has(ulong bits, int state) => (bits & (1ul << state)) != 0;

    [Fact]
    public void AClosedExpanderIsExpandable_AndAnOpenOneExpandedToo()
    {
        var closed = Bits(Expander.New("Details", TextElement.New("More")));
        Assert.True(Has(closed, AtSpiConstants.StateExpandable));
        Assert.False(Has(closed, AtSpiConstants.StateExpanded));

        var open = Bits(Expander.New("Details", TextElement.New("More")).DefaultExpanded());
        Assert.True(Has(open, AtSpiConstants.StateExpandable));
        Assert.True(Has(open, AtSpiConstants.StateExpanded));
    }

    /// <summary>A form's field: the first states of ours in the set's second word.</summary>
    [Fact]
    public void AFieldIsRequired_AndInvalidWhenSomethingIsWrongWithIt()
    {
        var plain = Bits(TextInputElement.New(""));
        Assert.False(Has(plain, AtSpiConstants.StateRequired) || Has(plain, AtSpiConstants.StateInvalidEntry));
        var required = Bits(TextInputElement.New("").AccessibleRequired());
        Assert.True(Has(required, AtSpiConstants.StateRequired));
        Assert.False(Has(required, AtSpiConstants.StateInvalidEntry));
        var wrong = Bits(TextInputElement.New("").AccessibleError("Enter your age."));
        Assert.True(Has(wrong, AtSpiConstants.StateInvalidEntry));
        Assert.Equal(plain, wrong & ~(1ul << AtSpiConstants.StateInvalidEntry));
    }

    /// <summary>A field said neither, and Orca takes a text that is not editable for a read-only one.</summary>
    [Fact]
    public void AFieldIsEditable_OrReadOnly()
    {
        foreach (var (field, readOnly) in new (Element, Element)[]
        {
            (TextInputElement.New("a"), TextInputElement.New("a").ReadOnly()),
            (TextAreaElement.New("a"), TextAreaElement.New("a").ReadOnly()),
            (RichTextEditorElement.New(), RichTextEditorElement.New().ReadOnly()),
            (TimePicker.New(new TimeOnly(9, 30)), TimePicker.New(new TimeOnly(9, 30)).ReadOnly()),
        })
        {
            Assert.Equal((true, false), (Has(Bits(field), AtSpiConstants.StateEditable), Has(Bits(field), AtSpiConstants.StateReadOnly)));
            Assert.Equal((false, true), (Has(Bits(readOnly), AtSpiConstants.StateEditable), Has(Bits(readOnly), AtSpiConstants.StateReadOnly)));
        }
        var date = Bits(DatePicker.New(new DateOnly(2026, 12, 23)).ReadOnly());
        Assert.True(Has(date, AtSpiConstants.StateReadOnly));
        Assert.True(Has(Bits(ColorPicker.New(Color.Red).ReadOnly()), AtSpiConstants.StateReadOnly));
        Assert.False(Has(Bits(ButtonElement.New("Save")), AtSpiConstants.StateEditable));
    }

    /// <summary>GTK says it of a label whose text can be selected; a field's goes without saying.</summary>
    [Fact]
    public void ASelectableLabelsText_IsSelectable()
    {
        Assert.True(Has(Bits(TextElement.New("words").Selectable()), AtSpiConstants.StateSelectableText));
        Assert.False(Has(Bits(TextElement.New("words")), AtSpiConstants.StateSelectableText));
        Assert.False(Has(Bits(TextInputElement.New("words")), AtSpiConstants.StateSelectableText));
    }

    [Fact]
    public void ANodeThatCannotOpenIsNeither()
    {
        var bits = Bits(ButtonElement.New("Save"));
        Assert.False(Has(bits, AtSpiConstants.StateExpandable));
        Assert.False(Has(bits, AtSpiConstants.StateExpanded));
    }

    /// <summary>The selected state came from IsToggled, which no tab and no radio button ever
    /// carried: Orca never heard either one called selected.</summary>
    [Fact]
    public void ASelectedTabIsSelected_AndAnotherOnlySelectable()
    {
        var open = Bits(Box.New().AccessibleRole(AccessibilityRole.Tab).AccessibleName("General").AccessibleSelected(true));
        Assert.True(Has(open, AtSpiConstants.StateSelectable));
        Assert.True(Has(open, AtSpiConstants.StateSelected));

        var other = Bits(Box.New().AccessibleRole(AccessibilityRole.Tab).AccessibleName("Inbox").AccessibleSelected(false));
        Assert.True(Has(other, AtSpiConstants.StateSelectable));
        Assert.False(Has(other, AtSpiConstants.StateSelected));
    }

    /// <summary>A menu an app draws with elements: a menu of menu items whose action is a click. A
    /// menu item had no action, so a reader could not run one. Not selectable (2026-11-16): a reader
    /// said "selected" on every entry, and a menu's entry is no choice of a set; the entry the keyboard
    /// is on has the focus.</summary>
    [Fact]
    public void AMenusEntry_RunsAsAClick_AndIsNotSelectable()
    {
        var root = BoxElement.New();
        var menu = Box.New().AccessibleRole(AccessibilityRole.Menu);
        menu.AddChild(Box.New().AccessibleRole(AccessibilityRole.MenuItem).AccessibleName("Add"));
        root.AddChild(menu);

        var menuNode = AccessibilityTreeBuilder.Build(root).Children[0];
        Assert.Equal(AtSpiConstants.RoleMenu, AtSpiAccessible.RoleOf(menuNode));
        var entry = AtSpiAccessible.From(menuNode.Children[0], isWindow: false, AtSpiConstants.WindowPath, 0, 1f);
        Assert.Equal(AtSpiConstants.RoleMenuItem, AtSpiAccessible.RoleOf(menuNode.Children[0]));
        Assert.Equal(AtSpiActionKind.Click, entry.Action);
        Assert.False(Has(AtSpiMarshal.StateBits(entry), AtSpiConstants.StateSelectable));
    }

    /// <summary>The window patches a menu's entry the pointer reached into the tree, and the bridge
    /// sends no state-changed:selected for it (a menu's entry has no selected state), and no new
    /// snapshot.</summary>
    [Fact]
    public void TheEntryThePointerReached_IsNotToldAsSelected()
    {
        var root = BoxElement.New();
        var menu = Box.New().AccessibleRole(AccessibilityRole.Menu);
        var item = Box.New().AccessibleRole(AccessibilityRole.MenuItem).AccessibleName("Add").AccessibleSelected(false);
        menu.AddChild(item);
        root.AddChild(menu);
        var tree = AccessibilityTreeBuilder.Build(root);
        var signals = new SignalRecorder();
        var bridge = new LinuxAccessibilityBridge(signals);
        bridge.ApplyChanges(AccessibilityTreeDiffer.Diff(null, tree), tree);
        signals.Lines.Clear();

        item.AccessibleSelected(true);
        var selected = AccessibilityTreeBuilder.Build(root);
        var patch = new TreeDiff();
        patch.PropertyChanged.Add(new PropertyChange(selected.Children[0].Children[0], AccessibilityProperties.IsSelected));
        bridge.ApplyPatchedProperties(patch, selected);

        Assert.DoesNotContain(signals.Lines, l => l.StartsWith("state-changed:selected ", StringComparison.Ordinal));
        Assert.DoesNotContain(signals.Lines, l => l.StartsWith("cache-add ", StringComparison.Ordinal));
    }

    [Fact]
    public void AChosenRadioButton_IsChecked_NotSelected()
    {
        // As GTK's and a browser's: Orca reads the checked state, and said "not selected" of the chosen one.
        ulong on = Bits(new RadioButtonElement { Label = "On", IsChecked = true }), off = Bits(new RadioButtonElement { Label = "Off" });
        Assert.True(Has(on, AtSpiConstants.StateChecked));
        Assert.False(Has(off, AtSpiConstants.StateChecked));
        foreach (ulong bits in new[] { on, off })
        {
            Assert.True(Has(bits, AtSpiConstants.StateCheckable));
            Assert.False(Has(bits, AtSpiConstants.StateSelectable));
            Assert.False(Has(bits, AtSpiConstants.StateSelected));
        }
    }
}
