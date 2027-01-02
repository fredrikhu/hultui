using HultUI.Core.Accessibility;
using HultUI.Core.Localization;

namespace HultUI.Platform.Accessibility.Android;

/// <summary>
/// One node of HultUI's tree as Android's model has it (docs/design/TALKBACK.md §3): its widget
/// class, what it says, its states and the actions it offers. Where it is and which ids it and its
/// children have are the bridge's to say (<see cref="AndroidAccessibilityBridge"/>); everything here
/// reads the node alone, and its parent for a list item's place.
/// </summary>
internal static class AndroidNodeMapper
{
    /// <summary>
    /// Whether the node is a virtual view of its own. Everything is but a scrollbar that stands on
    /// its own: on a phone the scroll view offers the scroll actions, and a bar TalkBack stopped on
    /// would read as a second slider. A scrollbar has no children, so nothing is lost under it.
    /// </summary>
    /// <remarks>
    /// Nor, as Android leaves out what is not important for accessibility:
    /// <list type="bullet">
    /// <item>an image with no name: a decorative icon, which TalkBack read as "Unlabelled. Image" beside
    /// every named button that drew one (seen in the Fluent sample);</item>
    /// <item>anything inside a control that has a name, but a control: the name covers what is drawn
    /// inside (ARIA's presentational children), and TalkBack read a named node's label children after
    /// its name ("View. Menu item. View"). A control inside, a check box in a list item, stays a stop of
    /// its own, its hidden containers' place taken by it.</item>
    /// </list>
    /// A node left out has no virtual view; its shown descendants are its parent's children.
    /// </remarks>
    public static bool IsExposed(AccessibilityNode node)
    {
        if (node.Role == AccessibilityRole.ScrollBar) return false;
        if (node.Role == AccessibilityRole.Image && string.IsNullOrEmpty(node.Name) && string.IsNullOrEmpty(node.Description))
            return false;
        if (!IsControl(node.Role))
            for (var above = node.Parent; above is not null; above = above.Parent)
                if (CoversContent(above)) return false;
        return true;
    }

    /// <summary>
    /// The words an event of <paramref name="type"/> about <paramref name="node"/> carries, as a
    /// native view fills them: a pane's state change its title; a content change none, as View fills
    /// only its click, focus, hover, selection and text events, unless the node is a live region,
    /// whose words are what changed; a field its text, or its hint when it has none, as TextView's
    /// getTextForAccessibility gives it; anything else its text or its content description.
    /// <para>An empty field put "" in its focus event, and TalkBack said "Unlabeled" for Aperture's
    /// Search field (a Galaxy S25). A toggle's content change carried its name, and TalkBack spoke
    /// that, not its new state: a double tap on Aperture's Favourites chip said "Favourites", not
    /// "On" (TalkBack 15 on the emulator, and the S25).</para>
    /// <para>The focus on a list or a table says its name, which is its container's title and no text:
    /// Tab into one with nothing chosen was silent.</para>
    /// </summary>
    public static string? EventWords(AndroidNode node, AndroidEventType type) => type switch
    {
        AndroidEventType.WindowStateChanged => node.PaneTitle,
        AndroidEventType.WindowContentChanged when node.LiveRegion == AndroidLiveRegion.None => null,
        _ => Nonempty(node.Text)
            ?? (node.ClassName == AndroidClasses.EditText ? Nonempty(node.HintText) : null)
            ?? Nonempty(node.ContentDescription)
            ?? (type == AndroidEventType.ViewFocused && node.Collection is not null ? Nonempty(node.ContainerTitle) : null),
    };

    /// <summary>The node's state in words: its own, and that it is required where the platform has no other
    /// way to say so (<paramref name="hasRequired"/>: Android 16 has).</summary>
    public static string? StateWords(AndroidNode node, bool hasRequired) =>
        node.Has(AndroidNodeFlags.Required) && !hasRequired
            ? Join(node.StateDescription, HultUIStrings.Current.StateRequired) : node.StateDescription;

