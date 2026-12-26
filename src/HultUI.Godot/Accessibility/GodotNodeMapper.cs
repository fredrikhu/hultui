using HultUI.Core.Accessibility;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using Role = Godot.AccessibilityServer.AccessibilityRole;

namespace HultUI.Godot.Accessibility;

/// <summary>One node of HultUI's tree as Godot's accessibility has it. It reads the node and its parents alone.</summary>
/// <remarks>Godot hands its elements to AccessKit, which tells UI Automation on Windows and AT-SPI on Linux. A container
/// there is no stop of the reader's: what is in it is read as its parent's.</remarks>
internal static class GodotNodeMapper
{
    /// <summary>
    /// Whether a reader is told of the node. Not of a scroll bar, whose view it can scroll; of a picture with no name; nor
    /// of what is drawn inside a control that has a name, which says it already. A control in there is still told.
    /// </summary>
    public static bool IsTold(AccessibilityNode node, bool covered) => node.Role switch
    {
        AccessibilityRole.ScrollBar => false,
        AccessibilityRole.Image when string.IsNullOrEmpty(node.Name) && string.IsNullOrEmpty(node.Description) => false,
        _ => !covered || IsControl(node.Role),
    };

    /// <summary>Whether what is drawn inside the node is said by its name.</summary>
    public static bool Covers(AccessibilityNode node) =>
        !string.IsNullOrEmpty(node.Name) && (node.Role == AccessibilityRole.Alert || (IsControl(node.Role) && !IsField(node)));

    /// <summary>Whether it is typed in: also a combo box that is a field with a list.</summary>
    private static bool IsField(AccessibilityNode node) =>
        node.Role == AccessibilityRole.TextInput || node is { Role: AccessibilityRole.ComboBox, OffersText: true };

    /// <summary>Whether it is a list, whose items a reader counts.</summary>
    public static bool IsCounted(AccessibilityNode node) => node.Role is AccessibilityRole.List or AccessibilityRole.Table;

    private static bool IsControl(AccessibilityRole role) => role is AccessibilityRole.TextInput or AccessibilityRole.Slider
        or AccessibilityRole.SpinButton or AccessibilityRole.Button or AccessibilityRole.Link or AccessibilityRole.Checkbox
        or AccessibilityRole.RadioButton or AccessibilityRole.Switch or AccessibilityRole.Tab or AccessibilityRole.ListItem
        or AccessibilityRole.Row or AccessibilityRole.TreeItem or AccessibilityRole.MenuItem or AccessibilityRole.ColumnHeader
        or AccessibilityRole.ComboBox;

    /// <summary>Whether the node's text is told line by line, with its caret: a field's, or a document's.</summary>
    public static bool TellsText(AccessibilityNode node, bool atSpi) => (atSpi && IsFieldOfOneValue(node))
        || (!node.IsPassword && node.OffersText && (IsField(node) || node.Role == AccessibilityRole.Document));

    /// <summary>Whether it is a field with a value and no text, as a time field. On Windows it is a spin button, as in
    /// HultUI's own bridge: NVDA and Narrator say the new value of one, and not of a field. AT-SPI has no value there but a
    /// number: so it is a field, with its value as its line.</summary>
    public static bool IsFieldOfOneValue(AccessibilityNode node) =>
        node is { Role: AccessibilityRole.TextInput, IsPassword: false, OffersText: false } && !string.IsNullOrEmpty(node.Value);

