using System.Globalization;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Localization;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// One accessible object as it is exposed on the a11y bus. The bridge keeps one per
/// <see cref="AccessibilityNode"/> for as long as its element is in the tree, and makes one only for
/// a node that is new (plan 17, round 6); the object <see cref="Path"/> is derived from the stable
/// <see cref="ElementId"/> so a node keeps its D-Bus identity, and its object, across applies. On
/// each apply the bridge points the object at its node in the new tree and takes what changed
/// (<see cref="Refresh"/>), and between applies it sets in place, on the UI thread, the focused and
/// selected states and a leaf's name, description, value, range, toggle and expanded state (the
/// window's patch). Its box and whether it is out of view are read from its node when a client asks
/// (<see cref="Node"/>), as they are now. An item of a list whose items are served on demand has no
/// node and is not among the kept objects: its object is made when a client asks for it and reads
/// everything from its list (<see cref="ItemOf"/>, <see cref="AtSpiServedItems"/>).
/// </summary>
/// <remarks>
/// The object carries everything the D-Bus method handlers need to answer a query without touching
/// the live element tree — which matters because those handlers run on the bus receive thread, not
/// the UI thread. Each property that changes is one field, written whole on the UI thread (a string
/// or an array replaced, never changed in place; a number or a state in one word), so a handler
/// reading the object meanwhile reads each property as it was or as it is, as UI Automation's
/// threads read its wrappers.
/// </remarks>
[SupportedOSPlatform("linux")]
internal sealed class AtSpiAccessible
{
    public required ElementId ElementId { get; init; }
    public required string Path { get; init; }
    /// <summary>The application: no node's, and the parent of its window.</summary>
    public bool IsRoot { get; init; }

    /// <summary>The window: the object of the node at the root of the tree.</summary>
    public bool IsWindow { get; init; }

    /// <summary>For the window: whether it is the foreground one. Orca looks for the window that is
    /// among each application's children at every key, and with none it forgets what has the focus, and
    /// is silent about what changes in it.</summary>
    public bool Active
    {
        get => Volatile.Read(ref _active);
        set => Volatile.Write(ref _active, value);
    }
    private bool _active;

    public uint Role
    {
        get => Volatile.Read(ref _role);
        set => Volatile.Write(ref _role, value);
    }
    private uint _role;

    /// <summary>The bridge's last apply that found this object's node in the tree, or made the
    /// object. UI thread only.</summary>
    internal int Generation;

    /// <summary>The name. Changes after the object is made, as <see cref="Description"/>,
    /// <see cref="Value"/>, <see cref="Range"/>, <see cref="Toggled"/> and <see cref="Expanded"/> do:
    /// a leaf's change of its own properties rebuilds no tree (plan 17, round 4), so the bridge
    /// sets the new value on the UI thread, one write each, while the bus thread may read it.</summary>
    public string Name
    {
        get => ItemOf is { } items ? items.LabelOf(ItemIndex) : Volatile.Read(ref _name);
        set => Volatile.Write(ref _name, value);
    }
    private string _name = "";

    /// <summary>For an item of a list served on demand (<see cref="AtSpiServedItems"/>) or a cell of a
    /// table's row (<see cref="AtSpiTableCells"/>), which has no node: what it reads its name, states and
    /// box from when asked; null for every other object.</summary>
    public AtSpiOnDemand? ItemOf { get; init; }

    /// <summary>The item's index in its list, or the cell's row, with <see cref="ItemOf"/>.</summary>
    public int ItemIndex { get; init; }

    /// <summary>For a list whose items are served on demand: its items, which its children are (it
    /// has no child paths); null for every other object. Set as the snapshot is made, before it is
    /// published.</summary>
    public AtSpiServedItems? Served { get; set; }

    public string Description
    {
        get => Volatile.Read(ref _description);
        set => Volatile.Write(ref _description, value);
    }
    private string _description = "";