    /// <summary>A control with a name, which says what is drawn inside it; or an alert with one.
    /// The Fluent sample's InfoBars name themselves by their title and message, and TalkBack read
    /// each twice: the alert, then its text as a stop of its own (a Galaxy S25). A control inside
    /// (the InfoBar's Close) is still a stop.</summary>
    public static bool CoversContent(AccessibilityNode node) =>
        (IsControl(node.Role) && node.Role != AccessibilityRole.TextInput || node.Role == AccessibilityRole.Alert)
        && !string.IsNullOrEmpty(node.Name);

    /// <param name="node">The node, of the tree the bridge last took.</param>
    /// <param name="id">Its virtual id.</param>
    /// <param name="parentId">Its parent's, or <see cref="AndroidIds.Host"/>.</param>
    /// <param name="children">Its exposed children's ids, in order.</param>
    /// <param name="bounds">Its box on screen in device pixels, clipped; empty when none of it shows.</param>
    /// <param name="accessibilityFocused">Whether TalkBack's focus is on it.</param>
    /// <param name="servedIndex">For an item of a list served on demand, made with no parent: its
    /// index, its row in the list. -1 for any other node, whose place its parent's children say.</param>
    /// <param name="servedBy">That list.</param>
    public static AndroidNode Map(AccessibilityNode node, int id, int parentId, int[] children, PixelBox bounds,
        bool accessibilityFocused, int servedIndex = -1, AccessibilityNode? servedBy = null)
    {
        var role = node.Role;
        bool enabled = node.IsEnabled;
        bool visible = !bounds.IsEmpty && !node.IsOffscreen;
        var (text, contentDescription, hint, paneTitle, containerTitle) = Words(node);

        // Focusable only for a control: TalkBack makes a focusable node one stop and reads the labels
        // inside it as part of it, so a container that takes the keys (a scroll view, a list) would
        // swallow every label in it. A control that is off is a stop too, as Android's own disabled
        // views are ("Redo, disabled"): with none, a finger on the rich text toolbar's Redo put
        // TalkBack's focus, and its box, on the whole toolbar (a Galaxy S25).
        bool focusable = IsControl(role) && (node.IsFocusable || !enabled);
        var flags = AndroidNodeFlags.None;
        if (enabled) flags |= AndroidNodeFlags.Enabled;
        if (focusable) flags |= AndroidNodeFlags.Focusable;
        if (focusable && node.IsFocused) flags |= AndroidNodeFlags.Focused;
        if (accessibilityFocused) flags |= AndroidNodeFlags.AccessibilityFocused;
        if (visible) flags |= AndroidNodeFlags.VisibleToUser;
        if (node.IsPassword) flags |= AndroidNodeFlags.Password;
        if (node.HeadingLevel > 0) flags |= AndroidNodeFlags.Heading;   // Android has no levels
        if (node.IsRequired) flags |= AndroidNodeFlags.Required;
        if (node.Error is not null) flags |= AndroidNodeFlags.Invalid;
        // Not for a menu item or a radio button (SelectedIsChecked): their selected state is told as
        // checked, or not at all.
        bool selected = node.IsSelected == true && !SelectedIsChecked(role);
        if (selected) flags |= AndroidNodeFlags.Selected;
        bool clickable = enabled && IsClickable(node);
        if (clickable) flags |= AndroidNodeFlags.Clickable;
        // A long press where one means something (a handler, a context menu), on a stop of TalkBack's
        // own: a label inside a button is read as the button's.
        bool longClickable = enabled && node.OffersLongPress && IsExposed(node);
        if (IsCheckable(node))
        {
            flags |= AndroidNodeFlags.Checkable;
            if (IsChecked(node)) flags |= AndroidNodeFlags.Checked;
        }

        var actions = (accessibilityFocused ? AndroidActions.ClearAccessibilityFocus : AndroidActions.AccessibilityFocus)
            | AndroidActions.ShowOnScreen;
        if (clickable) actions |= AndroidActions.Click;
        if (longClickable) actions |= AndroidActions.LongClick;
        // A dialog or a menu closes, as Back or Escape closes it.
        if (role is AccessibilityRole.Dialog or AccessibilityRole.Menu) actions |= AndroidActions.Dismiss;
        if (enabled && focusable) actions |= node.IsFocused ? AndroidActions.ClearFocus : AndroidActions.Focus;
        if (enabled && node.Expanded is { } expanded) actions |= expanded ? AndroidActions.Collapse : AndroidActions.Expand;
        if (enabled && node.IsSelected == false && role is AccessibilityRole.ListItem or AccessibilityRole.Row or AccessibilityRole.Tab
                or AccessibilityRole.TreeItem or AccessibilityRole.RadioButton)
            actions |= AndroidActions.Select;

        AndroidRange? range = null;
        string? state = null;
        if (node.Range is { } r)
        {
            range = new AndroidRange(IsWhole(r) ? AndroidRangeType.Int : AndroidRangeType.Float,
                (float)r.Minimum, (float)r.Maximum, (float)r.Value);
            // The element's own words for its value ("50 %", "3 of 10"); TalkBack speaks the range else.
            if (!string.IsNullOrEmpty(node.Value)) state = node.Value;
            if (enabled && !r.IsReadOnly)
            {
                actions |= AndroidActions.SetProgress;
                if (r.Value < r.Maximum) actions |= AndroidActions.ScrollForward;
                if (r.Value > r.Minimum) actions |= AndroidActions.ScrollBackward;
            }
        }
        // A checkable's state in words, as Android's own compound buttons give it (setStateDescription,
        // from 11): a switch "On" or "Off", a check box or a radio button "Checked" or "Not checked".
        // TalkBack says that, and says it again when it changes: it read Aperture's Favourites chip
        // as "Favourites. Switch", neither on nor off (TalkBack 15 on the emulator), and the Fluent
        // sample's check boxes, toggled, gave their sound and no words (a Galaxy S25).
        if (state is null)
            state = ClassOf(node) switch
            {
                AndroidClasses.Switch => IsChecked(node) ? HultUIStrings.Current.StateOn : HultUIStrings.Current.StateOff,
                AndroidClasses.CheckBox or AndroidClasses.RadioButton => IsChecked(node) ? HultUIStrings.Current.StateChecked : HultUIStrings.Current.StateNotChecked,
                _ => null,
            };

        if (node.ScrollExtent is { } extent)
        {
            var (up, down, left, right) = ScrollRoom(node, extent);
            if (up || down || left || right) flags |= AndroidNodeFlags.Scrollable;
            if (down || (extent.RightToLeft ? left : right)) actions |= AndroidActions.ScrollForward;
            if (up || (extent.RightToLeft ? right : left)) actions |= AndroidActions.ScrollBackward;
            if (up) actions |= AndroidActions.ScrollUp;
            if (down) actions |= AndroidActions.ScrollDown;
            if (left) actions |= AndroidActions.ScrollLeft;
            if (right) actions |= AndroidActions.ScrollRight;
        }

        int selectionStart = -1, selectionEnd = -1;
        if (role == AccessibilityRole.TextInput)
        {
            var current = node.CurrentText;
            bool editable = enabled && !node.IsReadOnly && !(current?.IsReadOnly ?? false);
            if (editable)
            {
                flags |= AndroidNodeFlags.Editable;
                actions |= AndroidActions.SetText;
            }
            if (current is not null)
            {
                if (current.LineCount > 1 || current.Text.Contains('\n')) flags |= AndroidNodeFlags.MultiLine;
                (selectionStart, selectionEnd) = current.HasSelection
                    ? (current.SelectionStart, current.SelectionEnd)
                    : (current.Caret, current.Caret);
                // A field that offers its text (a text area, the rich text editor) has its caret here.
                if (editable && !node.IsPassword) actions |= AndroidActions.SetSelection;
            }
        }
        // A label whose text can be selected, as a TextView's with textIsSelectable: its offsets are in the text
        // TalkBack is given, unless the app named the label otherwise.
        else if (node.TakesSelection && node.CurrentText is { } words && words.Text == text)
        {
            (selectionStart, selectionEnd) = words.HasSelection ? (words.SelectionStart, words.SelectionEnd) : (words.Caret, words.Caret);
            actions |= AndroidActions.SetSelection;
        }

        var granularities = GranularitiesOf(node, text);
        if (granularities != AndroidGranularity.None)
            actions |= AndroidActions.NextAtGranularity | AndroidActions.PreviousAtGranularity;

        return new AndroidNode
        {
            Id = id,
            ParentId = parentId,
            Children = children,
            ClassName = ClassOf(node),
            RoleDescription = RoleDescriptionOf(role),
            Text = text,
            ContentDescription = contentDescription,
            HintText = hint,
            StateDescription = state,
            Error = node.Error,
            Language = node.Language ?? Strings.Language,
            TextLanguage = role is AccessibilityRole.TextInput or AccessibilityRole.Document ? node.Language : node.Language ?? Strings.Language,
            PaneTitle = paneTitle,
            ContainerTitle = containerTitle,
            Expanded = role == AccessibilityRole.ComboBox ? null : node.Expanded,
            Flags = flags,
            BoundsInScreen = bounds,
            Actions = actions,
            Range = range,
            Collection = CollectionOf(node),
            CollectionItem = servedIndex >= 0
                ? new AndroidCollectionItem(servedIndex, 0, false, selected, ColumnsOf(servedBy))
                : CollectionItemOf(node),
            Granularities = granularities,
            SelectionStart = selectionStart,
            SelectionEnd = selectionEnd,
            LiveRegion = role == AccessibilityRole.Alert ? AndroidLiveRegion.Assertive : AndroidLiveRegion.None,
        };
    }