    /// <param name="node">A node that is told.</param>
    /// <param name="place">Its place in its set, from 0, or -1.</param>
    /// <param name="setSize">How many the set it holds has, or -1.</param>
    /// <param name="scrolls">Whether it is in something that scrolls.</param>
    /// <param name="atSpi"><see cref="IGodotElements.ThroughAtSpi"/>.</param>
    public static GodotNode Map(AccessibilityNode node, int place, int setSize, bool scrolls, bool atSpi)
    {
        var words = HultUIStrings.Current;
        string name = node.Name ?? "", value = node.Value ?? "", roleWords = "";
        var states = GodotStates.None;
        bool? selected = null, toggled = node.IsToggled;
        Role role;
        switch (node.Role)
        {
            case AccessibilityRole.Button: role = Role.Button; break;
            case AccessibilityRole.Link: role = Role.Link; break;
            case AccessibilityRole.Checkbox: role = Role.CheckBox; toggled ??= false; break;
            case AccessibilityRole.Switch: role = Role.CheckButton; toggled ??= false; break;
            case AccessibilityRole.RadioButton:
                role = Role.RadioButton;
                toggled = node.IsSelected == true || node.IsToggled == true;
                break;
            case AccessibilityRole.Slider: role = Role.Slider; break;
            case AccessibilityRole.SpinButton: role = Role.SpinButton; break;
            case AccessibilityRole.ProgressBar: role = Role.ProgressIndicator; break;
            case AccessibilityRole.ComboBox:
                // Godot has no role for it. It makes its own drop-down (OptionButton) a button that opens a menu.
                role = IsField(node) ? Role.TextField : Role.Button;
                roleWords = words.RoleComboBox;
                states |= GodotStates.OpensList;
                break;
            case AccessibilityRole.TextInput when !atSpi && IsFieldOfOneValue(node): role = Role.SpinButton; break;
            case AccessibilityRole.TextInput:
                role = node.CurrentText is { LineCount: > 1 } ? Role.MultilineTextField : Role.TextField;
                break;
            case AccessibilityRole.Document:
                (role, name) = node.OffersText && !node.IsPassword ? (Role.MultilineTextField, name)
                    : name.Length > 0 ? (Role.Region, name) : (Role.Container, "");
                if (role == Role.MultilineTextField) states |= GodotStates.ReadOnly;
                break;
            // Its words are its value: Godot's own labels, and what AccessKit reads.
            case AccessibilityRole.Label:
            case AccessibilityRole.Cell:
                (role, name, value) = Text(name, value);
                break;
            case AccessibilityRole.Heading:
                (role, name, value) = Text(name, value);
                roleWords = words.RoleHeading(node.HeadingLevel);
                break;
            case AccessibilityRole.Alert:
                // Not live: whoever shows one says it (Element.Announce), as a toast does.
                (role, name, value) = Text(name, value);
                break;
            case AccessibilityRole.Image: role = Role.Image; break;
            case AccessibilityRole.Separator: role = Role.Splitter; break;
            case AccessibilityRole.Dialog: role = Role.Dialog; states |= GodotStates.Modal; break;
            case AccessibilityRole.ScrollView: role = Role.ScrollView; break;
            case AccessibilityRole.List: role = HoldsChoices(node) ? Role.ListBox : Role.List; break;
            // AccessKit reads no table by its rows and columns yet. As a list each row is told whole, with its place and
            // whether it is chosen.
            case AccessibilityRole.Table: role = Role.ListBox; roleWords = words.RoleTable; break;
            case AccessibilityRole.Tree: role = Role.Tree; break;
            case AccessibilityRole.TreeItem: role = Role.TreeItem; selected = node.IsSelected; break;
            case AccessibilityRole.ListItem:
            case AccessibilityRole.Row:
                selected = node.IsSelected;
                role = selected is null ? Role.ListItem : Role.ListBoxOption;
                break;
            case AccessibilityRole.TabList: role = Role.TabBar; break;
            case AccessibilityRole.Tab: role = Role.Tab; selected = node.IsSelected ?? false; break;
            case AccessibilityRole.TabPanel: role = Role.TabPanel; break;
            case AccessibilityRole.MenuBar: role = Role.MenuBar; break;
            case AccessibilityRole.Menu: role = Role.Menu; break;
            // A menu's selected entry is its cursor, which the focus tells.
            case AccessibilityRole.MenuItem:
                role = Role.MenuItem;
                if (node.Expanded is not null) states |= GodotStates.OpensMenu;
                break;
            case AccessibilityRole.ColumnHeader: role = Role.ColumnHeader; break;
            default:
                // A set is counted on the nearest that is no container.
                role = name.Length > 0 && node.Role == AccessibilityRole.Group ? Role.Region : setSize > 0 ? Role.Panel : Role.Container;
                break;
        }
        if (role == Role.Container) name = value = "";

        if (!node.IsEnabled) states |= GodotStates.Disabled;
        if (node.IsReadOnly) states |= GodotStates.ReadOnly;
        if (node.IsRequired) states |= GodotStates.Required;
        if (node.ScrollExtent is not null) states |= GodotStates.ClipsChildren;
        if (node.ItemSource is { } source && CanSelectMultiple(source)) states |= GodotStates.Multiselectable;

        var actions = GodotActions.None;
        if (node.IsEnabled)
        {
            if (IsClickable(node.Role)) actions |= GodotActions.Click;
            if (node.IsFocusable || VirtualItemId.IsItem(node.ElementId)) actions |= GodotActions.Focus;
            if (node.Expanded is { } open) actions |= open ? GodotActions.Collapse : GodotActions.Expand;
            if (node.Range is { IsReadOnly: false }) actions |= GodotActions.SetValue | GodotActions.Increment | GodotActions.Decrement;
            if (IsField(node) && !node.IsReadOnly) actions |= GodotActions.SetValue;
        }
        if (TellsText(node, atSpi))
        {
            if (node.OffersText) actions |= GodotActions.SelectText;
            value = "";
        }
        if (scrolls && role != Role.Container) actions |= GodotActions.ScrollIntoView;

        string description = node.ErrorAndDescription ?? "";
        if (atSpi)
        {
            // An element with a role in words of its own gets the role "extended" from AccessKit, which Orca says nothing for.
            roleWords = "";
            // It hands on the value of nothing but a number and a text. Godot's own drop-down has its value in its name.
            if (value.Length > 0 && node.Role == AccessibilityRole.ComboBox)
                (name, value) = (name.Length > 0 ? $"{name}: {value}" : value, "");
            // Nor does it say what is open. A drop-down's list has the focus then, which says it; not so of one that is typed in.
            if (node.Expanded is { } isOpen && (node.Role != AccessibilityRole.ComboBox || IsField(node)))
            {
                string state = isOpen ? words.StateExpanded : words.StateCollapsed;
                description = description.Length > 0 ? $"{state}, {description}" : state;
            }
        }

        return new GodotNode
        {
            Role = role,
            Name = name,
            Value = value,
            Description = description,
            RoleWords = roleWords,
            Language = node.Language ?? Strings.Language ?? "",
            Shortcut = node.AccessKey ?? "",
            States = states,
            Checked = toggled,
            Selected = selected,
            Expanded = node.Expanded,
            Range = node.Range is { } r ? new GodotRange(r.Value, r.Minimum, r.Maximum, StepOf(r), r.LargeChange) : null,
            SetSize = setSize,
            SetIndex = place,
            Bounds = BoundsOf(node),
            Scroll = node.ScrollOffset,
            Actions = actions,
        };

        // What has nothing to say is no stop.
        static (Role, string, string) Text(string name, string value) =>
            name.Length > 0 ? (Role.StaticText, "", name) : value.Length > 0 ? (Role.StaticText, "", value) : (Role.Container, "", "");
    }