    /// <summary>The node's string value: a text field's text (a password's bullets).</summary>
    public string? Value
    {
        get
        {
            var value = Volatile.Read(ref _value);   // once: the UI thread may replace it meanwhile
            return value is RangeBox box ? box.Value : (string?)value;
        }
        set => Volatile.Write(ref _value, _value is RangeBox box ? box with { Value = value } : value);
    }

    /// <summary>
    /// The node this object stands for in the window's applied tree; null for the seed root. Its box
    /// and whether it is out of view are read from it on the bus thread (<see cref="Box"/>,
    /// <see cref="Offscreen"/>): a layout refresh writes them in place in the tree — a scroll is one
    /// scroll view's offset, a move one node's box — and sends nothing for them, as a diff sends
    /// nothing for a scroll, so the object follows with no snapshot made again. The objects were made
    /// again for every node on every refresh to copy them: 772 KB a wheel turn over 1,000 rows. A
    /// leaf's node made again (the window's patch) is pointed at here, on the UI thread.
    /// </summary>
    public AccessibilityNode? Node
    {
        get => Volatile.Read(ref _node);
        set => Volatile.Write(ref _node, value);
    }
    private AccessibilityNode? _node;

    /// <summary>The bounding box in window-relative device pixels: the node's box on screen, as it is
    /// now, times <see cref="Scale"/>, rounded. Read once: each read walks the node's parents.</summary>
    public (int X, int Y, int Width, int Height) Box
    {
        get
        {
            if (ItemOf is { } items) return items.BoxOf(ItemIndex);
            if (Node is not { } node) return default;
            var rect = node.BoundingRect;
            return ((int)MathF.Round(rect.X * Scale), (int)MathF.Round(rect.Y * Scale),
                (int)MathF.Round(rect.Width * Scale), (int)MathF.Round(rect.Height * Scale));
        }
    }

    public int X => Box.X;
    public int Y => Box.Y;
    public int Width => Box.Width;
    public int Height => Box.Height;

    public bool Focusable
    {
        get => Volatile.Read(ref _focusable);
        set => Volatile.Write(ref _focusable, value);
    }
    private bool _focusable;

    /// <summary>Changes between applies too (with a list item's <see cref="Selected"/>): a focus
    /// move rebuilds no tree, so the bridge sets it on the UI thread while the bus thread may
    /// read it.</summary>
    public bool Focused
    {
        get => Volatile.Read(ref _focused);
        set => Volatile.Write(ref _focused, value);
    }
    private bool _focused;

    /// <summary>An item served on demand reads it from its list (<see cref="AtSpiServedItems.EnabledOf"/>).</summary>
    public bool Enabled
    {
        get => ItemOf is { } items ? items.EnabledOf(ItemIndex) : Volatile.Read(ref _enabled);
        set => Volatile.Write(ref _enabled, value);
    }
    private bool _enabled = true;

    /// <summary>Whether the node is scrolled or clipped out of view, as it is now (<see cref="Node"/>).</summary>
    public bool Offscreen => ItemOf is { } items ? items.OffscreenOf(ItemIndex) : Node?.IsOffscreen ?? false;

    public bool Selectable
    {
        get => Volatile.Read(ref _selectable);
        set => Volatile.Write(ref _selectable, value);
    }
    private bool _selectable;

    /// <summary>Changes between applies too, for a list's items: a move of the list's selection
    /// rebuilds no tree, so the bridge sets it on the UI thread while the bus thread may read it.
    /// An item served on demand reads it from its list's node.</summary>
    public bool Selected
    {
        get => ItemOf is { } items ? items.SelectedOf(ItemIndex) : Volatile.Read(ref _selected);
        set => Volatile.Write(ref _selected, value);
    }
    private bool _selected;
    /// <summary>Checked or not, for a toggle; null for anything else.</summary>
    public bool? Toggled
    {
        get => ItemOf is { } items ? items.ToggledOf(ItemIndex) : FromTriState(Volatile.Read(ref _toggled));
        set => Volatile.Write(ref _toggled, ToTriState(value));
    }
    private byte _toggled;

