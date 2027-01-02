using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

// The element's own Flex/Box properties shadow the builder classes inside this
// type, so alias the builders.
using BoxBuild = HultUI.Core.Builders.Box;
using TextBuild = HultUI.Core.Builders.Text;

namespace HultUI.Core.Elements;

public enum TabStyle : byte
{
    Underline,
    Pill,
    Enclosed
}

public enum TabPlacement : byte
{
    Top,
    Bottom,
    Left,
    Right
}

/// <summary>What a strip does with more tabs than fit.</summary>
public enum TabStripOverflow : byte
{
    /// <summary>As before: the tabs keep their size and run past the edge.</summary>
    None,
    /// <summary>Tabs shrink to their label's minimum width (<see cref="TabsElement.LabelWidth"/>),
    /// then the strip scrolls, with buttons to step it and a list of every tab.</summary>
    Scroll,
}

/// <summary>A tab dropped on this strip from another strip of the same drag group.</summary>
/// <param name="Key">The dropped tab's <see cref="TabItem.Key"/>.</param>
/// <param name="FromIndex">Its index in the strip it came from.</param>
/// <param name="ToIndex">Where it goes in this one: before the tab now at that index, or at the
/// end when it equals the number of tabs.</param>
public readonly record struct TabDrop(string Key, int FromIndex, int ToIndex);

/// <summary>A single tab: its header text (plus optional badge/close) and a factory
/// for the panel shown when it is selected.</summary>
public sealed class TabItem
{
    public required string Label { get; init; }
    public required Func<Element> Content { get; init; }
    public string? Badge { get; init; }
    /// <summary>When set, the tab shows a close affordance that runs this.</summary>
    public Action? OnClose { get; init; }
    /// <summary>Keep the built panel alive across tab switches (preserves its state).</summary>
    public bool KeepAlive { get; init; }
    /// <summary>Who this tab is across rebuilds, whatever its label says: its header, its kept
    /// panel and the selection follow the key. Unique within a strip. Required for a tab to be
    /// dragged to another strip (<see cref="TabsElement.DragGroup"/>). Null: known by its label,
    /// as before.</summary>
    public string? Key { get; init; }
    /// <summary>Artwork before the label, made for the colour the label is drawn in (the open tab's
    /// and the others' differ); the same shape as <see cref="ContextMenuItem.Icon"/>.</summary>
    public Func<Color, IImageSource?>? Icon { get; init; }
    public string? Tooltip { get; init; }
    /// <summary>What a screen reader calls the tab, instead of its label and badge: say here what
    /// an icon means ("etc, locked").</summary>
    public string? AccessibleName { get; init; }
    /// <summary>Draws the label in italics, as for a name the user gave the tab.</summary>
    public bool IsItalic { get; init; }
    /// <summary>Draws the label in bold, as for the tab an app wants to stand out (the active
    /// panel's current tab).</summary>
    public bool IsBold { get; init; }
    /// <summary>The tab's own menu, on a right-click on its header (and the context-menu keys
    /// while it has the keyboard). Asked for when it opens. In a strip whose tabs can be dragged,
    /// the moves a drag makes come after these items (<see cref="TabsElement.OnTabMoved"/>,
    /// <see cref="TabsElement.DragGroup"/>).</summary>
    public Func<IReadOnlyList<ContextMenuItem>>? ContextMenu { get; init; }
}

/// <summary>
/// A tabbed container: a strip of tab headers plus the selected tab's content.
/// Follows the built-in-widget pattern — a custom element that themes itself via
/// <see cref="ApplyTheme"/>. Supports three styles and four placements.
/// </summary>
/// <remarks>
/// <para><b>Keyboard.</b> The ARIA tab pattern: Tab stops at the open tab only; the arrow keys
/// along the strip (Left and Right, or Up and Down for a strip down the side) go to the next
/// tab round the ends and open it; Home and End go to the first and last; Enter and Space open
/// a tab that has focus without being open; Delete and a middle click close a closable one;
/// Ctrl+Shift+PageUp and Ctrl+Shift+PageDown move it when the strip has
/// <see cref="OnTabMoved"/>.</para>
///
/// <para><b>Moving without a drag.</b> Every move a drag can make is in the tab's context menu too
/// (right click, a long press, the Menu key), after the app's own items: "Move left" and "Move right"
/// with <see cref="OnTabMoved"/>, and "Move to …" for each other strip on screen of its
/// <see cref="DragGroup"/>, named by that strip's <see cref="Element.AccessibleName"/>, else by its
/// open tab.</para>
///
/// <para><b>Elements.</b> The element owns its children (<see cref="ManagesOwnChildren"/>) and
/// keeps them: the strip, a header for each tab, and the panel's host. A switch restyles two
/// headers and swaps the panel, so a reader hears the selection move rather than the tabs being
/// replaced, and the keyboard stays where it is. A rebuild of the app patches the open panel
/// from the tab's function, as it would any child, so what is in it keeps its state.</para>
///
/// <para><b>Which tab is which.</b> Across a rebuild a tab is known by its
/// <see cref="TabItem.Key"/> when it has one; otherwise by its label, or, when no
/// tab came or went, by its place, so a renamed tab is still itself. Its header, its kept panel
/// and the selection go with it: the open tab stays open when tabs close around it, and when it
/// closes, the tab in its place opens. A panel is only ever patched from its own tab's.</para>
/// </remarks>
public sealed class TabsElement : BoxElement
{
    private readonly List<TabItem> _tabs = [];
    private readonly TabStripElement _strip;
    private readonly List<TabHeaderElement> _headers = [];
    private readonly BoxElement _panelHost = new();
    private Element? _panel;
    /// <summary>The tab the panel showing was built for.</summary>
    private PanelKey _panelKey;
    private readonly Dictionary<PanelKey, Element> _aliveContent = [];
    private TabStyle _style = TabStyle.Underline;
    private TabPlacement _placement = TabPlacement.Top;
    private int _selectedIndex;
    private bool _indexExplicitlySet;
    private Action<int>? _onSelectionChanged;
    private Theme _theme = Theme.Light;
    private bool _built;
    /// <summary>A header that had the keyboard went with its tab; the open tab takes it.</summary>
    private bool _keyboardLeft;
    private bool _closeButtons = true;
    private bool _hideSingle;
    private Action? _onNewTab;
    /// <summary>The strip's wrapper, while something sits beside the tabs (the "+"): it carries
    /// the strip's look, and the strip keeps only the tabs.</summary>
    private BoxElement? _bar;
    private BoxElement? _add;
    private Action<int, int>? _onTabMoved;
    private string? _dragGroup;
    private Action<TabDrop>? _onTabDropped;
    private TabStripOverflow _overflow;
    private float _labelMin = 48f;
    private float _labelMax = 200f;
    private bool _labelWidthSet;
    private StripScroller? _scroller;
    private BoxElement? _back;
    private BoxElement? _forward;
    private BoxElement? _list;
    /// <summary>Whether the scrolling strip is wider than its view: ‹ › ▾ show while it is.</summary>
    private bool _overflowing;
    /// <summary>‹ › were last written for a line that starts on the right.</summary>
    private bool _stepsRtl;
    /// <summary>The open tab is to be brought into view at the scroller's next layout.</summary>
    private bool _revealPending;
    /// <summary>The open tab and its place when it was last brought into view.</summary>
    private (Element? Header, int Index) _revealed = (null, -1);