    /// <summary>An item of a list too long for a node each, which is asked for what it says. <paramref name="box"/> is in the
    /// list's content.</summary>
    public static GodotNode MapServed(AccessibilityNode list, int index, Rect box)
    {
        var source = list.ItemSource!;
        bool isMenu = list.Role == AccessibilityRole.Menu;
        bool enabled = list.IsEnabled && source.ItemIsEnabled(index);
        bool? expanded = source.ItemIsExpanded(index);
        var actions = GodotActions.ScrollIntoView;
        if (enabled)
        {
            actions |= GodotActions.Click | GodotActions.Focus;
            if (expanded is { } open) actions |= open ? GodotActions.Collapse : GodotActions.Expand;
        }
        return new GodotNode
        {
            Role = isMenu ? Role.MenuItem : list.Role == AccessibilityRole.Tree ? Role.TreeItem : Role.ListBoxOption,
            Name = source.GetItemLabel(index) ?? "",
            Language = list.Language ?? Strings.Language ?? "",
            States = enabled ? GodotStates.None : GodotStates.Disabled,
            Checked = source.ItemIsToggled(index),
            Selected = isMenu ? null : list.Served.IsSelected(index),
            Expanded = expanded,
            SetIndex = index,
            Bounds = box,
            Actions = actions,
        };
    }

    /// <summary>In the content of the scroll view it is in; of its own if it is one.</summary>
    public static Rect BoundsOf(AccessibilityNode node) => node.UnscrolledRect.Translate(node.ScrollOffset.X, node.ScrollOffset.Y);

    /// <summary>One step of a slider that has none of its own: a hundredth.</summary>
    public static double StepOf(AccessibleRange range) =>
        range.SmallChange > 0 ? range.SmallChange : (range.Maximum - range.Minimum) / 100;

    private static bool IsClickable(AccessibilityRole role) =>
        IsControl(role) && role is not (AccessibilityRole.TextInput or AccessibilityRole.Slider or AccessibilityRole.SpinButton);

    private static bool HoldsChoices(AccessibilityNode list)
    {
        if (list.IsVirtualItemContainer) return true;
        foreach (var child in list.Children)
            if (child.IsSelected is not null) return true;
        return false;
    }

    private static bool CanSelectMultiple(IAccessibleItemSource source)
    {
        try { return source.CanSelectMultiple; }
        catch { return false; }
    }

    /// <summary>
    /// The places of <paramref name="node"/>'s children in the set they make, into <paramref name="places"/> (from 0; -1
    /// for one that is in none), and how many the set has, or -1. Godot has one number for all in a node: where the
    /// children make several sets, the first is counted.
    /// </summary>
    public static int Places(AccessibilityNode node, List<int> places)
    {
        places.Clear();
        if (node.IsVirtualItemContainer) return node.Served.Count;
        var children = node.Children;
        int size = -1;
        if (node.TracksCurrentRow)
        {
            // Rows read as they are: their place among all the list's, or their section's.
            foreach (var child in children)
            {
                bool placed = node.TryRowPlace(child.ElementId, out var row);
                if (placed && size < 0) size = row.Of;
                places.Add(placed && row.Of == size ? row.At - 1 : -1);
            }
            return size;
        }
        if (node.TracksCurrentItem)
        {
            // The links in a text have a current one too, and are no set.
            bool links = children.Count > 0 && children[0].Role == AccessibilityRole.Link;
            for (int i = 0; i < children.Count; i++) places.Add(links ? -1 : i);
            return links ? -1 : children.Count;
        }
        AccessibilityRole? counted = null;
        foreach (var child in children)
        {
            bool inSet = child.Role is AccessibilityRole.ListItem or AccessibilityRole.Row or AccessibilityRole.MenuItem
                or AccessibilityRole.TreeItem or AccessibilityRole.Tab or AccessibilityRole.RadioButton
                && (counted ??= child.Role) == child.Role;
            if (inSet) size = Math.Max(size, 0) + 1;
            places.Add(inSet ? size - 1 : -1);
        }
        return size;
    }
}