    /// <summary>Open or closed, for an object that can be either; null for one that cannot.</summary>
    public bool? Expanded
    {
        get => FromTriState(Volatile.Read(ref _expanded));
        set => Volatile.Write(ref _expanded, ToTriState(value));
    }
    private byte _expanded;

    // A nullable state in one byte, written and read whole: none, false, true.
    private static byte ToTriState(bool? value) => value is { } v ? (byte)(v ? 2 : 1) : (byte)0;
    private static bool? FromTriState(byte state) => state == 0 ? null : state == 2;

    /// <summary>A value in a range, for the Value interface: a slider's, a progress bar's, a number
    /// field's; null for anything else. Kept with the string value in one field, in an object of
    /// its own that only those nodes get: the range inline would have been 56 bytes more in each
    /// object, and the value and the range are read as one.</summary>
    public AccessibleRange? Range
    {
        get => (Volatile.Read(ref _value) as RangeBox)?.Range;
        set => Volatile.Write(ref _value, value is { } range ? new RangeBox(range, Value) : Value);
    }

    // The string value, or a RangeBox holding a range and the string value. Replaced whole when either
    // changes, so a reader on the bus thread reads both as they were or both as they are.
    private object? _value;

    private sealed record RangeBox(AccessibleRange Range, string? Value);

    /// <summary>The text a reader moves through (seam A1): where to read it now, or, for an object
    /// with no source, the text as the tree was built with it; both null for an object with none.</summary>
    public AccessibleText? Text
    {
        get => Volatile.Read(ref _text);
        set => Volatile.Write(ref _text, value);
    }
    private AccessibleText? _text;

    public IAccessibleTextSource? TextSource
    {
        get => Volatile.Read(ref _textSource);
        set => Volatile.Write(ref _textSource, value);
    }
    private IAccessibleTextSource? _textSource;

    /// <summary>The text now: the source's, read on the bus thread, or the built snapshot.</summary>
    public AccessibleText? CurrentText => TextSource?.AccessibleText ?? Text;

    /// <summary>Device pixels per layout unit, for the text's geometry.</summary>
    public float Scale
    {
        get => Volatile.Read(ref _scale);
        set => Volatile.Write(ref _scale, value);
    }
    private float _scale = 1f;

    public string ParentPath
    {
        get => Volatile.Read(ref _parentPath);
        set => Volatile.Write(ref _parentPath, value);
    }
    private string _parentPath = AtSpiConstants.NullPath;

    public int IndexInParent
    {
        get => Volatile.Read(ref _indexInParent);
        set => Volatile.Write(ref _indexInParent, value);
    }
    private int _indexInParent = -1;

    /// <summary>The paths of the children, in order. Replaced whole when the children change, never
    /// changed in place: a handler on the bus thread may be going through the array it read. Kept
    /// while the children's ids stay the same.</summary>
    public IReadOnlyList<string> ChildPaths
    {
        get => Volatile.Read(ref _childPaths);
        set => Volatile.Write(ref _childPaths, value);
    }
    private IReadOnlyList<string> _childPaths = [];

    /// <summary>The action this object exposes to assistive tech, or null if none. In one byte,
    /// written and read whole: none, or the kind plus one. A table's cell, which is told apart when it is
    /// asked, has one while it can be edited.</summary>
    public AtSpiActionKind? Action
    {
        get
        {
            if (Role == AtSpiConstants.RoleTableCell) return AtSpiTable.IsEditable(this) ? AtSpiActionKind.Edit : null;
            byte action = Volatile.Read(ref _action);
            return action == 0 ? null : (AtSpiActionKind)(action - 1);
        }
        set => Volatile.Write(ref _action, value is { } kind ? (byte)((int)kind + 1) : (byte)0);
    }
    private byte _action;