    /// <summary>The widget class TalkBack reads the role from.</summary>
    public static string ClassOf(AccessibilityNode node) => node.Role switch
    {
        // A button that toggles is a switch to TalkBack, which says it on or off. As a ToggleButton
        // it said no state as it was reached: a native one's text is its state ("ON", "OFF"), so
        // TalkBack reads the text and adds none (Aperture's Favourites chip, TalkBack 15 on the emulator).
        AccessibilityRole.Button => node.IsToggled is null ? AndroidClasses.Button : AndroidClasses.Switch,
        AccessibilityRole.TextInput => AndroidClasses.EditText,
        AccessibilityRole.Label or AccessibilityRole.Heading => AndroidClasses.TextView,
        AccessibilityRole.Image => AndroidClasses.ImageView,
        AccessibilityRole.List or AccessibilityRole.Tree or AccessibilityRole.Menu => AndroidClasses.ListView,
        AccessibilityRole.Table => AndroidClasses.GridView,
        AccessibilityRole.ScrollView => IsSideways(node) ? AndroidClasses.HorizontalScrollView : AndroidClasses.ScrollView,
        AccessibilityRole.Slider => AndroidClasses.SeekBar,
        AccessibilityRole.Checkbox => AndroidClasses.CheckBox,
        AccessibilityRole.RadioButton => AndroidClasses.RadioButton,
        AccessibilityRole.Switch => AndroidClasses.Switch,
        AccessibilityRole.TabList => AndroidClasses.TabWidget,
        AccessibilityRole.ComboBox => AndroidClasses.Spinner,
        AccessibilityRole.ProgressBar => AndroidClasses.ProgressBar,
        _ => AndroidClasses.View,
    };