    public TabsElement()
    {
        _strip = new TabStripElement(this);
        RegisterDropTarget(_strip);
        _strip.Role = AccessibilityRole.TabList;
        _strip.Flex.FlexShrink = 0;
        _panelHost.Role = AccessibilityRole.TabPanel;
        _panelHost.Flex.FlexGrow = 1;
    }

    public new static TabsElement New([OriginFile] string? file = null, [OriginLine] int line = 0) => new TabsElement().WithOrigin(file, line);

    public int SelectedIndex => _selectedIndex;

    internal override bool ManagesOwnChildren => true;

    // ──── Fluent configuration ────

    public TabsElement Tab(string label, Func<Element> content, string? badge = null, bool keepAlive = false, Action? onClose = null) =>
        Tab(new TabItem { Label = label, Content = content, Badge = badge, KeepAlive = keepAlive, OnClose = onClose });

    /// <exception cref="ArgumentException">Another tab of this strip has the same
    /// <see cref="TabItem.Key"/>.</exception>
    public TabsElement Tab(TabItem tab)
    {
        if (tab.Key is { } key && _tabs.Exists(t => t.Key == key))
            throw new ArgumentException($"Two tabs have the key \"{key}\".", nameof(tab));
        _tabs.Add(tab);
        if (_built) Sync();
        return this;
    }

    public TabsElement Style(TabStyle style) { _style = style; if (_built) Sync(); return this; }
    public TabsElement Placement(TabPlacement placement) { _placement = placement; if (_built) Sync(); return this; }
    public TabsElement Selected(int index) { _selectedIndex = index; _indexExplicitlySet = true; if (_built) Sync(); return this; }
    public TabsElement OnTabChanged(Action<int> handler) { _onSelectionChanged = handler; return this; }
    /// <summary>Whether a closable tab shows its "×" (default true). Off, Delete and a middle
    /// click still close it.</summary>
    public TabsElement ShowCloseButtons(bool show = true) { _closeButtons = show; if (_built) Sync(); return this; }
    /// <summary>Hides the strip while there is one tab or none; the panel stays as it is.</summary>
    public TabsElement HideStripWhenSingle(bool hide = true) { _hideSingle = hide; if (_built) Sync(); return this; }
    /// <summary>Ends the strip with a "+" button, named "New tab", that runs
    /// <paramref name="handler"/>.</summary>
    public TabsElement OnNewTab(Action handler) { _onNewTab = handler; if (_built) Sync(); return this; }

    /// <summary>What the strip does with more tabs than fit; <see cref="TabStripOverflow.None"/>
    /// by default.</summary>
    public TabsElement StripOverflow(TabStripOverflow overflow) { _overflow = overflow; if (_built) Sync(); return this; }

    /// <summary>Labels stay on one line, cut with an ellipsis: never narrower than
    /// <paramref name="min"/> nor wider than <paramref name="max"/>, in layout units. A strip that
    /// scrolls uses 48 and 200 until this is called.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="min"/> is negative or NaN,
    /// or <paramref name="max"/> is below it.</exception>
    public TabsElement LabelWidth(float min, float max)
    {
        if (!(min >= 0f)) throw new ArgumentOutOfRangeException(nameof(min), min, "The minimum must be 0 or more.");
        if (!(max >= min)) throw new ArgumentOutOfRangeException(nameof(max), max, "The maximum must not be below the minimum.");
        _labelMin = min;
        _labelMax = max;
        _labelWidthSet = true;
        if (_built) Sync();
        return this;
    }

    /// <summary>Opens the list of every tab as a menu, the open one checked; choosing one opens it.
    /// Call it on the live element (hold it with a <see cref="Reactivity.Ref{T}"/>). From the
    /// keyboard the first entry starts highlighted.</summary>
    public void ShowTabList(bool fromKeyboard = true)
    {
        if (_tabs.Count == 0 || OverlayHost is not { } host) return;
        Element anchor = _list is { IsHosted: true } ? _list
            : _selectedIndex < _headers.Count && _headers[_selectedIndex].IsHosted ? _headers[_selectedIndex]
            : this;
        var box = anchor.WindowBorderBox;
        var items = new List<ContextMenuItem>(_tabs.Count);
        for (int i = 0; i < _tabs.Count; i++)
        {
            int index = i;
            var tab = _tabs[i];
            items.Add(new ContextMenuItem
            {
                // Data: a folder called "R&D" reads as written, so no mnemonics.
                Label = tab.Label,
                // The check mark shares the icon's column, and an icon would hide it.
                Icon = i == _selectedIndex ? null : tab.Icon,
                IsChecked = i == _selectedIndex,
                Action = () => SetSelected(index),
            });
        }
        host.OpenMenu(items, new Point(IsRightToLeft ? box.Right : box.X, box.Bottom), new MenuRequest
        {
            HighlightFirst = fromKeyboard,
            LayoutDirection = ResolvedInherited.LayoutDirection,
        });
    }

    /// <summary>Lets the user move tabs: by dragging a header along the strip, with
    /// Ctrl+Shift+PageUp and Ctrl+Shift+PageDown on the tab that has the keyboard, and from the tab's
    /// context menu. The handler is asked to move the tab at <c>from</c> so that it ends up at index <c>to</c>; the app moves it
    /// in its list and rebuilds, as it does for <see cref="TabItem.OnClose"/>.</summary>
    public TabsElement OnTabMoved(Action<int, int> handler) { _onTabMoved = handler; if (_built) Sync(); return this; }

    /// <summary>Lets tabs be moved between strips that name the same group, by a drag or from the
    /// tab's context menu, which puts it last. A tab dropped here from another strip of the group
    /// arrives at <paramref name="onDropped"/>; the app moves it from one list to the other and
    /// rebuilds both. Only tabs with a <see cref="TabItem.Key"/> can cross. Name each strip with
    /// <see cref="Element.AccessibleName"/>: the menu says "Move to" and that name.</summary>
    /// <exception cref="ArgumentException"><paramref name="group"/> is empty.</exception>
    public TabsElement DragGroup(string group, Action<TabDrop> onDropped)
    {
        ArgumentException.ThrowIfNullOrEmpty(group);
        ArgumentNullException.ThrowIfNull(onDropped);
        _dragGroup = group;
        _onTabDropped = onDropped;
        if (_built) Sync();
        return this;
    }

    // ──── Theming + reconciliation ────