    /// <summary>For a table's row that has no nodes for its cells: the table's columns, one child each,
    /// made when a client asks (<see cref="AtSpiTableCells"/>); null for every other object.</summary>
    internal AccessibleColumns? Cells =>
        ItemOf is { } items ? (items as AtSpiServedItems)?.List.Node?.Columns
        : Node is { Role: AccessibilityRole.Row, Children.Count: 0, Parent.Columns: { } columns } ? columns : null;

    /// <summary>How many children: a list served on demand's items, however many, a table's row's cells,
    /// or the children the snapshot has.</summary>
    public int ChildCount => Served is { } served ? served.Count : Cells is { } cells ? cells.Count : ChildPaths.Count;

    /// <summary>The path of child <paramref name="index"/>, or null past the end: an item of a list
    /// served on demand is made when it is first asked for (<see cref="AtSpiServedItems.Item"/>).</summary>
    public string? ChildPathAt(int index) =>
        Served is { } served ? served.Item(index)?.Path
        : Cells is { } cells ? (uint)index < (uint)cells.Count ? AtSpiTableCells.PathFor(Path, cells.KeyOf(index)) : null
        : (uint)index < (uint)ChildPaths.Count ? ChildPaths[index] : null;
    public bool HasAction => Action is not null;

    /// <summary>The action's name in the app's language, as a screen reader says it.</summary>
    public string LocalizedActionName => Action switch
    {
        AtSpiActionKind.Click => HultUIStrings.Current.ActionClick,
        AtSpiActionKind.Toggle => HultUIStrings.Current.ActionToggle,
        AtSpiActionKind.Select => HultUIStrings.Current.ActionSelect,
        AtSpiActionKind.Edit => HultUIStrings.Current.ActionEdit,
        _ => "",
    };

    /// <summary>The AT-SPI action name reported via the Action interface, the same in every language.</summary>
    public string ActionName => Action switch
    {
        AtSpiActionKind.Click => "click",
        AtSpiActionKind.Toggle => "toggle",
        AtSpiActionKind.Select => "select",
        AtSpiActionKind.Edit => "edit",
        _ => "",
    };

    /// <summary>The AT-SPI interface names this object advertises via GetInterfaces.</summary>
    public string[] Interfaces
    {
        get
        {
            var list = new List<string>(5)
            {
                AtSpiConstants.AccessibleInterface,
                // An application has no box.
                IsRoot ? AtSpiConstants.ApplicationInterface : AtSpiConstants.ComponentInterface,
            };
            if (HasAction) list.Add(AtSpiConstants.ActionInterface);
            // Not Value for a string value: AT-SPI's Value is a number (a slider's), and it was
            // advertised here with no handler behind it, so a client asking got UnknownMethod.
            if (Text is not null || TextSource is not null) list.Add(AtSpiConstants.TextInterface);
            // A number in a range, as Chromium and GTK advertise it for a slider, a progress bar and
            // a spin button.
            if (Range is not null) list.Add(AtSpiConstants.ValueInterface);
            if (AtSpiTable.IsTable(this)) list.Add(AtSpiConstants.TableInterface);
            if (ItemOf is AtSpiTableCells || Node is { Column: >= 0 }) list.Add(AtSpiConstants.TableCellInterface);
            return [.. list];
        }
    }

    /// <summary>Builds the object path for a node from its element id (the window's is well-known).</summary>
    public static string PathFor(AccessibilityNode node, bool isWindow) =>
        isWindow ? AtSpiConstants.WindowPath : PathFor(node.ElementId);