    /// <summary>
    /// The role, spoken, for the roles no widget class names: as Compose names a tab. In the app's
    /// language; TalkBack's own role words (button, check box) are its own and follow the phone's.
    /// </summary>
    public static string? RoleDescriptionOf(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Link => HultUIStrings.Current.RoleLink,
        AccessibilityRole.Tab => HultUIStrings.Current.RoleTab,
        AccessibilityRole.MenuItem => HultUIStrings.Current.RoleMenuItem,
        AccessibilityRole.Menu => HultUIStrings.Current.RoleMenu,
        AccessibilityRole.MenuBar => HultUIStrings.Current.RoleMenuBar,
        AccessibilityRole.TreeItem => HultUIStrings.Current.RoleTreeItem,
        // No word for a column header: it is a header item of its table's collection, which
        // TalkBack says "column header" for. With one of ours too it said it twice (a Galaxy S25).
        AccessibilityRole.SpinButton => HultUIStrings.Current.RoleSpinButton,
        _ => null,
    };

    /// <summary>
    /// What the node says, and where. A control's name is its text, as a button's label is; an
    /// image's is its content description; a field's text is what is typed and its name the hint; a
    /// slider's name is its content description, its value TalkBack's to speak; a container's name
    /// is its title (a dialog's pane title), never text, which would make the container a stop of
    /// its own in front of its children.
    /// </summary>
    private static (string? Text, string? ContentDescription, string? Hint, string? PaneTitle, string? ContainerTitle) Words(AccessibilityNode node)
    {
        string? name = Nonempty(node.Name), value = Nonempty(node.Value), description = Nonempty(node.Description);
        switch (node.Role)
        {
            case AccessibilityRole.Image:
                return (null, name, description, null, null);
            case AccessibilityRole.TextInput:
            {
                string? text = node.IsPassword ? value : Nonempty(node.CurrentText?.Text) ?? value;
                return (text, null, Join(name, description), null, null);
            }
            case AccessibilityRole.Slider or AccessibilityRole.ProgressBar or AccessibilityRole.SpinButton
                or AccessibilityRole.ScrollBar:
                return (null, name, description, null, null);
            case AccessibilityRole.ComboBox:
                // The choice is what it shows; its name says what it is for.
                return value is null || value == name
                    ? (name, null, description, null, null)
                    : (value, null, Join(name, description), null, null);
            case AccessibilityRole.Dialog:
                // Its pane title, spoken as it opens, and its container title, spoken as TalkBack's
                // focus enters it: the window moves the focus into an opened dialog at once (its
                // Cancel button), and TalkBack said only "Cancel. Button", never the title (seen on
                // the emulator).
                return (null, null, description, name, name);
            case AccessibilityRole.List or AccessibilityRole.Table or AccessibilityRole.Tree or AccessibilityRole.Menu or AccessibilityRole.MenuBar
                or AccessibilityRole.TabList or AccessibilityRole.TabPanel or AccessibilityRole.Group
                or AccessibilityRole.ScrollView or AccessibilityRole.Document or AccessibilityRole.Application:
                return (null, null, description, null, name);
            default:
            {
                // A description after the words, in the content description TalkBack reads in their
                // place: TalkBack reads no hint of a button, and the Fluent sample's link cards were
                // only their titles ("Accessibility", not "…, Contrast themes, narrator, magnifier";
                // a Galaxy S25). The text stays the words alone, which TalkBack moves through by unit.
                string? text = name ?? value;
                return text is not null && description is not null
                    ? (text, Join(text, description), null, null, null)
                    : (text, null, description, null, null);
            }
        }
    }