    // The names of the bar's buttons and of each tab's "×".
    internal override void OnStringsChanged()
    {
        if (_built) Sync();
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        // First theming is where the colours become known, and a theme swap changes them;
        // the parts are styled here so they resolve in the same style pass.
        if (_built && ReferenceEquals(theme, _theme)) return;
        _theme = theme;
        Sync();
    }

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is not TabsElement tabs) return;

        var before = Keys();
        _tabs.Clear();
        _tabs.AddRange(tabs._tabs);
        _style = tabs._style;
        _placement = tabs._placement;
        _onSelectionChanged = tabs._onSelectionChanged;
        _closeButtons = tabs._closeButtons;
        _hideSingle = tabs._hideSingle;
        _onNewTab = tabs._onNewTab;
        _onTabMoved = tabs._onTabMoved;
        _dragGroup = tabs._dragGroup;
        _onTabDropped = tabs._onTabDropped;
        _overflow = tabs._overflow;
        _labelMin = tabs._labelMin;
        _labelMax = tabs._labelMax;
        _labelWidthSet = tabs._labelWidthSet;
        var after = Keys();
        var moved = Follow(before, after);

        // Adopt an explicitly-controlled index; otherwise the open tab stays open wherever it
        // went, and when it went altogether the tab now in its place opens.
        if (tabs._indexExplicitlySet)
            _selectedIndex = tabs._selectedIndex;
        else if (_selectedIndex < moved.Length && moved[_selectedIndex] >= 0)
            _selectedIndex = moved[_selectedIndex];
        _selectedIndex = Math.Clamp(_selectedIndex, 0, Math.Max(0, _tabs.Count - 1));

        FollowPanels(before, after, moved);
        if (!_built) return;
        int focusedWas = _headers.FindIndex(h => h.IsFocused);
        FollowHeaders(moved);
        PatchOpenPanel();
        Sync();

        // A reorder sends readers no signal (a caching one keeps the old order), so a header with
        // the keyboard that changed place says where it is now: a move by key or by drag.
        if (focusedWas >= 0 && before.Count == after.Count && focusedWas < moved.Length
            && moved[focusedWas] is var now && now >= 0 && now != focusedWas)
        {
            var tab = _tabs[now];
            _headers[now].Announce(HultUIStrings.Current.TabMoved(tab.AccessibleName ?? tab.Label, now + 1, _tabs.Count));
        }
    }

    /// <summary>Which tab each tab is: its key, or its label and which of the tabs with that
    /// label.</summary>
    private List<PanelKey> Keys()
    {
        var keys = new List<PanelKey>(_tabs.Count);
        for (int i = 0; i < _tabs.Count; i++)
            keys.Add(KeyOf(i));
        return keys;
    }

    /// <summary>
    /// Where each tab of the last build is in this one, or -1 for one that is gone. A tab is
    /// the one with the same key, or for an unkeyed tab the same label; and when no tab came or
    /// went, an unkeyed tab whose label is new is the one that was in its place, renamed — a "•"
    /// for unsaved changes, say. A key is never another key renamed.
    /// </summary>
    private static int[] Follow(List<PanelKey> before, List<PanelKey> after)
    {
        var moved = new int[before.Count];
        for (int i = 0; i < before.Count; i++)
            moved[i] = after.IndexOf(before[i]);
        if (before.Count == after.Count)
            for (int i = 0; i < moved.Length; i++)
                if (moved[i] < 0 && !before[i].Keyed && !after[i].Keyed && !before.Contains(after[i]))
                    moved[i] = i;
        return moved;
    }

    /// <summary>The headers go with their tabs, so a closed tab's header is the one that goes,
    /// and the one with the keyboard on it keeps it wherever it moved.</summary>
    private void FollowHeaders(int[] moved)
    {
        var next = new TabHeaderElement?[_tabs.Count];
        for (int i = 0; i < _headers.Count; i++)
        {
            if (i < moved.Length && moved[i] >= 0)
                next[moved[i]] = _headers[i];
            else
                _keyboardLeft |= _headers[i].IsFocused;
        }
        _headers.Clear();
        foreach (var header in next)
            _headers.Add(header ?? new TabHeaderElement(this));
    }

    /// <summary>The open panel and the kept ones go with their tabs too; one whose tab is gone
    /// is no tab's.</summary>
    private void FollowPanels(List<PanelKey> before, List<PanelKey> after, int[] moved)
    {
        PanelKey? Next(PanelKey key)
        {
            int i = before.IndexOf(key);
            return i >= 0 && moved[i] >= 0 ? after[moved[i]] : null;
        }

        if (_panel is not null)
            _panelKey = Next(_panelKey) ?? default;

        if (_aliveContent.Count == 0) return;
        var kept = new List<(PanelKey, Element)>(_aliveContent.Count);
        foreach (var (key, panel) in _aliveContent)
            if (Next(key) is { } now && _tabs[after.IndexOf(now)].KeepAlive)
                kept.Add((now, panel));
        _aliveContent.Clear();
        foreach (var (key, panel) in kept)
            _aliveContent[key] = panel;
    }

    internal void SetSelected(int index)
    {
        if (index < 0 || index >= _tabs.Count || index == _selectedIndex) return;
        _selectedIndex = index;
        Sync();
        _onSelectionChanged?.Invoke(index);
    }

    private void Open(int index, bool focus)
    {
        SetSelected(index);
        if (focus && index < _headers.Count)
            _headers[index].Focus();
    }

    private void Close(int index)
    {
        if (index < _tabs.Count)
            _tabs[index].OnClose?.Invoke();
    }

    private bool Closable(int index) => index < _tabs.Count && _tabs[index].OnClose is not null;

    private bool Horizontal => _placement is TabPlacement.Top or TabPlacement.Bottom;

    // ──── The parts, kept and brought in line ────

    /// <summary>Brings the parts in line with the tabs, the style, the placement and the
    /// selection, in place.</summary>
    private void Sync()
    {
        _built = true;
        _selectedIndex = _tabs.Count == 0 ? 0 : Math.Clamp(_selectedIndex, 0, _tabs.Count - 1);

        bool horizontal = Horizontal;
        Flex.Direction = horizontal ? FlexDirection.Column : FlexDirection.Row;
        EnsureBar();
        // An automation id given to the element is the tab list's, which a test looks for.
        _strip.AutomationId = AutomationId;
        StyleStrip(horizontal);
        StylePanelHost();

        // One header per tab. A header that goes with the keyboard on it hands the keyboard
        // to the open tab: the tab it was on has just been closed, most likely with Delete,
        // and the keyboard user is still in the strip.
        while (_headers.Count < _tabs.Count)
            _headers.Add(new TabHeaderElement(this));
        if (!SameChildren(_strip, _headers))
            _strip.ReplaceChildren([.. _headers]);
        for (int i = 0; i < _headers.Count; i++)
            _headers[i].Show(i, _tabs[i], i == _selectedIndex);
        // A new open tab, or the open tab moved: the scroller brings it into view when next laid
        // out. Nothing else does, so a strip the user scrolled stays where it is on a rebuild.
        // Headers follow their tabs through renames, so the pair changes only when that happens.
        if (_tabs.Count > 0 && (!ReferenceEquals(_headers[_selectedIndex], _revealed.Header) || _selectedIndex != _revealed.Index))
        {
            _revealed = (_headers[_selectedIndex], _selectedIndex);
            _revealPending = true;
        }

        ShowPanel();
        _panelHost.AccessibleName = _tabs.Count == 0 ? null : _tabs[_selectedIndex].Label;
        Arrange();
        MarkLayoutDirty();
        MarkPaintDirty();

        if (_keyboardLeft)
        {
            _keyboardLeft = false;
            // With the strip hidden the open tab's header is out of the tree: the panel takes it.
            if (StripShown && _headers.Count > 0) _headers[_selectedIndex].Focus();
            else if (FirstFocusable(_panelHost) is { } inPanel) inPanel.Focus();
            else FocusManager?.ClearFocus();
        }
    }

    private bool StripShown => !(_hideSingle && _tabs.Count <= 1);

    /// <summary>What sits beside the panel: the bar when there is one, else the strip.</summary>
    private BoxElement StripPart => _bar ?? _strip;

    private void Arrange()
    {
        if (!StripShown)
        {
            if (Children.Count != 1 || !ReferenceEquals(Children[0], _panelHost))
            {
                // A header leaving with the keyboard on it hands it on, as a closed tab's does.
                foreach (var header in _headers) _keyboardLeft |= header.IsFocused;
                _keyboardLeft |= _add is { IsFocused: true } || _list is { IsFocused: true };
                ReplaceChildren(_panelHost);
            }
            return;
        }
        bool stripFirst = _placement is TabPlacement.Top or TabPlacement.Left;
        Element strip = StripPart;
        Element first = stripFirst ? strip : _panelHost;
        Element second = stripFirst ? _panelHost : strip;
        if (Children.Count != 2 || !ReferenceEquals(Children[0], first) || !ReferenceEquals(Children[1], second))
            ReplaceChildren(first, second);
    }

    private static Element? FirstFocusable(Element root)
    {
        if (root.IsFocusable && root.TabIndex >= 0) return root;
        var children = root.Children;
        for (int i = 0; i < children.Count; i++)
            if (FirstFocusable(children[i]) is { } found) return found;
        return null;
    }

    // ──── The bar: the strip and what sits beside it ────

    private bool NeedsBar => _onNewTab is not null || _overflow == TabStripOverflow.Scroll;

    /// <summary>Makes the bar when something needs a place beside the tabs, and takes it away
    /// when nothing does, so a strip with no such option keeps today's tree.</summary>
    private void EnsureBar()
    {
        if (NeedsBar && _bar is null)
        {
            _bar = new BoxElement();
            _bar.Flex.FlexShrink = 0;
            _bar.Flex.AlignItems = AlignItems.Center;
            RegisterDropTarget(_bar);
            // The strip takes the room, so the "+" sits at the far end.
            _strip.Flex.FlexGrow = 1;
        }
        else if (!NeedsBar && _bar is not null)
        {
            // Arrange takes the strip out of the bar as it puts it back beside the panel: a
            // move, so nothing in it is unmounted.
            _bar = null;
            _strip.Flex.FlexGrow = 0;
        }

        if (_overflow == TabStripOverflow.Scroll && _scroller is null)
        {
            _scroller = new StripScroller(this);
            // Out of the bar and into the scroller; the scroller then grows, and the strip shrinks
            // to the sum of its tabs' minimums and no further, which is when it scrolls.
            _scroller.AddChild(_strip);
            _strip.Flex.FlexGrow = 0;
            _strip.Flex.FlexShrink = 1;
        }
        else if (_overflow == TabStripOverflow.None && _scroller is not null)
        {
            _scroller = null;
            _overflowing = false;
            _strip.Flex.FlexShrink = 0;
            _strip.Flex.FlexGrow = _bar is null ? 0 : 1;
        }
        _scroller?.Configure(Horizontal);
        if (_bar is not null) ArrangeBar();
    }

    /// <summary>The bar's parts: the strip (in its scroller when it scrolls), ‹ › while it
    /// overflows sideways, ▾ while it overflows, and the "+". The first of the two goes back to the
    /// first tab, so where a line starts on the right it is the one that points and says right.</summary>
    private void ArrangeBar()
    {
        if (_bar is null) return;
        bool list = _overflowing && _scroller is not null;
        bool steps = list && Horizontal;
        bool add = _onNewTab is not null;
        var words = HultUIStrings.Current;
        if (steps)
        {
            bool rtl = _stepsRtl = IsRightToLeft;
            Show(_back ??= StripButton("‹", _ => Step(-1), focusable: false), rtl ? words.ScrollTabsRight : words.ScrollTabsLeft, rtl ? "›" : "‹");
            Show(_forward ??= StripButton("›", _ => Step(1), focusable: false), rtl ? words.ScrollTabsLeft : words.ScrollTabsRight, rtl ? "‹" : "›");
        }
        if (list) Show(_list ??= StripButton("▾", fromKeyboard => ShowTabList(fromKeyboard), focusable: true), words.AllTabs);
        if (add) Show(_add ??= StripButton("+", _ => _onNewTab?.Invoke(), focusable: true), words.NewTab);

        Element strip = (Element?)_scroller ?? _strip;
        var children = _bar.Children;
        int count = 1 + (steps ? 2 : 0) + (list ? 1 : 0) + (add ? 1 : 0);
        int at = 0;
        bool same = children.Count == count
            && ReferenceEquals(children[at++], strip)
            && (!steps || (ReferenceEquals(children[at++], _back) && ReferenceEquals(children[at++], _forward)))
            && (!list || ReferenceEquals(children[at++], _list))
            && (!add || ReferenceEquals(children[at], _add));
        if (same) return;

        var parts = new List<Element>(count) { strip };
        if (steps) { parts.Add(_back!); parts.Add(_forward!); }
        if (list) parts.Add(_list!);
        if (add) parts.Add(_add!);
        bool listHadKeyboard = !list && _list is { IsFocused: true };
        _bar.ReplaceChildren([.. parts]);
        // ▾ went with the keyboard on it (the strip stopped overflowing): the open tab takes it.
        if (listHadKeyboard && _selectedIndex < _headers.Count) _headers[_selectedIndex].Focus();
    }

    /// <summary>Gives a button of the bar the theme's colour, its name for readers and, when given, its
    /// glyph.</summary>
    private void Show(BoxElement button, string name, string? shown = null)
    {
        button.AccessibleName = name;
        var glyph = (TextElement)button.Children[0];
        if (shown is not null) glyph.Content = shown;
        glyph.Inherited.TextColor = _theme.Secondary;
        glyph.MarkStyleDirty();
    }

    /// <summary>Scrolls a sideways strip by a tab: forward until the first tab cut off at the end
    /// is wholly in view, back the same at the start.</summary>
    private void Step(int direction)
    {
        if (_scroller is null) return;
        float width = _scroller.Layout.AbsoluteContentBox.Width;
        float offset = _scroller.ScrollOffsetX;
        if (direction > 0)
        {
            foreach (var header in _headers)
            {
                var box = header.Layout.AbsoluteBorderBox;
                float end = _scroller.FromContentStart(box) + box.Width;
                if (end > offset + width + 0.5f) { _scroller.ScrollOffsetX = end - width; return; }
            }
        }
        else
        {
            for (int i = _headers.Count - 1; i >= 0; i--)
            {
                float start = _scroller.FromContentStart(_headers[i].Layout.AbsoluteBorderBox);
                if (start < offset - 0.5f) { _scroller.ScrollOffsetX = start; return; }
            }
        }
    }

    /// <summary>A tab dragged near either end of a scrolling strip scrolls it that way.</summary>
    private void EdgeScroll(Point p)
    {
        if (_scroller is null || !_overflowing) return;
        const float edge = 24f, step = 12f;
        var box = _scroller.WindowBorderBox;
        bool along = Horizontal;
        float q = along ? p.X : p.Y;
        float start = along ? box.X : box.Y;
        float end = along ? box.Right : box.Bottom;
        float by = q < start + edge ? -step : q > end - edge ? step : 0f;
        if (by != 0f) _scroller.ScrollBy(along ? AlongLine(by) : 0f, along ? 0f : by);
    }

    /// <summary>A small button of the bar: a glyph, and an action on a click or, when it takes the
    /// keyboard, on Enter or Space (told which, as true).</summary>
    private BoxElement StripButton(string glyph, Action<bool> act, bool focusable)
    {
        var text = TextBuild.New(glyph).FontSize(13f);
        var button = BoxBuild.New()
            .Width(24).Height(24).CornerRadius(4f)
            .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Cursor(CursorType.Pointer)
            .OnHover(c => c.Background(_theme.SurfaceVariant))
            .Children(text);
        button.Flex.FlexShrink = 0;
        button.Role = AccessibilityRole.Button;
        button.IsFocusable = focusable;
        button.ShowsFocusVisual = focusable;
        button.OnOwn<ClickEvent>(e => { e.StopPropagation = true; act(false); });
        button.OnOwn<KeyDownEvent>(e =>
        {
            if (!ReferenceEquals(e.Target, button) || (e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0) return;
            if (e.Key is not (KeyCode.Enter or KeyCode.NumpadEnter or KeyCode.Space)) return;
            e.StopPropagation = true;
            act(true);
        });
        return button;
    }

    private static bool SameChildren(Element parent, List<TabHeaderElement> children)
    {
        if (parent.Children.Count != children.Count) return false;
        for (int i = 0; i < children.Count; i++)
            if (!ReferenceEquals(parent.Children[i], children[i])) return false;
        return true;
    }

    private void StyleStrip(bool horizontal)
    {
        // The look goes on what sits beside the panel: the bar when there is one, which then
        // never hugs its tabs, since the bar's buttons sit at its far end.
        var part = StripPart;
        var direction = horizontal ? FlexDirection.Row : FlexDirection.Column;
        float gap = horizontal && _style == TabStyle.Enclosed ? 4f : 2f;
        if (_bar is not null)
        {
            ClearLook(_strip);
            _strip.Flex.Direction = direction;
            _strip.Flex.Gap = gap;
            _strip.MarkLayoutDirty();
        }
        part.Flex.Direction = direction;
        part.Flex.Gap = gap;
        ClearLook(part);

        if (_style == TabStyle.Pill)
        {
            part.BackgroundColor = _theme.SurfaceVariant;
            part.CornerRadius = new CornerRadius(8f);
            part.Box.Padding = new Thickness(4f);
            // Pill strips hug their tabs rather than stretching the whole edge.
            if (_bar is null) part.Flex.AlignSelf = AlignSelf.FlexStart;
        }
        else if (_style == TabStyle.Underline)
        {
            // A divider along the content edge of the strip.
            part.BorderColor = _theme.Border;
            part.Box.BorderWidth = DividerBorder();
        }
        part.MarkLayoutDirty();
    }

    private static void ClearLook(BoxElement box)
    {
        box.BackgroundColor = Color.Transparent;
        box.CornerRadius = default;
        box.Box.Padding = default;
        box.Flex.AlignSelf = AlignSelf.Auto;
        box.BorderColor = Color.Transparent;
        box.Box.BorderWidth = default;
    }

    private void StylePanelHost()
    {
        bool enclosed = _style == TabStyle.Enclosed;
        _panelHost.BackgroundColor = enclosed ? _theme.Surface : Color.Transparent;
        _panelHost.BorderColor = enclosed ? _theme.Border : Color.Transparent;
        _panelHost.Box.BorderWidth = enclosed ? new Thickness(1) : default;
        _panelHost.MarkLayoutDirty();
    }

    private void StyleHeader(BoxElement header, bool active)
    {
        // Every property any style sets, back to nothing first, so a style change at run time
        // leaves nothing of the last one behind.
        header.BackgroundColor = Color.Transparent;
        header.CornerRadius = default;
        header.BorderColor = Color.Transparent;
        header.Box.BorderWidth = default;

        switch (_style)
        {
            case TabStyle.Underline:
                // Reserve the indicator's width on every header (transparent when
                // inactive) so activating doesn't grow the box and shift the label.
                header.Box.BorderWidth = ActiveEdge(2f);
                header.BorderColor = active ? _theme.LinkColor : Color.Transparent;
                break;

            case TabStyle.Pill:
                // Background/radius are paint-only, so no layout shift to reserve for.
                if (active)
                {
                    header.BackgroundColor = _theme.Surface;
                    header.CornerRadius = new CornerRadius(6f);
                }
                break;

            case TabStyle.Enclosed:
                // Same reasoning as Underline — reserve the border space always.
                header.CornerRadius = EnclosedCorners();
                header.Box.BorderWidth = EnclosedActiveBorder();
                header.BorderColor = active ? _theme.Border : Color.Transparent;
                if (active)
                    header.BackgroundColor = _theme.Surface;
                break;
        }
        header.MarkLayoutDirty();
    }

    // ──── The panel ────

    /// <summary>Which tab a panel is: its key, or its label and which of the tabs with that
    /// label. <paramref name="Keyed"/> keeps a key and a label that happen to be equal apart.</summary>
    private readonly record struct PanelKey(string Id, bool Keyed, int Nth);

    private PanelKey KeyOf(int index)
    {
        var tab = _tabs[index];
        if (tab.Key is { } key) return new PanelKey(key, true, 0);
        string label = tab.Label;
        int nth = 0;
        for (int i = 0; i < index; i++)
            if (_tabs[i].Key is null && _tabs[i].Label == label) nth++;
        return new PanelKey(label, false, nth);
    }

    /// <summary>Shows the open tab's panel: the one showing if it is that tab's, a kept one,
    /// or a new one from the tab's function.</summary>
    private void ShowPanel()
    {
        if (_tabs.Count == 0)
        {
            SetPanel(null, default);
            return;
        }

        var key = KeyOf(_selectedIndex);
        if (_panel is not null && _panelKey == key) return;

        var tab = _tabs[_selectedIndex];
        using var asking = Making.AskedBy(this);
        if (!tab.KeepAlive || !_aliveContent.TryGetValue(key, out var panel))
        {
            panel = asking.For(tab.Content);
            if (tab.KeepAlive) _aliveContent[key] = panel;
        }
        SetPanel(panel, key);
    }

    /// <summary>A rebuild: the open panel is patched from what the tab's function builds now,
    /// as a child in any build is, when the open tab is still the one it was built for.</summary>
    private void PatchOpenPanel()
    {
        if (_panel is null || _tabs.Count == 0 || KeyOf(_selectedIndex) != _panelKey) return;

        var tab = _tabs[_selectedIndex];
        using var asking = Making.AskedBy(this);
        var incoming = asking.For(tab.Content);
        var next = TreeDiffer.TryPatch(_panel, incoming) ? _panel : incoming;
        if (ReferenceEquals(next, _panel)) return;
        if (tab.KeepAlive) _aliveContent[_panelKey] = next;
        SetPanel(next, _panelKey);
    }

    private void SetPanel(Element? panel, PanelKey key)
    {
        _panelKey = key;
        if (ReferenceEquals(panel, _panel)) return;
        // A panel that leaves with the keyboard in it hands the keyboard to the strip, as an
        // expander's closing body does to its header: its tab closed, most likely by a shortcut.
        if (_panel is not null && FocusManager?.FocusedElement is { } focused && Contains(_panel, focused))
            _keyboardLeft = true;
        _panel = panel;
        if (panel is null) _panelHost.ReplaceChildren();
        else _panelHost.ReplaceChildren(panel);
    }

    private static bool Contains(Element root, Element element)
    {
        for (Element? e = element; e is not null; e = e.Parent)
            if (ReferenceEquals(e, root)) return true;
        return false;
    }

    // ──── Moving tabs: drag and drop ────

    private const string DragKey = "HultUI.TabsElement.Tab";

    /// <summary>What a dragged header carries: where it came from and what may take it.</summary>
    private sealed record TabDrag(TabsElement Source, int Index, string? Key, string? Group);

    private bool Reorderable => _onTabMoved is not null || _dragGroup is not null;

    /// <summary>The menu of a tab that can be dragged: the app's own items, then the moves a drag
    /// makes, through the same handlers (WCAG 2.5.7).</summary>
    private IReadOnlyList<ContextMenuItem> MenuOf(TabHeaderElement header)
    {
        var tab = _tabs[header.Index];
        var words = HultUIStrings.Current;
        var items = new List<ContextMenuItem>();
        if (tab.ContextMenu is { } own) items.AddRange(own());
        int owned = items.Count;
        if (_onTabMoved is not null && _tabs.Count > 1)
        {
            items.Add(Move(!Horizontal ? words.MoveTabUp : IsRightToLeft ? words.MoveTabRight : words.MoveTabLeft, TabHeaderElement.MoveBack, -1));
            items.Add(Move(!Horizontal ? words.MoveTabDown : IsRightToLeft ? words.MoveTabLeft : words.MoveTabRight, TabHeaderElement.MoveOn, 1));
        }
        var drag = new TabDrag(this, header.Index, tab.Key, _dragGroup);
        Element root = this;
        while (root.Parent is { } parent) root = parent;
        OtherStrips(root);
        if (owned > 0 && items.Count > owned) items.Insert(owned, ContextMenuItem.Separator());
        if (items.Count > 0 || tab.ContextMenu is not null) return items;
        // Nowhere to go, and nothing of its own: the menu around the strip, as for a tab that stays put.
        for (var e = header.Parent; e is not null; e = e.Parent)
            if (e.ContextMenuItems is { } around) return around();
        return items;

        ContextMenuItem Move(string label, KeyChord key, int by) => new()
        {
            Label = label,
            Chord = key,
            IsDisabled = header.Index + by < 0 || header.Index + by >= _tabs.Count,
            Action = () =>
            {
                int to = header.Index + by;
                if (header.IsHosted && to >= 0 && to < _tabs.Count) _onTabMoved?.Invoke(header.Index, to);
            },
        };

        // The strips on screen a drag could drop the tab on. Not one in the tab's own panel.
        void OtherStrips(Element e)
        {
            if (e is TabsElement strip && !ReferenceEquals(strip, this) && strip.AcceptsFrom(drag)
                && strip.StripShown && strip.StripPart.WindowBorderBox is { Width: > 0, Height: > 0 })
            {
                string name = strip.AccessibleName is { Length: > 0 } given ? words.MoveTabTo(given)
                    : strip._tabs.Count == 0 ? words.MoveTabToEmpty
                    : words.MoveTabBeside(strip._tabs[strip._selectedIndex].Label);
                items.Add(new ContextMenuItem { Label = name, Action = () => MoveTo(strip, header) });
            }
            if (ReferenceEquals(e, _panelHost) && header.Index == _selectedIndex) return;
            foreach (var child in e.Children) OtherStrips(child);
        }
    }

    /// <summary>Moves a tab to the end of another strip, as a drop there does. The keyboard goes with
    /// it when the tab had it, and a reader hears where the tab is now.</summary>
    private void MoveTo(TabsElement strip, TabHeaderElement header)
    {
        if (!header.IsHosted || !strip.IsHosted || !strip.IsEffectivelyEnabled || _tabs[header.Index].Key is not { } key) return;
        bool keyboard = header.IsFocused;
        strip._onTabDropped?.Invoke(new TabDrop(key, header.Index, strip._tabs.Count));
        // Once the app has rebuilt both.
        strip.OverlayHost?.RequestPostFrameCallback(() =>
        {
            int at = strip._tabs.FindIndex(t => t.Key == key);
            if (at < 0 || strip._headers[at] is not { IsHosted: true } now) return;
            if (keyboard) now.Focus();
            var tab = strip._tabs[at];
            now.Announce(HultUIStrings.Current.TabMoved(tab.AccessibleName ?? tab.Label, at + 1, strip._tabs.Count));
        });
    }

    /// <summary>Over a header the strip hears a drag first; over the rest of the bar (the "+")
    /// the bar does. The over and drop handlers stop the event once they handle it, so neither
    /// acts twice.</summary>
    private void RegisterDropTarget(Element target)
    {
        target.OnOwn<DragOverEvent>(OnDragOver);
        target.OnOwn<DropEvent>(OnDrop);
        target.OnOwn<DragLeaveEvent>(OnDragLeave);
    }

    private void OnDragOver(DragOverEvent e)
    {
        if (!e.DragData.TryGet<TabDrag>(DragKey, out var drag) || drag is null) return;
        bool own = ReferenceEquals(drag.Source, this);
        if (!(own ? _onTabMoved is not null : AcceptsFrom(drag))) return;
        e.Accepted = true;
        e.StopPropagation = true;
        // Scrolled first, so the mark is where the drop that may follow at once will go.
        EdgeScroll(e.Position);
        int gap = GapAt(e.Position);
        ShowGap(own && MoveTarget(drag.Index, gap) == drag.Index ? -1 : gap);
    }

    private void OnDrop(DropEvent e)
    {
        if (!e.DragData.TryGet<TabDrag>(DragKey, out var drag) || drag is null) return;
        int gap = GapAt(e.Position);
        ShowGap(-1);
        if (ReferenceEquals(drag.Source, this) && _onTabMoved is { } move)
        {
            int to = MoveTarget(drag.Index, gap);
            if (to != drag.Index) move(drag.Index, to);
        }
        else if (!ReferenceEquals(drag.Source, this) && AcceptsFrom(drag))
            _onTabDropped!(new TabDrop(drag.Key!, drag.Index, gap));
        else return;
        e.StopPropagation = true;
    }

    // A leave bubbles from whatever the drag left, a header or a label inside the strip too.
    private void OnDragLeave(DragLeaveEvent e)
    {
        if (!StripPart.WindowBorderBox.Contains(e.Position)) ShowGap(-1);
    }

    private bool AcceptsFrom(TabDrag drag) =>
        IsEffectivelyEnabled && _onTabDropped is not null && _dragGroup is not null && drag.Group == _dragGroup && drag.Key is not null;

    /// <summary>Where a tab taken from <paramref name="from"/> ends up when dropped before
    /// <paramref name="gap"/>.</summary>
    private static int MoveTarget(int from, int gap) => gap > from ? gap - 1 : gap;

    /// <summary>The gap a point along the strip is nearest: before the first header whose middle
    /// it has not passed.</summary>
    private int GapAt(Point p)
    {
        bool along = Horizontal;
        if (_scroller is not null)
        {
            // Over ‹ › ▾ or "+", the nearest gap in view, not one behind the buttons.
            var view = _scroller.WindowBorderBox;
            p = along ? p with { X = Math.Clamp(p.X, view.X, view.Right) } : p with { Y = Math.Clamp(p.Y, view.Y, view.Bottom) };
        }
        for (int i = 0; i < _headers.Count; i++)
        {
            var box = _headers[i].WindowBorderBox;
            if (along ? AlongLine(p.X) < AlongLine(box.X + box.Width / 2) : p.Y < box.Y + box.Height / 2) return i;
        }
        return _headers.Count;
    }

    private void ShowGap(int gap)
    {
        if (_strip.DropGap == gap) return;
        _strip.DropGap = gap;
        _strip.MarkPaintDirty();
    }

    /// <summary>The insertion mark shown while a tab is dragged over the strip, for tests: the
    /// gap it is in, or -1.</summary>
    internal int ShownDropGap => _strip.DropGap;

    /// <summary>The tab list: the headers, and the mark where a dragged tab would go.</summary>
    private sealed class TabStripElement : BoxElement
    {
        private readonly TabsElement _owner;

        /// <summary>The gap a dropped tab would go in (before that header; after the last when it
        /// is the number of headers), or -1.</summary>
        public int DropGap = -1;

        public TabStripElement(TabsElement owner) => _owner = owner;

        public override void Render(IRenderContext ctx)
        {
            base.Render(ctx);
            var headers = Children;
            if (DropGap < 0 || headers.Count == 0) return;

            const float width = 2f;
            var box = Layout.AbsoluteBorderBox;
            bool along = _owner.Horizontal;
            float half = (along ? FlexRead.ResolvedColumnGap : FlexRead.ResolvedRowGap) / 2f;
            float at;
            // From the strip's start along it, as from left to right.
            if (DropGap < headers.Count)
            {
                var next = FromStart(box, headers[DropGap].Layout.AbsoluteBorderBox);
                at = (along ? next.X : next.Y) - half;
            }
            else
            {
                var last = FromStart(box, headers[^1].Layout.AbsoluteBorderBox);
                at = (along ? last.Right : last.Bottom) + half;
            }
            float start = along ? box.X : box.Y;
            float end = along ? box.Right : box.Bottom;
            at = Math.Clamp(at - width / 2f, start, Math.Max(start, end - width));
            var mark = along ? new Rect(at, box.Y, width, box.Height) : new Rect(box.X, at, box.Width, width);
            ctx.DrawRect(FromStart(box, mark), _owner._theme.Primary);
        }
    }

    /// <summary>
    /// The scrolling strip's view. Laid out at its real size (its overflow is hidden, not
    /// scrolled), so the tabs shrink first; once they cannot, the strip is wider than the view and
    /// the offset scrolls it. No bars: the wheel, ‹ › and the list reach every tab.
    /// </summary>
    private sealed class StripScroller : ScrollViewElement
    {
        private readonly TabsElement _owner;
        private float _lastViewSize = -1f;

        public StripScroller(TabsElement owner)
        {
            _owner = owner;
            Box.OverflowX = Overflow.Hidden;
            Box.OverflowY = Overflow.Hidden;
            ShowScrollbarX = false;
            ShowScrollbarY = false;
            // The middle button closes tabs here.
            MiddleClickAutoScroll = false;
            Flex.FlexGrow = 1;
            Flex.FlexShrink = 1;
            Box.MinWidth = Dimension.Px(0);
            Box.MinHeight = Dimension.Px(0);
        }

        public void Configure(bool horizontal)
        {
            Flex.Direction = horizontal ? FlexDirection.Row : FlexDirection.Column;
            VerticalWheelScrollsSideways = horizontal;
        }

        internal override void UpdateScrollExtent()
        {
            base.UpdateScrollExtent();
            var view = Layout.AbsoluteContentBox;
            bool along = _owner.Horizontal;
            float size = along ? view.Width : view.Height;

            // A view that changed size (the window, or ‹ › ▾ arriving a frame after the strip
            // began to overflow) may now cover the open tab: bring it back.
            if (size != _lastViewSize)
            {
                _lastViewSize = size;
                _owner._revealPending = true;
            }
            if (_owner._revealPending && _owner._selectedIndex < _owner._headers.Count)
            {
                var box = _owner._headers[_owner._selectedIndex].Layout.AbsoluteBorderBox;
                if (box.Width > 0f)
                {
                    // Layout is unscrolled: positions in the content, against the offset.
                    float start = along ? FromContentStart(box) : box.Y - view.Y;
                    float end = start + (along ? box.Width : box.Height);
                    float current = along ? _scrollOffsetX : _scrollOffsetY;
                    float target = start < current ? start : end > current + size ? end - size : current;
                    if (target != current)
                        SetOffsets(along ? ClampX(target) : _scrollOffsetX, along ? _scrollOffsetY : ClampY(target));
                    _owner._revealPending = false;
                }
            }

            bool over = along ? ContentWidth > view.Width + 0.5f : ContentHeight > view.Height + 0.5f;
            bool turned = over && along && _owner._stepsRtl != IsRightToLeft;
            if ((over != _owner._overflowing || turned) && OverlayHost is { } host)
            {
                _owner._overflowing = over;
                _owner._stepsRtl = IsRightToLeft;
                // The buttons change the view's size at the next layout, which reveals again.
                host.RequestPostFrameCallback(_owner.ArrangeBar);
            }
        }
    }

    // ──── Look ────

    private Color ActiveTextColor() => _style == TabStyle.Underline ? _theme.LinkColor : _theme.TextColor;

    // The active-indicator/border sits on the edge facing the content.
    private Thickness ActiveEdge(float w) => _placement switch
    {
        TabPlacement.Top => new Thickness(0, 0, w, 0),
        TabPlacement.Bottom => new Thickness(w, 0, 0, 0),
        TabPlacement.Left => new Thickness(0, w, 0, 0),
        _ => new Thickness(0, 0, 0, w),
    };

    private Thickness DividerBorder() => ActiveEdge(1f);

    // Enclosed active tab: bordered on every side except the one meeting the content.
    private Thickness EnclosedActiveBorder() => _placement switch
    {
        TabPlacement.Top => new Thickness(1, 1, 0, 1),
        TabPlacement.Bottom => new Thickness(0, 1, 1, 1),
        TabPlacement.Left => new Thickness(1, 0, 1, 1),
        _ => new Thickness(1, 1, 1, 0),
    };

    private CornerRadius EnclosedCorners() => _placement switch
    {
        TabPlacement.Top => new CornerRadius(6, 6, 0, 0),
        TabPlacement.Bottom => new CornerRadius(0, 0, 6, 6),
        TabPlacement.Left => new CornerRadius(6, 0, 0, 6),
        _ => new CornerRadius(0, 6, 6, 0),
    };

    // ──── A tab's header ────

    /// <summary>
    /// One tab in the strip: its label, a badge and a close button when the tab has them. A tab
    /// to assistive technology, selected while open, and the keyboard's way round the strip.
    /// </summary>
    private sealed class TabHeaderElement : BoxElement
    {
        private const KeyModifiers Chord = KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super;
        public static readonly KeyChord MoveBack = new(KeyCode.PageUp, KeyModifiers.Ctrl | KeyModifiers.Shift);
        public static readonly KeyChord MoveOn = new(KeyCode.PageDown, KeyModifiers.Ctrl | KeyModifiers.Shift);

        private readonly TabsElement _owner;
        private readonly TextElement _label = TextElement.New("");
        private BoxElement? _badge;
        private TextElement? _badgeText;
        private BoxElement? _close;
        private TextElement? _closeText;
        private ImageElement? _icon;
        private bool _active;
        /// <summary>A middle press on a closable tab, and where: its release over the header, not
        /// dragged, closes the tab.</summary>
        private bool _middleDown;
        private Point _middleAt;
        private Func<IReadOnlyList<ContextMenuItem>>? _menu;

        /// <summary>Which tab this header is, by position.</summary>
        public int Index { get; private set; }

        public TabHeaderElement(TabsElement owner)
        {
            _owner = owner;
            IsFocusable = true;
            ShowsFocusVisual = true;
            Role = AccessibilityRole.Tab;
            Flex.Direction = FlexDirection.Row;
            Flex.Gap = 7f;
            Flex.AlignItems = AlignItems.Center;
            Box.Padding = new Thickness(7, 14, 7, 14);
            Inherited.Cursor = CursorType.Pointer;

            // Keep the weight constant across active/inactive so the label width never
            // changes — otherwise switching tabs reflows the ones after it. Active is
            // distinguished by colour and the style indicator instead.
            _label.Inherited.FontSize = 13f;
            _label.Inherited.FontWeight = FontWeight.SemiBold;
            AddChild(_label);

            // Static and reading the element handed in: an open tab does not light up.
            AddHoverStyle(static e => ((TabHeaderElement)e).Lit());
            AddTransition(TransitionProperty.Background, 0.12f, Easing.EaseOutCubic);

            OnOwn<ClickEvent>(_ => _owner.Open(Index, focus: false));
            OnOwn<KeyDownEvent>(OnKey);

            // Only the left button makes clicks, so a middle click is a press and a release.
            OnOwn<PointerDownEvent>(e =>
            {
                if (e.Button != PointerEvent.MiddleButton) return;
                _middleDown = _owner.Closable(Index);
                _middleAt = e.Position;
            });
            OnOwn<PointerUpEvent>(e =>
            {
                if (e.Button != PointerEvent.MiddleButton || !_middleDown) return;
                _middleDown = false;
                float dx = e.Position.X - _middleAt.X, dy = e.Position.Y - _middleAt.Y;
                // Within the drag threshold: a middle drag that scrolls a page closes nothing.
                if (dx * dx + dy * dy < 25f)
                {
                    e.StopPropagation = true;
                    _owner.Close(Index);
                }
            });
            OnOwn<PointerLeaveEvent>(_ => _middleDown = false);

            OnOwn<DragStartEvent>(e => e.DragData.Set(DragKey, new TabDrag(_owner, Index, _owner._tabs[Index].Key, _owner._dragGroup)));
            OnOwn<DragEndEvent>(_ => _owner.ShowGap(-1));
        }

        public void Show(int index, TabItem tab, bool active)
        {
            Index = index;
            _active = active;
            var theme = _owner._theme;

            // Only the open tab is in the Tab order; the arrows reach the rest.
            TabIndex = active ? 0 : -1;
            AccessibleSelected = active;
            bool closeShown = tab.OnClose is not null && _owner._closeButtons;
            // Named from its text, label and badge; outright when it shows a close button or an
            // icon, or the "×" or the artwork would join the name.
            AccessibleName = tab.AccessibleName
                ?? (closeShown || tab.Icon is not null ? (tab.Badge is { } count ? $"{tab.Label} {count}" : tab.Label) : null);
            TooltipText = tab.Tooltip;
            ContextMenuItems = _owner.Reorderable ? _menu ??= () => _owner.MenuOf(this) : tab.ContextMenu;
            Draggable = _owner.Reorderable;

            _label.Content = tab.Label;
            _label.Inherited.TextColor = active ? _owner.ActiveTextColor() : theme.Secondary;
            // Null keeps a slant the label inherits; the weight is the header's own semibold.
            _label.Inherited.FontSlant = tab.IsItalic ? FontSlant.Italic : null;
            _label.Inherited.FontWeight = tab.IsBold ? FontWeight.Bold : FontWeight.SemiBold;
            _label.MarkStyleDirty();
            bool oneLine = _owner._labelWidthSet || _owner._overflow == TabStripOverflow.Scroll;
            _label.MaxLines = oneLine ? 1 : null;
            _label.Overflow = oneLine ? TextOverflow.Ellipsis : TextOverflow.Clip;
            _label.Box.MinWidth = oneLine ? Dimension.Px(_owner._labelMin) : Dimension.None;
            _label.Box.MaxWidth = oneLine ? Dimension.Px(_owner._labelMax) : Dimension.None;

            if (tab.Icon is { } icon)
            {
                if (_icon is null)
                {
                    _icon = new ImageElement();
                    _icon.Box.Width = Dimension.Px(14);
                    _icon.Box.Height = Dimension.Px(14);
                    _icon.Flex.FlexShrink = 0;
                }
                _icon.Source = icon(active ? _owner.ActiveTextColor() : theme.Secondary);
            }

            if (tab.Badge is { } badge)
            {
                EnsureBadge();
                _badgeText!.Content = badge;
                _badge!.BackgroundColor = active ? theme.Primary : theme.SurfaceVariant;
                _badgeText.Inherited.TextColor = active ? theme.PrimaryText : theme.Secondary;
                _badgeText.MarkStyleDirty();
            }

            if (closeShown)
            {
                EnsureClose();
                _close!.AccessibleName = HultUIStrings.Current.CloseTab(tab.Label);
                _closeText!.Inherited.TextColor = theme.Secondary;
                _closeText.MarkStyleDirty();
            }

            ArrangeParts(tab.Icon is not null, tab.Badge is not null, closeShown);
            _owner.StyleHeader(this, active);
            // That is the rest look now; a header under the pointer keeps its hover on it.
            RefreshInteractionAfterPatch();
        }

        private void Lit()
        {
            if (!_active) BackgroundColor = _owner._theme.SurfaceVariant;
        }

        private void OnKey(KeyDownEvent e)
        {
            if (!ReferenceEquals(e.Target, this)) return;
            if (_owner._onTabMoved is { } move && (MoveBack.Matches(e) || MoveOn.Matches(e)))
            {
                // Stopped at the ends too, so the key does nothing else there.
                int target = MoveBack.Matches(e) ? Index - 1 : Index + 1;
                if (target >= 0 && target < _owner._tabs.Count) move(Index, target);
                e.StopPropagation = true;
                return;
            }
            if ((e.Modifiers & Chord) != 0) return;

            int last = _owner._tabs.Count - 1;
            bool along = _owner.Horizontal;
            int? to = AlongLine(e.Key) switch
            {
                KeyCode.Right when along => Index >= last ? 0 : Index + 1,
                KeyCode.Down when !along => Index >= last ? 0 : Index + 1,
                KeyCode.Left when along => Index <= 0 ? last : Index - 1,
                KeyCode.Up when !along => Index <= 0 ? last : Index - 1,
                KeyCode.Home => 0,
                KeyCode.End => last,
                KeyCode.Enter or KeyCode.NumpadEnter or KeyCode.Space => Index,
                _ => null,
            };

            if (to is { } index && last >= 0)
            {
                _owner.Open(index, focus: true);
                e.StopPropagation = true;
            }
            else if (e.Key == KeyCode.Delete && _owner.Closable(Index))
            {
                _owner.Close(Index);
                e.StopPropagation = true;
            }
        }

        private void ArrangeParts(bool icon, bool badge, bool close)
        {
            int count = (icon ? 1 : 0) + 1 + (badge ? 1 : 0) + (close ? 1 : 0);
            int at = 0;
            // By position and allocation-free: this runs for every header on every rebuild.
            bool same = Children.Count == count
                && (!icon || ReferenceEquals(Children[at++], _icon))
                && ReferenceEquals(Children[at++], _label)
                && (!badge || ReferenceEquals(Children[at++], _badge))
                && (!close || ReferenceEquals(Children[at], _close));
            if (same) return;

            var parts = new List<Element>(count);
            if (icon) parts.Add(_icon!);
            parts.Add(_label);
            if (badge) parts.Add(_badge!);
            if (close) parts.Add(_close!);
            ReplaceChildren([.. parts]);
        }

        private void EnsureBadge()
        {
            if (_badge is not null) return;
            _badgeText = TextBuild.New("").FontSize(11f).FontWeight(FontWeight.SemiBold);
            _badge = BoxBuild.New()
                .Padding(new Thickness(1, 7, 1, 7)).CornerRadius(999f)
                .Children(_badgeText);
        }

        private void EnsureClose()
        {
            if (_close is not null) return;
            _closeText = TextBuild.New("×").FontSize(13f);
            _close = BoxBuild.New()
                .Width(16).Height(16).CornerRadius(4f)
                .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
                .Cursor(CursorType.Pointer)
                .OnHover(c => c.Background(_owner._theme.SurfaceVariant))
                .Children(_closeText);
            _close.ExtendsHitArea = true;
            _close.OnOwn<ClickEvent>(e => { e.StopPropagation = true; _owner.Close(Index); });
        }
    }
}

public static class Tabs
{
    public static TabsElement New([OriginFile] string? file = null, [OriginLine] int line = 0) => TabsElement.New(file, line);
}