    /// <summary>The object path of an element that is not the window: the id written straight into
    /// the path's one string. Adding the id to the prefix made the id's own string first, then
    /// the path, and the snapshot makes a path for every node on every rebuild. (Not an
    /// interpolated string: until the JIT optimizes it, its generic append boxes the id.)</summary>
    public static string PathFor(ElementId id)
    {
        Span<char> digits = stackalloc char[20];   // a ulong has at most 20 digits
        id.Value.TryFormat(digits, out int length, provider: CultureInfo.InvariantCulture);
        return string.Concat(AtSpiConstants.AccessiblePathPrefix.AsSpan(), digits[..length]);
    }

    /// <summary>
    /// The application's name on the bus, which a screen reader announces for it: the entry
    /// assembly's, as the CEF engine names the application's profile folder. Not the
    /// executable's, which under <c>dotnet app.dll</c> is "dotnet" for every application.
    /// </summary>
    public static readonly string ApplicationName =
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name
        ?? System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath)
        ?? "HultUI";

    public static AtSpiAccessible From(
        AccessibilityNode node, bool isWindow, string parentPath, int indexInParent, float scale)
        => From(node, PathFor(node, isWindow), isWindow, parentPath, indexInParent, scale, ChildPathsOf(node));

    /// <summary>Whether the object keeps the node's value: a node that offers no text, or a one-line
    /// field's, which is short and told as its value too; not a document's, read when asked.</summary>
    private static bool KeepsValue(AccessibilityNode node) =>
        node.TextSource is null || node.TextVersion is { TellsValue: true };

    /// <summary>The paths of a node's children, in order, in an array of the exact length.</summary>
    public static string[] ChildPathsOf(AccessibilityNode node)
    {
        var children = node.Children;   // by index: foreach over the interface boxes an enumerator
        if (children.Count == 0) return [];
        var paths = new string[children.Count];
        for (int i = 0; i < paths.Length; i++)
            paths[i] = PathFor(children[i].ElementId);
        return paths;
    }

    /// <summary>
    /// The object for <paramref name="node"/>, published at <paramref name="path"/>, listing its
    /// children at <paramref name="childPaths"/>. The bridge's walk makes each path once: it lists
    /// a child under its parent and publishes the child at the same string.
    /// </summary>
    public static AtSpiAccessible From(
        AccessibilityNode node, string path, bool isWindow, string parentPath, int indexInParent, float scale,
        string[] childPaths)
    {
        uint role = isWindow ? AtSpiConstants.RoleFrame : RoleOf(node);

        return new AtSpiAccessible
        {
            ElementId = node.ElementId,
            Path = path,
            IsWindow = isWindow,
            Role = role,
            // The window has its title for a name, which the bridge gives it.
            Name = isWindow ? "" : node.Name ?? "",
            Description = node.ErrorAndDescription ?? "",
            // A node that offers text is read through its source when asked: its text and value
            // are made only then (a long document's are 1.5 MB), and its changes are text changes.
            // A one-line field keeps its value, which is short and told as its value too
            // (AccessibleTextVersion.TellsValue).
            Value = KeepsValue(node) ? node.Value : null,
            // Its box and offscreen state, read from it; AT-SPI reports device pixels (Scale).
            Node = node,
            // A list's or a menu's item can have the reader's focus (its container's current item), as
            // a GTK list's row can.
            Focusable = node.IsFocusable || VirtualItemId.IsItem(node.ElementId),
            Focused = node.IsFocused,
            Enabled = node.IsEnabled,
            Selectable = SelectableOf(node),
            Selected = SelectedOf(node),
            Toggled = ToggledOf(node),
            Expanded = node.Expanded,
            Range = node.Range,
            Text = TextOf(node, null),
            TextSource = node.TextSource,
            Scale = scale,
            ParentPath = parentPath,
            IndexInParent = indexInParent,
            ChildPaths = childPaths,
            Action = ActionFor(node.Role),
        };
    }

    /// <summary>
    /// Takes what <see cref="From"/> would make for <paramref name="node"/> at this place: the node,
    /// every property read from it, the parent and the index. Writes only what differs, each
    /// property whole, and allocates nothing but for a range's value that changed. Not the
    /// children's paths, which the bridge keeps or replaces after it has been through the children.
    /// UI thread.
    /// </summary>
    public void Refresh(AccessibilityNode node, string parentPath, int indexInParent, float scale)
    {
        if (!ReferenceEquals(_node, node)) Node = node;
        uint role = IsWindow ? AtSpiConstants.RoleFrame : RoleOf(node);
        if (_role != role) Role = role;
        string name = IsWindow ? _name : node.Name ?? "";
        if (!string.Equals(_name, name)) Name = name;
        string description = node.ErrorAndDescription ?? "";
        if (!string.Equals(_description, description)) Description = description;
        var textSource = node.TextSource;
        // The value before the range: the range's setter keeps the value it finds.
        string? value = KeepsValue(node) ? node.Value : null;
        if (!string.Equals(Value, value)) Value = value;
        var range = node.Range;
        if (Range != range) Range = range;
        bool focusable = node.IsFocusable || VirtualItemId.IsItem(node.ElementId);
        if (_focusable != focusable) Focusable = focusable;
        if (_focused != node.IsFocused) Focused = node.IsFocused;
        if (_enabled != node.IsEnabled) Enabled = node.IsEnabled;
        bool selectable = SelectableOf(node);
        if (_selectable != selectable) Selectable = selectable;
        bool selected = SelectedOf(node);
        if (_selected != selected) Selected = selected;
        bool? toggled = ToggledOf(node);
        if (FromTriState(_toggled) != toggled) Toggled = toggled;
        if (FromTriState(_expanded) != node.Expanded) Expanded = node.Expanded;
        var text = TextOf(node, _text);
        if (!ReferenceEquals(_text, text)) Text = text;
        if (!ReferenceEquals(_textSource, textSource)) TextSource = textSource;
        if (_scale != scale) Scale = scale;
        if (!string.Equals(_parentPath, parentPath)) ParentPath = parentPath;
        if (_indexInParent != indexInParent) IndexInParent = indexInParent;
        var action = ActionFor(node.Role);
        if (Action != action) Action = action;
    }

    /// <summary>One of a set a reader can select in: a node with a selected state, a tab, an item. Not a
    /// radio button, which is checked (<see cref="ToggledOf"/>).</summary>
    private static bool SelectableOf(AccessibilityNode node) =>
        node.Role is not (AccessibilityRole.MenuItem or AccessibilityRole.RadioButton)
        && (node.IsSelected is not null || node.Role is AccessibilityRole.Tab or AccessibilityRole.ListItem
            or AccessibilityRole.Row or AccessibilityRole.TreeItem);

    /// <summary>Selected, from the node's state: not a menu's entry, which is no choice of a set to a
    /// reader (as a Win32 or a WinUI menu's is not): the entry the keyboard is on has the focus.</summary>
    internal static bool SelectedOf(AccessibilityNode node) =>
        node.IsSelected == true && node.Role is not (AccessibilityRole.MenuItem or AccessibilityRole.RadioButton);

    /// <summary>Checked or not: a radio button's selected state is this on AT-SPI, as GTK and browsers give
    /// it. Orca reads a radio button by it, and said "not selected" of the one that was.</summary>
    internal static bool? ToggledOf(AccessibilityNode node) =>
        node.Role == AccessibilityRole.RadioButton ? node.IsSelected == true : node.IsToggled;

    /// <summary>
    /// Whether what the node is set to is its text here: a field or a combo box that offers no text (a time
    /// field's parts, a dropdown's choice). AT-SPI's Value is a number, so a reader has no other place to
    /// read it, and Orca said "entry" of a time field and not the time.
    /// </summary>
    internal static bool ValueIsText(AccessibilityNode node) =>
        node.Role is AccessibilityRole.TextInput or AccessibilityRole.ComboBox
        && node is { TextSource: null, Text: null, Range: null, Value: not null };

    /// <summary>The object's text: the node's, or its value (<see cref="ValueIsText"/>), for which
    /// <paramref name="now"/> is kept while it says the same.</summary>
    internal static AccessibleText? TextOf(AccessibilityNode node, AccessibleText? now) =>
        ValueIsText(node) ? now?.Text == node.Value ? now : new AccessibleText(node.Value!)
        : node.TextSource is null ? node.Text : null;

    /// <summary>The <c>valuetext</c> attribute: a combo box's choice; null for anything else, or none.</summary>
    public static string? ValueTextOf(AccessibilityNode node) =>
        node is { Role: AccessibilityRole.ComboBox, Value: { Length: > 0 } value } ? value : null;

    /// <summary>The role a reader is told, for anything but the window. A password is a role of
    /// its own on AT-SPI, where UIA has a flag on an edit control.</summary>
    public static uint RoleOf(AccessibilityNode node) =>
        node.IsPassword ? AtSpiConstants.RolePasswordText : AtSpiConstants.MapRole(node.Role);

    /// <summary>What the node is related to: its label, or the field it labels, each the other's; null for
    /// neither. What is wrong with a field is in its description: <c>error-message</c> wants an object to
    /// point at, and the message need not be one.</summary>
    public static (uint Type, ElementId Target)? RelationOf(AccessibilityNode node) =>
        node.LabelledBy is { } label ? (AtSpiConstants.RelationLabelledBy, label)
        : node.LabelFor is { } field ? (AtSpiConstants.RelationLabelFor, field) : null;

    /// <summary>The language the object, or one above it, was given (<see cref="AccessibilityNode.Language"/>).</summary>
    public string? Language => ItemOf is { } items ? items.Language : Node?.Language;

    /// <summary>
    /// The locale of an object with words in <paramref name="language"/>, or else in the app's: "sv_SE.UTF-8",
    /// as ATK's objects have it from the C library. Empty where neither is known, and Orca keeps its
    /// voice. It takes the language and the region of it, so a script in the tag is left out.
    /// </summary>
    public static string LocaleOf(string? language)
    {
        if ((language ?? Strings.Language) is not { } tag) return "";
        string[] parts = tag.Split('-');
        string? region = null;
        for (int i = 1; i < parts.Length && region is null && parts[i].Length > 1; i++)
            if (parts[i].Length == 2 || parts[i].Length == 3 && char.IsAsciiDigit(parts[i][0])) region = parts[i].ToUpperInvariant();
        return parts[0].ToLowerInvariant() + (region is null ? "" : "_" + region) + ".UTF-8";
    }

    /// <summary>The <c>level</c> attribute: a heading's level; null for a node that is none.</summary>
    public static string? LevelOf(AccessibilityNode node) =>
        node.HeadingLevel is > 0 and var level ? level.ToString(CultureInfo.InvariantCulture) : null;

    private static AtSpiActionKind? ActionFor(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button or AccessibilityRole.Link or AccessibilityRole.ColumnHeader => AtSpiActionKind.Click,
        AccessibilityRole.Checkbox or AccessibilityRole.Switch => AtSpiActionKind.Toggle,
        AccessibilityRole.RadioButton => AtSpiActionKind.Select,
        AccessibilityRole.Tab or AccessibilityRole.ListItem or AccessibilityRole.Row or AccessibilityRole.TreeItem
            or AccessibilityRole.MenuItem => AtSpiActionKind.Click,
        _ => null,
    };
}

/// <summary>The kind of activation an accessible exposes through the Action interface.</summary>
[SupportedOSPlatform("linux")]
internal enum AtSpiActionKind
{
    /// <summary>Dispatch a click (buttons, links, list items).</summary>
    Click,
    /// <summary>Flip a checkbox / switch.</summary>
    Toggle,
    /// <summary>Select a radio button.</summary>
    Select,
    /// <summary>Begin editing a table's cell in place, by GTK's name for it.</summary>
    Edit,
}