    /// <summary>
    /// The units TalkBack may move through the node's text by, as a TextView offers them: a field
    /// that offers its text (a text area, the rich text editor) by character, word, line and
    /// paragraph, its caret moving as TalkBack reads; any other node whose words are its text (a
    /// label, a button) by character, word and paragraph, the lines it draws not being known. None
    /// for a password, a field that offers no text of its own (a text input: its caret is not in
    /// the tree), or a node with no text.
    /// </summary>
    public static AndroidGranularity GranularitiesOf(AccessibilityNode node, string? text)
    {
        if (node.IsPassword || string.IsNullOrEmpty(text)) return AndroidGranularity.None;
        if (node.Role == AccessibilityRole.TextInput)
            return node.CurrentText is null ? AndroidGranularity.None
                : AndroidGranularity.Character | AndroidGranularity.Word | AndroidGranularity.Line | AndroidGranularity.Paragraph;
        return AndroidGranularity.Character | AndroidGranularity.Word | AndroidGranularity.Paragraph;
    }

    /// <summary>The text TalkBack moves through by a unit, or null when it moves through none: a field's
    /// own, else what the node says as its text.</summary>
    public static AccessibleText? TraversableText(AccessibilityNode node)
    {
        string? text = Words(node).Text;
        if (GranularitiesOf(node, text) == AndroidGranularity.None) return null;
        return node.Role == AccessibilityRole.TextInput ? node.CurrentText : new AccessibleText(text!);
    }

