namespace HultUI.Core.Accessibility;

/// <summary>
/// Property-name constants used when notifying the accessibility bridge of a
/// per-node property change. Bridges map these onto platform-specific property
/// identifiers (UIA property IDs on Windows, AT-SPI property-name strings on Linux).
/// </summary>
public static class AccessibilityProperties
{
    public const string Name = "Name";
    public const string Description = "Description";

    /// <summary><see cref="AccessibilityNode.Role"/> changed: a group became a dialog. UIA's
    /// ControlType, AT-SPI's role.</summary>
    public const string Role = "Role";

    /// <summary><see cref="AccessibilityNode.AutomationId"/> changed. Raises no event on either
    /// platform: the bridge takes the new id, which UI Automation reads on request.</summary>
    public const string AutomationId = "AutomationId";

    /// <summary><see cref="AccessibilityNode.AccessKey"/> changed (a menu bar title's mnemonic). Raises no
    /// event, as <see cref="AutomationId"/> raises none: UI Automation reads it on request.</summary>
    internal const string AccessKey = "AccessKey";

    /// <summary><see cref="AccessibilityNode.HeadingLevel"/> changed: UIA's HeadingLevel, AT-SPI's
    /// <c>level</c> attribute.</summary>
    public const string HeadingLevel = "HeadingLevel";
    /// <summary><see cref="AccessibilityNode.Language"/> changed: UIA's Culture. AT-SPI has no event for its
    /// Locale, which a reader asks for as it speaks. Told by the element whose language was set; those
    /// inside it have another then as well.</summary>
    public const string Language = "Language";
    /// <summary><see cref="AccessibilityNode.IsRequired"/> changed: UIA's IsRequiredForForm, AT-SPI's
    /// <c>required</c> state.</summary>
    public const string IsRequired = "IsRequired";
    /// <summary><see cref="AccessibilityNode.IsReadOnly"/> changed: UIA's ValueIsReadOnly, AT-SPI's
    /// <c>read-only</c> state.</summary>
    public const string IsReadOnly = "IsReadOnly";
    /// <summary><see cref="AccessibilityNode.Error"/> changed: a field has something wrong with it, no
    /// longer has, or has something else. The change carries the previous node, so a bridge can tell
    /// which.</summary>
    public const string Error = "Error";
    /// <summary><see cref="AccessibilityNode.LabelledBy"/> or <see cref="AccessibilityNode.LabelFor"/>
    /// changed: the node has another label, or labels another field. The words of a label are its field's
    /// <see cref="Name"/>. An element that tells it may be the one or the other, and both nodes change.</summary>
    public const string Label = "Label";

    /// <summary><see cref="AccessibilityNode.Columns"/> changed: a table shows other columns, or in another
    /// order, so its rows have other cells. Or, of a cell with a node, its place among them. The change
    /// carries the previous node.</summary>
    internal const string Columns = "Columns";
    public const string Value = "Value";
    public const string IsToggled = "IsToggled";
    public const string IsSelected = "IsSelected";
    public const string IsFocused = "IsFocused";
    public const string IsEnabled = "IsEnabled";
    /// <summary><see cref="AccessibilityNode.Expanded"/> changed: an expander, a tree item, a
    /// dropdown or a menu-bar title opened or closed.</summary>
    public const string IsExpanded = "IsExpanded";
    /// <summary><see cref="AccessibilityNode.IsPassword"/> changed: a field was masked or
    /// revealed. On AT-SPI that is a role change.</summary>
    public const string IsPassword = "IsPassword";
    /// <summary><see cref="AccessibilityNode.Range"/> changed: a slider, a progress bar or a number
    /// field moved, or its bounds or steps did. The change carries the previous node, so a bridge
    /// can tell which. An element raises it for its value's change, which the window refreshes on
    /// a schedule (at most every 250 ms) rather than in every frame of a drag or a playback.</summary>
    public const string RangeValue = "RangeValue";

    /// <summary><see cref="AccessibilityNode.BoundingRect"/> changed within the node's scroll
    /// views: it moved in its content, or resized. Not reported for a node that only scrolled.</summary>
    public const string BoundingRect = "BoundingRect";

    /// <summary><see cref="AccessibilityNode.ScrollOffset"/> changed: the node, a scroll view,
    /// scrolled. The change carries the previous node, so a bridge can tell which way.</summary>
    public const string ScrollPosition = "ScrollPosition";

    /// <summary>
    /// A list whose items are served on demand (<see cref="AccessibilityNode.IsVirtualItemContainer"/>,
    /// over 2,000 items) has another number of them. Its items have no nodes to add or remove, so
    /// the change is the list node's own. It carries the previous node, so a bridge can tell how
    /// many came or went: UIA raises what a list of item nodes raises for them (ChildrenBulkAdded
    /// or ChildrenBulkRemoved on the list), AT-SPI tells the list's children changed and lets go of
    /// the item objects it made past the new end.
    /// </summary>
    public const string ItemCount = "ItemCount";

    /// <summary>
    /// Which items of a list served on demand are selected changed (a move of its selection). Its
    /// items have no nodes to carry their selected state, so the list node carries the selected
    /// indices and the change is its own. It carries the previous node, so a bridge can tell each
    /// item whose state changed, the one that had the selection and the one that has it, and tell
    /// it on that item as it tells an item node's <see cref="IsSelected"/>: UIA's
    /// SelectionItem.IsSelected, AT-SPI's state-changed:selected.
    /// </summary>
    public const string ItemSelection = "ItemSelection";

    /// <summary>
    /// <see cref="AccessibilityNode.NativeContent"/> changed: a foreign tree arrived under the
    /// node, left it, or was replaced. A structure change more than a property one — the
    /// node's children are different — and a bridge that joins foreign trees treats it so.
    /// </summary>
    public const string NativeContent = "NativeContent";

    /// <summary>
    /// A menu bar's highlighted title, or a list's current item, moved (<see cref="AccessibilityNode.CurrentItem"/>).
    /// Told by the element only: the window marks the node in place and asks the bridge to read the focus
    /// again (<see cref="IAccessibilityBridge.NotifyChangesApplied"/>). No diff carries it, and no
    /// bridge is handed it as a change.
    /// </summary>
    internal const string CurrentItem = "CurrentItem";

    /// <summary>An <see cref="IAccessibleContentSource"/>'s content changed (seam W11).</summary>
    public const string Content = "Content";

    /// <summary><see cref="AccessibilityNode.Text"/>'s text changed. The change carries the
    /// previous node, so a bridge can say what was removed and inserted.</summary>
    public const string Text = "Text";

    /// <summary><see cref="AccessibilityNode.Text"/>'s caret or selection moved.</summary>
    public const string TextSelection = "TextSelection";

    /// <summary>What is said of parts of <see cref="AccessibilityNode.Text"/> changed: which of its words are
    /// misspelled. AT-SPI's <c>text-attributes-changed</c>. UI Automation has no event for it; a reader asks as
    /// it reads.</summary>
    public const string TextAttributes = "TextAttributes";

    /// <summary>
    /// An element's click handlers came or went: its first was added, or a rebuild dropped its last
    /// (<c>Element.ClickHandlersChanged</c>). No bridge is told this name: the window walks the tree
    /// for it, and what the handlers changed (a box that is a button now, or no longer is) reaches the
    /// bridges as the walk's nodes added or removed and their role.
    /// </summary>
    internal const string ClickHandlers = "ClickHandlers";
}