    private static string? Nonempty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private static string? Join(string? a, string? b) =>
        a is null ? b : b is null || b == a ? a : a + ", " + b;

    /// <summary>The roles a double tap activates.</summary>
    public static bool IsClickable(AccessibilityNode node) => IsClickableRole(node.Role);

    /// <summary>The roles that are one stop for TalkBack, with what they say: a double tap's, a field,
    /// a slider.</summary>
    public static bool IsControl(AccessibilityRole role) => role is AccessibilityRole.TextInput
        or AccessibilityRole.Slider or AccessibilityRole.SpinButton || IsClickableRole(role);

    private static bool IsClickableRole(AccessibilityRole role) => role is AccessibilityRole.Button or AccessibilityRole.Link
        or AccessibilityRole.Checkbox or AccessibilityRole.RadioButton or AccessibilityRole.Switch or AccessibilityRole.Tab
        or AccessibilityRole.ListItem or AccessibilityRole.Row or AccessibilityRole.TreeItem or AccessibilityRole.MenuItem
        or AccessibilityRole.ColumnHeader or AccessibilityRole.ComboBox;

    /// <summary>A check box, a switch, a radio button, a button that toggles.</summary>
    public static bool IsCheckable(AccessibilityNode node) => node.Role switch
    {
        AccessibilityRole.Checkbox or AccessibilityRole.Switch or AccessibilityRole.RadioButton => true,
        AccessibilityRole.Button => node.IsToggled is not null,
        // A menu's choice that is on or off (a genre, a sort, a quality), as Android's checkable menu
        // items: TalkBack says "checked". Its only word for the choice was "Selected", from the menu's
        // cursor, which a menu opened on its choice happened to be on.
        AccessibilityRole.MenuItem => node.IsToggled is not null,
        _ => false,
    };

    /// <summary>Checked: toggled on, or a radio button that is the selected one of its group.</summary>
    public static bool IsChecked(AccessibilityNode node) =>
        node.Role == AccessibilityRole.RadioButton ? node.IsSelected == true || node.IsToggled == true : node.IsToggled == true;

    private static bool IsWhole(AccessibleRange r) =>
        IsWhole(r.Minimum) && IsWhole(r.Maximum) && IsWhole(r.Value) && (r.SmallChange <= 0 || IsWhole(r.SmallChange));

    private static bool IsWhole(double v) => Math.Abs(v - Math.Round(v)) < 1e-9;

    private static bool IsSideways(AccessibilityNode node) =>
        node.ScrollExtent is { } e && e.Content.Width > e.Viewport.Width + 0.5f && e.Content.Height <= e.Viewport.Height + 0.5f;

    /// <summary>Which ways the scroll view can still move: room above, below, left, right.</summary>
    public static (bool Up, bool Down, bool Left, bool Right) ScrollRoom(AccessibilityNode node, AccessibleScrollExtent extent)
    {
        var offset = node.ScrollOffset;
        float maxY = extent.Content.Height - extent.Viewport.Height;
        float maxX = extent.Content.Width - extent.Viewport.Width;
        float fromLeft = extent.ScrolledFromLeft(offset);
        return (offset.Y > 0.5f, offset.Y < maxY - 0.5f, fromLeft > 0.5f, fromLeft < maxX - 0.5f);
    }

    private static bool IsItemRole(AccessibilityRole role) => role is AccessibilityRole.ListItem or AccessibilityRole.Row
        or AccessibilityRole.TreeItem or AccessibilityRole.MenuItem or AccessibilityRole.Tab;

    /// <summary>How many columns a table shows; 1 for a list, or a table that does not say.</summary>
    private static int ColumnsOf(AccessibilityNode? list) => Math.Max(1, list?.Columns?.Count ?? 1);

    /// <summary>A list's, a table's, a tree's, a menu's or a tab strip's items, counted: TalkBack says "in
    /// list, 12 items" as it enters one. A table by its rows and its columns.</summary>
    public static AndroidCollection? CollectionOf(AccessibilityNode node)
    {
        if (node.Role is not (AccessibilityRole.List or AccessibilityRole.Table or AccessibilityRole.Tree or AccessibilityRole.Menu or AccessibilityRole.TabList))
            return null;
        int count = 0;
        bool selectable = false;
        if (node.IsVirtualItemContainer) count = node.Served.Count;
        else
        {
            foreach (var child in node.Children)
            {
                if (!IsItemRole(child.Role)) continue;
                count++;
                selectable |= child.IsSelected is not null;
            }
        }
        bool multiple = false;
        try { multiple = node.ItemSource?.CanSelectMultiple ?? false; }
        catch { /* the live list, read on Android's thread */ }
        var mode = multiple ? AndroidSelectionMode.Multiple
            : selectable || node.IsVirtualItemContainer ? AndroidSelectionMode.Single : AndroidSelectionMode.None;
        return node.Role == AccessibilityRole.TabList
            ? new AndroidCollection(1, count, false, mode)
            : new AndroidCollection(count, ColumnsOf(node), node.Role == AccessibilityRole.Tree, mode);
    }

    /// <summary>An item's place in its list (row) or its tab strip (column). A table's row is one stop with
    /// all it says, so it is one item across all of the table's columns.</summary>
    public static AndroidCollectionItem? CollectionItemOf(AccessibilityNode node)
    {
        bool header = node.Role == AccessibilityRole.ColumnHeader;
        if (!IsItemRole(node.Role) && !header) return null;
        if (node.Parent is not { } parent) return null;
        int index = 0;
        foreach (var sibling in parent.Children)
        {
            if (ReferenceEquals(sibling, node)) break;
            if (sibling.Role == node.Role) index++;
        }
        bool across = parent.Role == AccessibilityRole.TabList || header;
        // A menu item's selected state is the menu's cursor, which TalkBack is not told (Map).
        bool selected = node.IsSelected == true && !SelectedIsChecked(node.Role);
        return new AndroidCollectionItem(across ? 0 : index, across ? index : 0, header, selected,
            node.Role == AccessibilityRole.Row ? ColumnsOf(parent) : 1);
    }

    /// <summary>
    /// Roles whose selected state is no selection to TalkBack. A menu's selected item is its cursor,
    /// which TalkBack's own focus stands in for (Android's menus mark none): TalkBack said "Selected"
    /// before the first item of a menu it had opened. A radio button's is its checked state, which
    /// it is told as: TalkBack said "Selected, checked" for the one chosen (a Galaxy S25).
    /// </summary>
    private static bool SelectedIsChecked(AccessibilityRole role) =>
        role is AccessibilityRole.MenuItem or AccessibilityRole.RadioButton;
}
