using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Platform.Accessibility.Windows;

/// <summary>
/// UIAutomation bridge. Built by <c>HultUI.AccessibilityBridgeFactory</c> when
/// running on Windows. Owns a per-window fragment root and a cache of per-node
/// <see cref="UiaFragment"/> logic objects keyed by <see cref="ElementId"/>.
/// </summary>
/// <remarks>
/// <para>
/// Providers are exposed to UIA as hand-built native COM objects (see
/// <see cref="NativeProvider"/>) rather than <c>ComWrappers</c> CCWs, which
/// UIAutomationCore access-violates on released .NET 10.
/// </para>
/// <para>
/// <c>WM_GETOBJECT</c> is a <em>sent</em> message, so it is serviced from a
/// window-procedure subclass installed here — not SDL's message-pump hook,
/// which only runs for queued messages and so never delivered the provider.
/// </para>
/// <para>
/// A diff is read during <see cref="ApplyChanges"/> or <see cref="ApplyPatchedProperties"/> and
/// nothing of it is kept (<see cref="ITreeDiffBorrower"/>): the window lends the bridge one diff
/// for its patches, emptied after each call.
/// </para>
/// <para>
/// A list over <see cref="MaxEagerVirtualItems"/> items has them served on demand
/// (<see cref="IEagerItemsLimit"/>): the window builds no item nodes for it, and an item's provider
/// reads the list when a client asks.
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed unsafe partial class WindowsAccessibilityBridge : IAccessibilityBridge, ITreeDiffBorrower, IEagerItemsLimit, IDisposable
{
    /// <summary>
    /// The most items a list has as item nodes in this bridge's trees; past it they are served on
    /// demand (2,000 for any other bridge, <see cref="AccessibilityTreeBuilder.MaxEagerVirtualItems"/>).
    /// A UI Automation client asks for an item when it reads it, so an item nobody asks for costs
    /// nothing; an item node is built, diffed and told on every change. With 2,000, a list of 1,000
    /// items whose contents changed in place told 1,000 Name changes, and the desktop's listener made
    /// about 13,000 provider calls for them (plan 17 round 16 step 3, real windows on NativeAOT, a ref
    /// move in Junction with History shown: 1,314.7 → 598.8 KB on the UI thread, 1,002 → 3 raises,
    /// 13,186 → 199 calls; Vesper's move between two folders of 1,000 files 504.7 → 293.7 KB).
    /// </summary>
    internal const int MaxEagerVirtualItems = 200;

    int IEagerItemsLimit.MaxEagerVirtualItems => MaxEagerVirtualItems;

    private readonly IntPtr _hwnd;
    private readonly IUiaHostBridge _host;
    private readonly UiaFragmentRoot _fragmentRoot;
    // UIA calls provider methods (Navigate, GetFocus, …) from worker threads
    // while the UI thread mutates this in ApplyChanges — must be concurrent.
    // One lock: the UI thread is the only writer, reads take none, and Count, which
    // every apply reads, takes them all. A default map grows its locks with its table,
    // to 1,024–2,047 of them at a few hundred wrappers (17 µs a Count on a 28-thread desk).
    private readonly ConcurrentDictionary<ElementId, UiaFragment> _wrappers = new(concurrencyLevel: 1, capacity: 31);
    // Held by an apply while it changes the map and moves the wrappers to the new tree, and by a
    // client's thread making an item node's wrapper (TryMakeItemWrapper). Never across a call into UI
    // Automation: the providers an apply lets go are told after (_disconnects).
    private readonly object _applyLock = new();
    // The elements an apply let go of, with their native objects, handed to the disconnect thread once
    // it has let go of the lock (Disconnect). UI thread only.
    private readonly List<(ElementId Id, IntPtr Native)> _disconnects = [];
    // Handed to the disconnect thread and not taken yet, in order: the providers to tell gone, and the raises
    // held behind them (Emit). Its own lock guards it and the fields after it.
    private readonly List<Handed> _handed = [];
    // The elements whose providers a thread is telling UI Automation of now (RunNext).
    private readonly List<ElementId> _telling = [];
    // Whether a thread is raising a held raise now (RunNext).
    private bool _raising;
    // Raises held and not yet raised (handed, or being raised): while there is one, every later raise is held
    // too, so none overtakes it.
    private int _held;
    // Whether the disconnect thread has this bridge to visit (DisconnectThread.Wake), so it is woken once.
    private bool _handedOn;
    // Handed and not yet done, tells and held raises: _handed's count, _telling's and the raise being raised.
    // Written under the lock, read without it.
    private int _untold;
    private IntPtr _hostProviderPtr;
    private AccessibilityNode? _rootNode;
    // ElementId? (nullable ulong) isn't torn-read-safe across threads; store the
    // focused id as a raw long (0 = none) accessed via Volatile.
    private long _focusedIdRaw;
    private bool _disposed;

    // Cached native COM objects — one per element (and one for the root), so
    // repeated Navigate/GetFragmentRoot/etc. reuse a stable object instead of
    // allocating a fresh one per call. The bridge holds one reference to each;
    // clients get AddRef'd tear-offs. Released when the element leaves the tree.
    private readonly object _nativeLock = new();
    private IntPtr _rootNative;
    private readonly ConcurrentDictionary<ElementId, IntPtr> _nativeByElement = new();

    // WndProc subclassing state.
    private IntPtr _originalWndProc;
    private static readonly ConcurrentDictionary<IntPtr, WindowsAccessibilityBridge> _byHwnd = new();

    public WindowsAccessibilityBridge(IntPtr hwnd, IUiaHostBridge host)
    {
        _hwnd = hwnd;
        _host = host;
        _fragmentRoot = new UiaFragmentRoot(this);

        UiaInterop.UiaHostProviderFromHwnd(hwnd, out _hostProviderPtr);

        // Serve WM_GETOBJECT from the real window procedure.
        _byHwnd[hwnd] = this;
        delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr> proc = &WndProc;
        _originalWndProc = UiaInterop.SetWindowLongPtr(hwnd, UiaInterop.GWLP_WNDPROC, (IntPtr)proc);
    }

    /// <summary>
    /// Whether the window builds its tree and raises events: a client listens, and one has asked for
    /// this window's root (<see cref="RootAsked"/>).
    /// </summary>
    /// <remarks>
    /// <c>UiaClientsAreListening</c> alone said yes on every desktop with any UI Automation client, and
    /// this desk always has one that never asks for a window's root: 0 root asks in 16 launches of
    /// Junction and Vesper (plan 17 round 16). For it each window built its tree, kept it up to date
    /// and raised every change, and the client made about 13 provider calls a raised event. A reader
    /// asks for the root of the window it reads (the foreground's, as it comes to the front, or one it
    /// is pointed at), and then the tree is built at once (<see cref="IUiaHostBridge.RootRequested"/>).
    /// </remarks>
    public bool IsActive
    {
        get
        {
            // Not even UI Automation is asked while no window of this process has been asked for its root.
            bool listening = Volatile.Read(ref s_openGates) > 0 && UiaInterop.UiaClientsAreListening();
            // Content that describes itself only while something listens (a terminal's screen
            // notices, a web page's tree, a text's versions) reads AccessibilityClients; the Linux
            // bridge reports there from the bus, and this one from UIA, once a client has asked for
            // the root of one of this process's windows: the same gate, for the whole process, so
            // that work waits for a reader too. Polled every frame, told on change.
            if (listening != _reportedListening)
            {
                _reportedListening = listening;
                AccessibilityClients.Report(listening);
            }
            return listening && _rootAsked;
        }
    }

    private bool _reportedListening;

    /// <summary>How many of this process's windows have their gate open (<see cref="RootAsked"/>): while
    /// any has, and a client listens, <see cref="AccessibilityClients"/> is told a client listens. A
    /// window's goes as its bridge is disposed.</summary>
    private static int s_openGates;

    /// <summary>
    /// The window's gate: whether a UI Automation client has asked for this window's root
    /// (<c>WM_GETOBJECT</c> with <c>UiaRootObjectId</c>). Until one has, the window builds no tree and
    /// the bridge raises nothing, however many clients listen; from the first ask on it is as if there
    /// were no gate. Each window has its own, and it never closes. Set on the UI thread (the window
    /// procedure); read on any.
    /// </summary>
    internal bool RootAsked => _rootAsked;

    private volatile bool _rootAsked;

    // Raise UIA events (structure/property/focus changed) so an assistive tech
    // refreshes live as the tree changes. This used to fast-fail on the
    // ComWrappers path; with native provider objects it works. Opt out with
    // HULTUI_UIA_EVENTS=0 if a specific screen reader misbehaves.
    private static readonly bool RaiseEvents =
        Environment.GetEnvironmentVariable("HULTUI_UIA_EVENTS") != "0";

    internal AccessibilityNode? RootNode => Volatile.Read(ref _rootNode);

    /// <summary>For tests: told of each UIA event as the bridge raises it.</summary>
    internal Action<UiaRaised>? Raised;

    /// <summary>Every wrapper the bridge keeps, for tests of its upkeep.</summary>
    internal IEnumerable<UiaFragment> Wrappers => _wrappers.Values;

    /// <summary>How many elements have a native object the bridge keeps (one a client was given, or an
    /// event raised on), for tests of its upkeep.</summary>
    internal int NativeObjects => _nativeByElement.Count;

    internal ElementId? FocusedNodeId
    {
        get
        {
            long raw = Volatile.Read(ref _focusedIdRaw);
            return raw == 0 ? null : new ElementId((ulong)raw);
        }
    }

    // ── Native-object factory (all return AddRef'd pointers UIA will Release).
    //    Each call names the interface the COM method returns, so the caller
    //    gets the matching tear-off (see NativeProvider.As). ──

    // Looked up and AddRef'd under _nativeLock, the lock Drop and Dispose take to remove and
    // release the bridge's reference: done outside it, a UIA thread could read the pointer, the UI
    // thread release the last reference and free the object, and the AddRef write freed memory.

    /// <summary>The root as tear-off <paramref name="which"/>, AddRef'd; Zero once disposed.</summary>
    private IntPtr RootRef(NativeProvider.As which)
    {
        lock (_nativeLock)
        {
            if (_disposed) return IntPtr.Zero;
            if (_rootNative == IntPtr.Zero)
                _rootNative = NativeProvider.Create(_fragmentRoot); // refcount 1 = bridge's ref
            return NativeProvider.Tearoff(_rootNative, which);
        }
    }

    /// <summary>An element's cached native object as tear-off <paramref name="which"/>, AddRef'd,
    /// or Zero if it has no wrapper.</summary>
    private IntPtr ElementRef(ElementId id, NativeProvider.As which)
    {
        if (!TryWrapper(id, out var wrapper)) return IntPtr.Zero;
        // An element back in the tree whose last provider is not told gone yet (the disconnect thread a
        // frame behind): that one is told first, so UI Automation never hears of the old one after it has
        // the new one, which has the same runtime id.
        if (Volatile.Read(ref _untold) != 0 && !_nativeByElement.ContainsKey(id)) TellFirst(id);
        lock (_nativeLock)
        {
            if (!_nativeByElement.TryGetValue(id, out var p))
            {
                // Again under the lock: an element dropped meanwhile (Drop) gets no object that
                // nothing would ever detach.
                if (!_wrappers.ContainsKey(id)) return IntPtr.Zero;
                p = NativeProvider.Create(wrapper); // refcount 1 = bridge's ref
                _nativeByElement[id] = p;
            }
            return NativeProvider.Tearoff(p, which);
        }
    }

    /// <summary>The root as IRawElementProviderSimple* (WM_GETOBJECT, events).</summary>
    internal IntPtr NativeRootSimple() => RootRef(NativeProvider.As.Simple);

    /// <summary>The root as IRawElementProviderFragment* (a fragment's parent).</summary>
    internal IntPtr NativeRootFragment() => RootRef(NativeProvider.As.Fragment);

    /// <summary>The root as IRawElementProviderFragmentRoot* (GetFragmentRoot).</summary>
    internal IntPtr NativeRootFragmentRoot() => RootRef(NativeProvider.As.FragmentRoot);

    /// <summary>A cached fragment as IRawElementProviderFragment* (Navigate, hit-test, focus), or null.</summary>
    internal IntPtr NativeFragment(ElementId? id)
        => id is null ? IntPtr.Zero : ElementRef(id.Value, NativeProvider.As.Fragment);

    /// <summary>A cached fragment as IRawElementProviderSimple* (events, selection container), or null.</summary>
    internal IntPtr NativeFragmentSimple(ElementId? id)
        => id is null ? IntPtr.Zero : ElementRef(id.Value, NativeProvider.As.Simple);

    /// <summary>The HWND host provider, AddRef'd (chains our tree to the window's non-client tree).</summary>
    internal IntPtr HostProviderRef()
    {
        if (_hostProviderPtr == IntPtr.Zero) return IntPtr.Zero;
        Marshal.AddRef(_hostProviderPtr);
        return _hostProviderPtr;
    }

    // ── On-demand items for large virtualized lists (IsVirtualItemContainer) ──

    /// <summary>
    /// A freshly built IRawElementProviderFragment* for a virtualized list item.
    /// Not cached: there may be millions, and UIA tracks identity by the item's
    /// stable runtime id, so a new object per navigation result is fine. The
    /// returned pointer carries the single reference UIA will release.
    /// </summary>
    /// <remarks>For a client (a navigation, its focus, a hit test): the item node's provider that had
    /// the item's runtime id before the list was served on demand is told gone first (<see cref="TellFirst(ElementId, int)"/>).</remarks>
    internal IntPtr NativeVirtualItem(ElementId listId, int index)
    {
        TellFirst(listId, index);
        return VirtualItem(listId, index, NativeProvider.As.Fragment);
    }

    /// <summary>
    /// A freshly built IRawElementProviderSimple* for a virtualized list item —
    /// the Simple-tear-off sibling of <see cref="NativeVirtualItem"/>, used where
    /// UIA wants an item as a plain provider (selection container membership,
    /// ItemContainer results). The returned pointer carries one reference.
    /// </summary>
    internal IntPtr NativeVirtualItemSimple(ElementId listId, int index)
    {
        TellFirst(listId, index);
        return VirtualItem(listId, index, NativeProvider.As.Simple);
    }

    /// <summary>A virtualized list item's provider as tear-off <paramref name="which"/>, carrying one reference;
    /// tells nothing first. For a raise, which is held behind the tell instead (<see cref="Emit"/>).</summary>
    private IntPtr VirtualItem(ElementId listId, int index, NativeProvider.As which)
    {
        IntPtr primary = NativeProvider.Create(new UiaVirtualItem(this, listId, index));
        if (primary == IntPtr.Zero) return IntPtr.Zero;
        IntPtr tearoff = NativeProvider.Tearoff(primary, which);
        Marshal.Release(primary); // hand the caller the tear-off's single reference
        return tearoff;
    }

    /// <summary>
    /// The IRawElementProviderSimple* (AddRef'd) for item <paramref name="index"/>
    /// of a list — the same provider UIA navigation would yield, so its runtime id
    /// matches. A lazy list returns an on-demand virtual item; an eager list
    /// returns its real child node (returning a virtual item there would mint a
    /// different runtime id and break UIA identity). Null when out of range.
    /// </summary>
    internal IntPtr ItemSimpleProvider(ElementId listId, int index)
    {
        if (index < 0 || !_wrappers.TryGetValue(listId, out var w)) return IntPtr.Zero;
        var node = w.Node; // immutable per-frame snapshot
        if (node.IsVirtualItemContainer)
            return index < GetVirtualItemCount(listId) ? NativeVirtualItemSimple(listId, index) : IntPtr.Zero;
        return index < node.Children.Count ? NativeFragmentSimple(node.Children[index].ElementId) : IntPtr.Zero;
    }

    // ── Reads (plan 17, round 4) ──
    //
    // Every read a client makes answers from the element's node in the current tree, which never
    // changes once applied: what the tree was built with, which is what the events told. They went
    // to the host (IUiaHostBridge), which found the element with a walk of the live element tree on
    // the client's thread, unsynchronized with the UI thread that changes it: on a 1,533-element
    // page a checkbox's toggle visited 1,532 elements, a text input's value 1,530, a slider's range
    // 1,531, a gone element's id all of them; and the RangeValue pattern read the live slider while
    // its property read the node, so the two disagreed until the range's coalesced refresh (up to
    // 250 ms). The host's read members stay, unused. What a list serves on demand (its items over
    // MaxEagerVirtualItems) is read from the list itself, reached through its node
    // (AccessibilityNode.ItemSource), not found.

    /// <summary>The element's node in the current tree, or null when it has none.</summary>
    private AccessibilityNode? NodeOf(ElementId id) => TryWrapper(id, out var w) ? w.Node : null;

    /// <summary>
    /// The wrapper of the node <paramref name="id"/> names in the current tree. A list's item node
    /// gets one when something first asks for it — a client's navigation to it, a hit test, an event
    /// it raises — not when the tree adds it: a diff that brought a list of item nodes made a wrapper
    /// for every item (135 B each with its entry in the map), which nothing asked for unless a client
    /// walked the list. Each key of Junction's commit file walk made 633 and let 633 go, 85.5 KB.
    /// A wrapper made late takes its node as it is then, which is what one made with the tree would
    /// hold by then (every change it was told came from the node it took), and is kept and moved
    /// with the tree from then on, as any other.
    /// </summary>
    private bool TryWrapper(ElementId id, [NotNullWhen(true)] out UiaFragment? wrapper)
    {
        if (_wrappers.TryGetValue(id, out wrapper)) return true;
        if (!VirtualItemId.IsItem(id)) return false;
        return TryMakeItemWrapper(id, out wrapper);
    }

    /// <summary>
    /// Makes the wrapper of an item node a list's node holds now, at the item's index: under the
    /// lock the apply takes while it changes the map and moves the wrappers (<see cref="ApplyChanges"/>),
    /// so a wrapper made on a client's thread is made from the tree before an apply or after it, and
    /// one made before it is moved to the new tree or let go with it as any other.
    /// </summary>
    private bool TryMakeItemWrapper(ElementId id, [NotNullWhen(true)] out UiaFragment? wrapper)
    {
        wrapper = null;
        if (!VirtualItemId.TryDecode(id, out var listId, out int index) || listId == default) return false;
        lock (_applyLock)
        {
            if (_disposed) return false;
            if (_wrappers.TryGetValue(id, out wrapper)) return true;
            if (!_wrappers.TryGetValue(listId, out var list) || list.Node is not { IsVirtualItemContainer: false } listNode)
                return false;
            var items = listNode.Children;
            if ((uint)index >= (uint)items.Count || items[index] is not { } node || node.ElementId != id) return false;
            // Generation 0: no apply's. The next apply moves it to its node there, or lets it go.
            wrapper = new UiaFragment(this, node);
            _wrappers[id] = wrapper;
            return true;
        }
    }

    /// <summary>The list a list's node stands for, read for what it serves on demand.</summary>
    private IAccessibleItemSource? ItemsOf(ElementId listId) => NodeOf(listId)?.ItemSource;

    /// <summary>All selected item indices of a list, ascending, for container Selection: an eager
    /// list's from its item nodes (each carries its selected state, marked on the applied tree when
    /// the selection moves), an on-demand list's from its node, which carries them the same way
    /// (<see cref="AccessibilityNode.Served"/>): what the selection's events told.</summary>
    internal IReadOnlyList<int> GetSelectedIndices(ElementId listId)
    {
        if (NodeOf(listId) is not { } node) return [];
        if (node.IsVirtualItemContainer) return node.Served.SelectedArray;
        List<int>? selected = null;
        var items = node.Children;
        for (int i = 0; i < items.Count; i++)
            if (items[i].IsSelected == true) (selected ??= []).Add(i);
        return selected ?? (IReadOnlyList<int>)[];
    }

    /// <summary>Whether a list allows multi-selection, for container Selection.</summary>
    internal bool GetCanSelectMultiple(ElementId listId)
    {
        try { return ItemsOf(listId)?.CanSelectMultiple == true; }
        catch { return false; }
    }

    /// <summary>
    /// Resolves an item provider's element id to its owning list and index — for
    /// both virtualized items (encoded ids) and eager list-item nodes (real nodes
    /// whose parent is a List). Returns false for anything that isn't a list item
    /// (e.g. a radio button, which shares the SelectionItem provider).
    /// </summary>
    private bool TryResolveItem(ElementId itemId, out ElementId listId, out int index)
    {
        // A virtual item of a list that has unmounted since decodes to no list: it is gone.
        if (VirtualItemId.TryDecode(itemId, out listId, out index))
            return listId != default;
        if (_wrappers.TryGetValue(itemId, out var w) && w.Node.Parent is { } parent
            && parent.Role is AccessibilityRole.List or AccessibilityRole.Table)
        {
            var kids = parent.Children;
            for (int i = 0; i < kids.Count; i++)
                if (kids[i].ElementId == itemId) { listId = parent.ElementId; index = i; return true; }
        }
        listId = default;
        index = -1;
        return false;
    }

    /// <summary>SelectionItem.Select on a list item — sole selection. False if not a list item.</summary>
    internal bool TrySelectItemOnly(ElementId itemId)
    {
        if (!TryResolveItem(itemId, out var listId, out var index)) return false;
        _host.SelectItemOnly(listId, index);
        return true;
    }

    /// <summary>SelectionItem.AddToSelection/RemoveFromSelection on a list item. False if not one.</summary>
    internal bool TrySetItemSelected(ElementId itemId, bool selected)
    {
        if (!TryResolveItem(itemId, out var listId, out var index)) return false;
        _host.SetItemSelected(listId, index, selected);
        return true;
    }

    /// <summary>Whether a list item is selected; false (not handled) if it isn't a list item. An
    /// item with a node answers from it, as its IsSelected property does; one served on demand
    /// from its list's node, which carries the selection its events told.</summary>
    internal bool TryGetItemSelected(ElementId itemId, out bool selected)
    {
        if (!TryResolveItem(itemId, out var listId, out var index))
        {
            selected = false;
            return false;
        }
        if (TryWrapper(itemId, out var item))
            selected = item.Selected == true;
        else if (NodeOf(listId) is { IsVirtualItemContainer: true } list)
            selected = list.Served.IsSelected(index);
        else
        {
            try { selected = ItemsOf(listId)?.IsItemSelected(index) == true; }
            catch { selected = false; }
        }
        return true;
    }

    /// <summary>Whether item <paramref name="index"/> of a list served on demand is selected, as its
    /// list's node carries it (what <see cref="UiaVirtualItem"/> answers for SelectionItem.IsSelected).</summary>
    internal bool GetServedItemSelected(ElementId listId, int index) => NodeOf(listId)?.Served.IsSelected(index) == true;

    /// <summary>The control type of an item a list serves on demand, as its node would have it: a
    /// menu's are menu items (<see cref="AccessibilityTreeBuilder.ItemRoleOf"/>).</summary>
    internal int ServedItemControlType(ElementId listId) =>
        UiaFragment.MapControlType(AccessibilityTreeBuilder.ItemRoleOf(NodeOf(listId)?.Role ?? AccessibilityRole.List));

    /// <summary>The language an element or one above it was given (<see cref="AccessibilityNode.Language"/>).</summary>
    internal string? LanguageOf(ElementId id) => NodeOf(id)?.Language;

    /// <summary>Whether the items a list serves on demand are a menu's entries, which offer no
    /// SelectionItem (<see cref="UiaFragment.OffersSelection"/>).</summary>
    internal bool ServesMenuItems(ElementId listId) => NodeOf(listId)?.Role == AccessibilityRole.Menu;

    /// <summary>
    /// The wrapper of item <paramref name="index"/>'s node, when its list has item nodes now: a
    /// provider of an item served on demand that a client still holds after the list shrank to 2,000
    /// items or fewer answers from the item's node, whose runtime id is the same. Null otherwise.
    /// </summary>
    internal UiaFragment? EagerItem(ElementId listId, int index)
    {
        if (NodeOf(listId) is not { IsVirtualItemContainer: false } list) return null;
        var items = list.Children;
        if ((uint)index >= (uint)items.Count) return null;
        return TryWrapper(items[index].ElementId, out var item) ? item : null;
    }

    /// <summary>Whether item <paramref name="index"/> of a list is gone: the list has no node any
    /// more, or has fewer items, as its node carries them. A provider of it that a client still holds
    /// answers UIA_E_ELEMENTNOTAVAILABLE, as UI Automation expects of an element that is gone.</summary>
    internal bool ServedItemGone(ElementId listId, int index) =>
        listId == default || NodeOf(listId) is not { } list
        || (uint)index >= (uint)(list.IsVirtualItemContainer ? list.Served.Count : list.Children.Count);

    /// <summary>The selection container (as Simple) of a list item — its list — or of a tab or a
    /// menu's entry — the strip or the menu that holds it; null for anything else.</summary>
    internal IntPtr ItemSelectionContainer(ElementId itemId)
    {
        if (TryResolveItem(itemId, out var listId, out _)) return NativeFragmentSimple(listId);
        return TryWrapper(itemId, out var w) && w.Node.Parent is { Role: AccessibilityRole.TabList or AccessibilityRole.Menu } strip
            ? NativeFragmentSimple(strip.ElementId)
            : IntPtr.Zero;
    }

    /// <summary>The snapshot selected state of a node that is not a list item — a radio
    /// button, a tab — or null for one that has none.</summary>
    internal bool? GetSelected(ElementId id) => TryWrapper(id, out var w) ? w.Selected : null;

    /// <summary>
    /// Resolves an <c>ItemContainer.FindItemByProperty</c> <c>pStartAfter</c>
    /// provider back to its item index within <paramref name="listId"/>, or -1
    /// (search from the start) for null or an unrecognized provider.
    /// </summary>
    internal int DecodeItemIndex(ElementId listId, IntPtr startAfter)
    {
        switch (NativeProvider.LogicOf(startAfter))
        {
            case UiaVirtualItem vi when vi.ListId == listId:
                return vi.Index;
            case UiaFragment f:
                if (_wrappers.TryGetValue(listId, out var w))
                {
                    var kids = w.Node.Children;
                    for (int i = 0; i < kids.Count; i++)
                        if (kids[i].ElementId == f.ElementId) return i;
                }
                return -1;
            default:
                return -1;
        }
    }

    /// <summary>
    /// Finds the first item after <paramref name="startIndex"/> matching a UIA
    /// property (Name / IsSelected, or 0 for any) and returns its provider
    /// (AddRef'd Simple), or null. The lookup itself runs in the item source (via
    /// the host), so a source with an index can skip the linear scan — either way
    /// only the matched item is realized as a provider, never the whole list.
    /// </summary>
    internal IntPtr FindItemByProperty(ElementId listId, int startIndex, int propertyId, string? value)
    {
        AccessibleItemQuery query;
        switch (propertyId)
        {
            case 0:
                query = new AccessibleItemQuery(AccessibleItemProperty.Any);
                break;
            case UiaInterop.UIA_NamePropertyId:
                if (value is null) return IntPtr.Zero;
                query = new AccessibleItemQuery(AccessibleItemProperty.Name, value);
                break;
            case UiaInterop.UIA_SelectionItemIsSelectedPropertyId:
                query = new AccessibleItemQuery(AccessibleItemProperty.Selected);
                break;
            default:
                return IntPtr.Zero; // unsupported property — no match
        }
        int idx = FindItemIndex(listId, startIndex, query);
        return idx >= 0 ? ItemSimpleProvider(listId, idx) : IntPtr.Zero;
    }

    /// <summary>The first item after <paramref name="startAfter"/> that matches: an eager list's
    /// among its item nodes, an on-demand list's by the list (which may keep an index), or, for the
    /// selected one, among the selection its node carries.</summary>
    private int FindItemIndex(ElementId listId, int startAfter, AccessibleItemQuery query)
    {
        if (NodeOf(listId) is not { } node) return -1;
        if (node.IsVirtualItemContainer)
        {
            if (query.Property == AccessibleItemProperty.Selected)
            {
                var selected = node.Served.Selected;
                int at = selected.BinarySearch(startAfter + 1);
                if (at < 0) at = ~at;
                return at < selected.Length ? selected[at] : -1;
            }
            try { return node.ItemSource?.FindItem(startAfter, query) ?? -1; }
            catch { return -1; }
        }
        var items = node.Children;
        for (int i = Math.Max(startAfter + 1, 0); i < items.Count; i++)
        {
            bool match = query.Property switch
            {
                AccessibleItemProperty.Any => true,
                AccessibleItemProperty.Name => query.Name is not null && items[i].Name == query.Name,
                AccessibleItemProperty.Selected => items[i].IsSelected == true,
                _ => false,
            };
            if (match) return i;
        }
        return -1;
    }

    /// <summary>How many items a list serves on demand, as its node carries them: what its items'
    /// events told (<see cref="AccessibilityProperties.ItemCount"/>).</summary>
    internal int GetVirtualItemCount(ElementId listId) =>
        NodeOf(listId) is { IsVirtualItemContainer: true } node ? node.Served.Count : 0;

    internal string? GetVirtualItemLabel(ElementId listId, int index)
    {
        try { return ItemsOf(listId)?.GetItemLabel(index); }
        catch { return null; }
    }

    /// <summary>Whether an on-demand item can be used: its list can, and answers so for it now
    /// (<see cref="IAccessibleItemSource.ItemIsEnabled"/>), read as its label is: what an item node
    /// carries for UIA's IsEnabled.</summary>
    internal bool GetVirtualItemEnabled(ElementId listId, int index)
    {
        if (NodeOf(listId) is not { } list) return true;
        try { return list.IsEnabled && (list.ItemSource?.ItemIsEnabled(index) ?? true); }
        catch { return true; }
    }

    /// <summary>Whether an on-demand item sits outside its list's viewport, at the scroll the tree
    /// carries.</summary>
    internal bool GetVirtualItemOffscreen(ElementId listId, int index) =>
        NodeOf(listId) is not { } node || !node.TryGetServedItemBox(index, out _, out bool offscreen) || offscreen;

    /// <summary>
    /// An on-demand item's box in layout units: in its list's viewport at its index, moved by the
    /// list's scroll, as the builder places an eager list's item nodes
    /// (<see cref="AccessibilityNode.TryGetServedItemBox"/>). The viewport, the scroll and the items'
    /// number are the list node's, as the tree carries them; the items' heights the list's.
    /// </summary>
    private bool TryGetItemLayout(ElementId listId, int index, out Rect layout)
    {
        layout = default;
        return NodeOf(listId) is { } node && node.TryGetServedItemBox(index, out layout, out _);
    }

    /// <summary>Scroll pattern state of a scroll view, from its node.</summary>
    internal bool TryGetScrollInfo(ElementId id, out ScrollInfo info) => TryGetScrollInfo(NodeOf(id), out info);

    /// <summary>What the host worked out from the live scroll view, from its node: the percents
    /// (0..100, or -1 when it cannot scroll that way), the view sizes and whether it scrolls.</summary>
    private static bool TryGetScrollInfo(AccessibilityNode? node, out ScrollInfo info)
    {
        info = default;
        if (node?.ScrollExtent is not { } extent) return false;
        var offset = node.ScrollOffset;
        var (vp, content) = (extent.Viewport, extent.Content);
        double maxY = Math.Max(0, content.Height - vp.Height);
        double maxX = Math.Max(0, content.Width - vp.Width);
        double vPercent = maxY > 0 ? offset.Y / maxY * 100 : NoScroll;
        // From where the content starts, on either side, as WPF's provider says it.
        double hPercent = maxX > 0 ? Math.Abs(offset.X) / maxX * 100 : NoScroll;
        double vView = content.Height > 0 ? Math.Min(100, vp.Height / content.Height * 100) : 100;
        double hView = content.Width > 0 ? Math.Min(100, vp.Width / content.Width * 100) : 100;
        info = new ScrollInfo(hPercent, vPercent, hView, vView, maxX > 0, maxY > 0);
        return true;
    }

    private const double NoScroll = -1.0;

    internal void SetScrollPercent(ElementId id, double h, double v) => _host.SetScrollPercent(id, h, v);
    internal void ScrollByAmount(ElementId id, int h, int v) => _host.ScrollByAmount(id, h, v);

    /// <summary>RangeValue pattern state, from the node, as its RangeValue properties read it.</summary>
    internal bool TryGetRangeValue(ElementId id, out RangeValueInfo info)
    {
        if (NodeOf(id)?.Range is { } r)
        {
            info = new RangeValueInfo(r.Value, r.Minimum, r.Maximum, r.SmallChange, r.LargeChange, r.IsReadOnly);
            return true;
        }
        info = default;
        return false;
    }

    internal void SetRangeValue(ElementId id, double value) => _host.SetRangeValue(id, value);

    /// <summary>Snapshot expand state of a node (null = not expandable), for ExpandCollapse.</summary>
    internal bool? GetExpanded(ElementId id) => TryWrapper(id, out var w) ? w.Expanded : null;

    internal bool TryGetVirtualItemScreenRect(ElementId listId, int index, out Rect screen)
    {
        if (TryGetItemLayout(listId, index, out var layout))
        {
            screen = ToScreen(layout);
            return true;
        }
        screen = default;
        return false;
    }

    /// <summary>The item index under a point (in layout space) of a virtual list, or -1.</summary>
    internal int VirtualItemIndexAt(ElementId listId, Point local)
    {
        if (!TryGetItemLayout(listId, 0, out var first) || first.Height <= 0) return -1;
        if (local.X < first.X || local.X > first.X + first.Width) return -1;
        int count = GetVirtualItemCount(listId);
        int i = (int)Math.Floor((local.Y - first.Y) / first.Height);
        return i >= 0 && i < count ? i : -1;
    }

    // ── Accessibility tree upkeep ──

    public void ApplyChanges(TreeDiff diff, AccessibilityNode root)
    {
        // Always track the current full tree — ElementProviderFromPoint hit-tests
        // against it, and it must reflect deep changes even when the root node's
        // own properties didn't change.
        bool adoptedFocus = false;
        // A tree from nothing (a client attached again; the window dropped its tree meanwhile): the
        // focus is the one it marks, as the client finds it, not the one this bridge last held.
        if (diff.Added.Count > 0 && diff.Added[0].Parent is null && diff.Removed.Count == 0)
        {
            Volatile.Write(ref _focusedIdRaw, 0L);
            Volatile.Write(ref _targetIdRaw, 0L);
        }
        lock (_applyLock)
        {
            Volatile.Write(ref _rootNode, root);
            int generation = ++_generation;

            // 1) Materialise/refresh wrappers for added nodes (no parent refresh yet). A list's
            //    item node gets none until something asks for it (TryWrapper).
            foreach (var added in diff.Added)
            {
                // The focus the tree marks, when this bridge holds none: a tree from nothing (a client
                // that attached), or the element the focus moved onto as it had no node, which the
                // window tells next. Taken as it is, as the client takes the tree: no event.
                if (added.Node.IsFocused && Volatile.Read(ref _focusedIdRaw) == 0)
                {
                    long focused = unchecked((long)added.Node.ElementId.Value);
                    Volatile.Write(ref _focusedIdRaw, focused);
                    Volatile.Write(ref _targetIdRaw, focused);
                    adoptedFocus = true;
                }
                // Keep the wrapper stable per ElementId so the cached native object
                // (which wraps it) stays valid; only create one the first time.
                var id = added.Node.ElementId;
                if (_wrappers.TryGetValue(id, out var existing))
                    existing.UpdateFrom(added.Node);
                else if (VirtualItemId.IsItem(id))
                    continue;
                else
                    _wrappers[id] = existing = new UiaFragment(this, added.Node);
                existing.Generation = generation;
            }

            // 2) Drop wrappers (and cached native objects) for removed nodes — except an element
            //    this same diff added again: it moved to another parent (a box that gained a name
            //    takes its children), and step 1 already pointed its wrapper at its new place.
            //    Dropping it left the element with no wrapper, so navigation to it found nothing.
            foreach (var removed in diff.Removed)
            {
                var id = removed.Node.ElementId;
                if (_wrappers.TryGetValue(id, out var wrapper) && wrapper.Generation == generation)
                    continue;
                Unlink(id);
            }

            // 3) Apply property changes to surviving wrappers.
            foreach (var change in diff.PropertyChanged)
                if (_wrappers.TryGetValue(change.Node.ElementId, out var wrapper))
                    wrapper.UpdateFrom(change.Node);

            // 4) Point every other wrapper at its node in this tree too. The diff names
            //    only what changed, but every rebuild is a new tree, and a node reaches
            //    its whole tree through Parent and Children: a wrapper left on an old
            //    node kept that tree alive (one tree per diff, ~170 KB at 1,001 nodes)
            //    and navigated its siblings in it. One lookup per node and nothing
            //    allocated; each swap is one reference write, so a UIA thread reading a
            //    wrapper meanwhile walks its old tree or its new one, either consistent.
            if (Rebase(root, generation) != _wrappers.Count)
                DropStale(generation);
        }
        // The providers let go are handed to the disconnect thread once the lock is free.
        Disconnect();

        // 5) Now that every wrapper exists (adds) or is gone (removes) and points
        //    into the new tree, refresh each affected parent's snapshot and raise
        //    the matching UIA events — once per topmost changed parent.
        //    A parent that is itself part of the diff needs neither: its wrapper
        //    was already created from (or dropped with) the current snapshot,
        //    and UIA structure events are re-query hints on a parent, so the
        //    topmost boundary's single event covers the whole subtree. Without
        //    this, a bulk insert of N rows raised N identical events on the
        //    container plus one per grandchild — ~70k cross-process calls for a
        //    10k-row create, which profiled as half the operation.
        foreach (var parentId in diff.CoalescedAddedParents())
        {
            RefreshParent(parentId);
            RaiseStructureChanged(parentId, UiaInterop.StructureChangeType_ChildrenBulkAdded);
        }
        foreach (var parentId in diff.CoalescedRemovedParents())
        {
            RefreshParent(parentId);
            RaiseStructureChanged(parentId, UiaInterop.StructureChangeType_ChildrenBulkRemoved);
        }
        foreach (var reorderedParent in diff.Reordered)
        {
            RefreshParent(reorderedParent.ElementId);
            RaiseStructureChanged(reorderedParent.ElementId, UiaInterop.StructureChangeType_ChildrenReordered);
        }
        RaisePropertyChanges(diff.PropertyChanged);
        // A focus taken from the tree is the client's as it finds it: no event. Any other move of the
        // reader's focus is read once the frame's changes are all told (NotifyChangesApplied).
        if (adoptedFocus) Volatile.Write(ref _targetIdRaw, ResolveFocusTarget());
    }

    /// <summary>
    /// Properties the window marked on the applied tree in place — a list's selection move: the
    /// item that had the selection and the one that has it; a keystroke, or a caret or selection move,
    /// in text made on request (a rich text editor's, a text area's); a leaf's change of its own name, description, value,
    /// range, toggle or expanded state, whose node the window made again and put in place of the
    /// old one. Their wrappers take the change's node and its state and raise what a diff would have
    /// (SelectionItem.IsSelected property events, Text_TextChanged, Text_TextSelectionChanged, Name, HelpText,
    /// ValueValue, RangeValue, ToggleState, ExpandCollapseState), with no walk of the tree. Anything
    /// but property changes is applied as a diff.
    /// </summary>
    public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root)
    {
        if (patch.Added.Count > 0 || patch.Removed.Count > 0 || patch.Reordered.Count > 0)
        {
            ApplyChanges(patch, root);
            return;
        }
        foreach (var change in patch.PropertyChanged)
            if (_wrappers.TryGetValue(change.Node.ElementId, out var wrapper))
                wrapper.UpdateFrom(change.Node);
        RaisePropertyChanges(patch.PropertyChanged);
    }

    /// <summary>Raises the UIA events of property changes whose wrappers are up to date.</summary>
    private void RaisePropertyChanges(List<PropertyChange> changes)
    {
        if (changes.Count == 0) return;
        // The node a reader has the focus on, when this frame takes the focus off it: what else changed
        // of it is not told. A folder entered in Vesper relabels the list's items in place (an item's id
        // is its place), and NVDA read the item at the cursor's old place by its new name ("inbox
        // folder") before the move to the new cursor ("Parent folder"). A field checked as it is left had
        // its error read so too, with no word of which field, and then again as the field announced it.
        // Its words only, the name and the HelpText: a state (selected, valid) is told, as it is of any
        // item the move leaves.
        long told = Volatile.Read(ref _targetIdRaw);
        long leaving = told != 0 && ResolveFocusTarget() != told ? told : 0;
        foreach (var change in changes)
        {
            long raw = unchecked((long)change.Node.ElementId.Value);
            bool left = leaving != 0 && raw == leaving;
            if (left && change.PropertyName is AccessibilityProperties.Name or AccessibilityProperties.Description) continue;
            if (change.PropertyName == AccessibilityProperties.Name)
            {
                // The reader's focus is told whatever it holds: it may have been given the item served on
                // demand with the same runtime id, before the list had item nodes.
                if (raw != told && NeverGiven(change.Node.ElementId)) continue;
            }
            // An item node's wrapper is made here when it has none yet, from its node in the tree.
            if (!TryWrapper(change.Node.ElementId, out var wrapper)) continue;
            if (change.PropertyName == AccessibilityProperties.ScrollPosition)
                RaiseScrolled(wrapper, change.Previous, change.Node);
            else if (change.PropertyName == AccessibilityProperties.RangeValue)
                RaiseRange(wrapper, change.Previous, change.Node);
            else if (change.PropertyName == AccessibilityProperties.ItemCount)
                RaiseServedCount(change.Previous, change.Node);
            else if (change.PropertyName == AccessibilityProperties.ItemSelection)
                RaiseServedSelection(change.Previous, change.Node);
            else if (change.PropertyName == AccessibilityProperties.Error)
                RaiseError(wrapper, change.Previous, change.Node, tellWords: !left);
            else
                RaisePropertyChanged(wrapper, change.PropertyName);
        }
    }

    /// <summary>
    /// Whether <paramref name="id"/> is a list's item node that no client was given: it has no native
    /// object yet (a client's navigation, a hit test, its focus or an event raised on it makes one, and
    /// it is kept while the item is). Its rename is not told, and no wrapper or native object is made for
    /// it: a client that never had the item has nothing to bring up to date, and reads the name when it
    /// first gets it. Told, the rename made the item's provider only for the event, and UI Automation's
    /// work for it filled the frame: Vesper's move between folders of 151 and 191 entries raised 153–154
    /// Name changes, and with a reader-like client asking the move's frame took 5.9–6.5 ms, 1.6–1.8 ms
    /// without them (12,384 → 834 provider calls on the UI thread; 160 → 10 native objects kept after the
    /// first move; plan 17 round 19 step 10, a real window on NativeAOT). A client listening for Name
    /// changes on the window's subtree no longer hears renames of rows it never got, as it never heard them
    /// of a list's items served on demand. Any thread may make the native object meanwhile; one made after
    /// this read is made from the renamed node, which the apply put in place before it.
    /// </summary>
    private bool NeverGiven(ElementId id) => VirtualItemId.IsItem(id) && !_nativeByElement.ContainsKey(id);

    /// <summary>
    /// A list served on demand has another number of items: what a list of item nodes raises for
    /// item nodes added or removed under it, one ChildrenBulkAdded or ChildrenBulkRemoved on the list
    /// (<see cref="TreeDiff.CoalescedAddedParents"/>). Its items' providers answer from the number
    /// the list's node carries now; one a client holds past the end answers that it is gone.
    /// </summary>
    private void RaiseServedCount(AccessibilityNode? previous, AccessibilityNode node)
    {
        int was = previous?.Served.Count ?? 0, now = node.Served.Count;
        if (was != now)
            RaiseStructureChanged(node.ElementId,
                now > was ? UiaInterop.StructureChangeType_ChildrenBulkAdded : UiaInterop.StructureChangeType_ChildrenBulkRemoved);
    }

    /// <summary>
    /// A move of the selection of a list served on demand: a SelectionItem.IsSelected property change
    /// on each item whose state changed — the one that had the selection, the one that has it — in
    /// item order, with its state now: what a list of item nodes raises for the same move (their
    /// IsSelected changes). Each on a provider of the item made for the event
    /// (<see cref="VirtualItem"/>), which UI Automation knows by its runtime id. O(1) for a
    /// move of one selection, whatever the list's length. An item that went with the list's end
    /// raises nothing, as an item node removed does not.
    /// </summary>
    private void RaiseServedSelection(AccessibilityNode? previous, AccessibilityNode node)
    {
        // A menu's entries are no SelectionItems (UiaVirtualItem): nothing to tell of them.
        if (!RaiseEvents || node.Role == AccessibilityRole.Menu) return;
        var now = node.Served;
        foreach (var (index, selected) in ServedItems.Changes(previous?.Served ?? default, now))
            if (index < now.Count)
                RaiseItemProperty(node.ElementId, index, UiaInterop.UIA_SelectionItemIsSelectedPropertyId, UiaVariant.FromBool(selected));
    }

    /// <summary>A property change of an item served on demand, with its new value, which this frees.</summary>
    private void RaiseItemProperty(ElementId listId, int index, int propertyId, UiaVariant newValue)
    {
        IntPtr prov = VirtualItem(listId, index, NativeProvider.As.Simple);
        if (prov == IntPtr.Zero) { newValue.Free(); return; }
        var id = VirtualItemId.For(listId, index);
        Raised?.Invoke(new UiaRaised(UiaRaisedKind.Property, propertyId, id));
        Emit(new Handed { Id = id, Native = prov, Kind = UiaRaisedKind.Property, What = propertyId, Value = newValue }, served: true);
    }

    // The apply pass, counted, so a wrapper the rebase did not reach, and one this pass added,
    // can be told apart. UI thread only.
    private int _generation;

    /// <summary>
    /// Points the wrapper of every node in <paramref name="node"/>'s subtree at that node and
    /// returns how many it found. Index loops: a foreach over Children would box an enumerator
    /// per node.
    /// </summary>
    private int Rebase(AccessibilityNode node, int generation)
    {
        int found = 0;
        if (_wrappers.TryGetValue(node.ElementId, out var wrapper))
        {
            wrapper.Rebase(node, generation);
            found = 1;
        }
        // A list whose current item stands for the focus of an element above it: one bit for the rest.
        if (node.FocusHolder is var holder && holder != default) _focusTakers[holder] = node.ElementId;
        var children = node.Children;
        for (int i = 0; i < children.Count; i++)
            found += Rebase(children[i], generation);
        return found;
    }

    /// <summary>
    /// Drops the wrappers (and cached native objects) of elements the new tree does not have
    /// although no diff removed them. A diff from no tree — a client attached again, or the
    /// window got a new root — adds everything and removes nothing, so the old tree's wrappers
    /// would otherwise stay, each holding its tree, for the bridge's life.
    /// </summary>
    private void DropStale(int generation)
    {
        foreach (var (id, wrapper) in _wrappers)
        {
            if (wrapper.Generation == generation) continue;
            Unlink(id);
        }
    }

    /// <summary>
    /// Lets go of an element that left the tree: its wrapper, and its native object, which a client
    /// may still hold, kept for <see cref="Disconnect"/>. Under the apply's lock; tells UI
    /// Automation nothing. Its patterns answer that it is gone from now on (<see cref="IsGone"/>).
    /// </summary>
    private void Unlink(ElementId id)
    {
        _wrappers.TryRemove(id, out _);
        if (_focusTakers.Count > 0) _focusTakers.Remove(id);
        IntPtr native;
        lock (_nativeLock)
            if (!_nativeByElement.TryRemove(id, out native)) return;
        _disconnects.Add((id, native));
    }

    /// <summary>
    /// Tells UI Automation of the elements the apply let go of that a client may hold: each one's
    /// provider is gone (UiaDisconnectProvider), and its object is cut from its wrapper: every call
    /// a client makes on it, or on a pattern or a text range of the element, answers
    /// UIA_E_ELEMENTNOTAVAILABLE, not the name, value or text it showed, and it no longer keeps the
    /// old tree alive. A locked screen that replaced a person's details left them readable from every
    /// element a client had held.
    /// </summary>
    /// <remarks>
    /// Told on a thread of its own (<see cref="DisconnectThread"/>), not on the UI thread inside the
    /// frame: with a UI Automation client asking, a <c>UiaDisconnectProvider</c> took 0.56–0.73 ms on the
    /// UI thread (the first of a session 3.5–4.0 ms), whether or not the client held the object, and
    /// 5–11 µs on a thread of its own; Junction's palette closed with 13–14 of them in one frame (plan 17
    /// round 18, a real window with an out-of-process client). The patterns of an element let go of
    /// answer UIA_E_ELEMENTNOTAVAILABLE at once (<see cref="IElementBound"/>); its provider is told gone
    /// and cut from its wrapper a moment later. Every one is told before the window's providers are let
    /// go (<see cref="Dispose"/>), and an element's old provider before a new one is made for it
    /// (<see cref="TellFirst(ElementId)"/>), or raised on (<see cref="Emit"/>).
    /// </remarks>
    private void Disconnect()
    {
        if (_disconnects.Count == 0) return;
        bool wake;
        lock (_handed)
        {
            foreach (var (id, native) in _disconnects) _handed.Add(new Handed { Id = id, Native = native });
            Volatile.Write(ref _untold, _untold + _disconnects.Count);
            wake = !_handedOn;
            _handedOn = true;
        }
        _disconnects.Clear();
        if (wake) DisconnectThread.Wake(this);
    }

    /// <summary>
    /// What the disconnect thread is handed: an element's provider to tell UI Automation is gone
    /// (<see cref="Disconnect"/>; <see cref="Native"/> its native object), or a raise held behind such a tell
    /// (<see cref="Emit"/>; <see cref="Native"/> the provider it is raised on, AddRef'd, and its
    /// <see cref="Value"/> owned).
    /// </summary>
    private struct Handed
    {
        /// <summary>The element told gone, or raised on (null for the window's root).</summary>
        public ElementId? Id;
        public IntPtr Native;
        public bool IsRaise;
        public UiaRaisedKind Kind;
        /// <summary>The event's, the property's or the structure change's id.</summary>
        public int What;
        /// <summary>A property change's new value.</summary>
        public UiaVariant Value;
        /// <summary>A notification's text and how a reader treats it.</summary>
        public string? Text;
        public int Processing;
    }

    /// <summary>
    /// Raises <paramref name="raise"/> on the UI thread now, or hands it to the disconnect thread, which raises
    /// it once everything handed before it is done (<see cref="RunNext"/>): a raise on an item a list serves
    /// on demand (<paramref name="served"/>) whose runtime id is an item node's provider that is not told gone
    /// yet, and while one is held, every raise after it, so none overtakes it.
    /// </summary>
    /// <remarks>
    /// An item node and the item served on demand in its place share one runtime id
    /// (<see cref="VirtualItemId"/>). A list that crossed from 200 items or fewer to more lets its item
    /// nodes' providers go and, in the same frame, raises its items' changes and the focus event on items
    /// served on demand. UI Automation knows an element by its runtime id, so an old provider told gone
    /// after the new one was raised on took that one with it: a client could not read the element of the
    /// focus event it was given (COMException UIA_E_ELEMENTNOTAVAILABLE). Vesper, a folder of 3 entries
    /// into one of 1,001, with a reader-like client: the focus event lost in 4 of 12 crossings (plan 17
    /// round 19, a real window). Telling the old provider first on the UI thread cost a
    /// <c>UiaDisconnectProvider</c> there: 4.5–4.7 ms, in 1 of 3 crossings. Held, the raises go out in the
    /// order the UI thread made them, after the tells handed before them, as before the disconnects left
    /// the UI thread; one that waits for nothing goes out at once.
    /// </remarks>
    private void Emit(Handed raise, bool served = false)
    {
        raise.IsRaise = true;
        if (Volatile.Read(ref _untold) != 0 && Hold(raise, served)) return;
        RaiseNow(raise);
    }

    /// <summary>Hands <paramref name="raise"/> to the disconnect thread behind what it holds, when it has to
    /// wait (<see cref="Emit"/>); false when it may go out now.</summary>
    private bool Hold(in Handed raise, bool served)
    {
        bool wake;
        lock (_handed)
        {
            if (_held == 0 && !(served && IsUntold(raise.Id!.Value))) return false;
            _handed.Add(raise);
            _held++;
            Volatile.Write(ref _untold, _untold + 1);
            wake = !_handedOn;
            _handedOn = true;
        }
        if (wake) DisconnectThread.Wake(this);
        return true;
    }

    /// <summary>Whether the provider of <paramref name="id"/> an apply let go is not told gone yet. Under
    /// <see cref="_handed"/>'s lock; O(handed).</summary>
    private bool IsUntold(ElementId id)
    {
        if (_telling.Contains(id)) return true;
        foreach (var h in _handed)
            if (!h.IsRaise && h.Id == id) return true;
        return false;
    }

    /// <summary>Tells UI Automation of one raise, on this thread, and lets go of its provider and value.</summary>
    private void RaiseNow(in Handed r)
    {
        RaisedToUia?.Invoke(new UiaRaised(r.Kind, r.What, r.Id));
        try
        {
            switch (r.Kind)
            {
                case UiaRaisedKind.Event:
                    UiaInterop.UiaRaiseAutomationEvent(r.Native, r.What);
                    break;
                case UiaRaisedKind.Property:
                    UiaInterop.UiaRaiseAutomationPropertyChangedEvent(r.Native, r.What, UiaVariant.Empty, r.Value);
                    break;
                case UiaRaisedKind.Structure:
                    UiaInterop.UiaRaiseStructureChangedEvent(r.Native, r.What, IntPtr.Zero, 0);
                    break;
                default:
                    UiaInterop.RaiseNotification(r.Native, UiaInterop.NotificationKind_Other, r.Processing, r.Text ?? "", NotificationActivity);
                    break;
            }
        }
        finally
        {
            var value = r.Value;
            value.Free();
            Marshal.Release(r.Native);
        }
    }

    /// <summary>For tests: told of each UIA event as UI Automation is told it, on the thread that tells it: the
    /// UI thread, or the disconnect thread for a raise held behind a provider it had to tell gone first
    /// (<see cref="Emit"/>). <see cref="Raised"/> is told of each on the UI thread, in the same order, as it is made.</summary>
    internal Action<UiaRaised>? RaisedToUia;

    private enum Next { Done, Busy, Ran }

    /// <summary>
    /// Takes the next entry handed to the disconnect thread that may run now — the first, or the tell of
    /// <paramref name="only"/>'s provider — and runs it on this thread: tells UI Automation a provider is gone,
    /// or raises a held raise. <see cref="Next.Done"/> when there is none (or <paramref name="only"/>'s is not
    /// handed); <see cref="Next.Busy"/> when it has to wait for what another thread runs. A raise runs when
    /// nothing else does, and nothing runs while a raise does; a tell is taken out of turn only when no raise
    /// is ahead of it, so a raise never comes before a tell handed ahead of it, nor after one handed behind
    /// it. An entry counts as handed (<see cref="_untold"/>) until it is done, so a thread that needs it
    /// done waits for it.
    /// </summary>
    private Next RunNext(ElementId? only = null)
    {
        Handed next;
        lock (_handed)
        {
            int at = -1;
            if (only is { } id)
            {
                bool raiseAhead = _raising;
                for (int i = 0; i < _handed.Count; i++)
                {
                    if (_handed[i].IsRaise) raiseAhead = true;
                    else if (_handed[i].Id == id) { at = i; break; }
                }
                if (at < 0) return Next.Done;
                if (raiseAhead) return Next.Busy;
            }
            else if (_handed.Count == 0)
            {
                _handedOn = false;   // the disconnect thread's visit ends
                return Next.Done;
            }
            else if (_raising || (_handed[0].IsRaise && _telling.Count != 0)) return Next.Busy;
            else at = 0;
            next = _handed[at];
            _handed.RemoveAt(at);
            if (next.IsRaise) _raising = true;
            else _telling.Add(next.Id!.Value);
        }
        t_running = true;
        try
        {
            if (next.IsRaise) RaiseNow(next);
            else Tell(next.Id!.Value, next.Native);
        }
        catch (Exception ex) { Console.Error.WriteLine($"[HultUI] accessibility {(next.IsRaise ? "raise" : "disconnect")} failed: {ex}"); }
        finally
        {
            t_running = false;
            lock (_handed)
            {
                if (next.IsRaise)
                {
                    _raising = false;
                    _held--;
                }
                else _telling.Remove(next.Id!.Value);
                Volatile.Write(ref _untold, _untold - 1);
            }
        }
        return Next.Ran;
    }

    /// <summary>The disconnect thread's visit: runs what this bridge handed it, in turn, until none is left.</summary>
    private void Visit()
    {
        var spin = new SpinWait();
        Next step;
        while ((step = RunNext()) != Next.Done)
        {
            if (step == Next.Busy) spin.SpinOnce();
            else spin.Reset();
        }
    }

    // Whether this thread is running a handed entry (RunNext): UI Automation may call a provider back
    // meanwhile, and a thread never waits for itself.
    [ThreadStatic] private static bool t_running;

    /// <summary>Tells UI Automation an element's provider is gone, and cuts it from its wrapper.</summary>
    private void Tell(ElementId id, IntPtr native)
    {
        // Told while the object still answers: UI Automation may ask it for its runtime id.
        IntPtr simple = NativeProvider.Tearoff(native, NativeProvider.As.Simple);
        try { UiaInterop.UiaDisconnectProvider(simple); }
        finally { Marshal.Release(simple); }
        NativeProvider.Detach(native);
        Marshal.Release(native);
        ProviderDisconnected?.Invoke(id);
    }

    /// <summary>
    /// Runs on this thread what the disconnect thread has not taken — every entry, in order (a window's
    /// close), or <paramref name="only"/>'s tell — then waits for what another thread runs of them: one
    /// call, microseconds off the UI thread. A tell behind a held raise waits for the disconnect thread to
    /// get to it. The wait spins, never pumps messages, and gives up after two seconds.
    /// </summary>
    private void TellNow(ElementId? only)
    {
        var spin = new SpinWait();
        long until = Environment.TickCount64 + 2000;
        while (true)
        {
            var step = RunNext(only);
            if (step == Next.Ran)
            {
                if (only is not null) return;
                spin.Reset();
                continue;
            }
            if (step == Next.Done) break;
            if (t_running || Environment.TickCount64 > until) return;
            spin.SpinOnce(sleep1Threshold: -1);
        }
        if (t_running) return;
        while (Environment.TickCount64 <= until)
        {
            lock (_handed)
                if (only is { } id ? !_telling.Contains(id) : _telling.Count == 0 && !_raising) return;
            spin.SpinOnce(sleep1Threshold: -1);
        }
    }

    /// <summary>An element's provider is about to be made again: its last one, if not yet told gone, is
    /// told first (<see cref="ElementRef"/>).</summary>
    private void TellFirst(ElementId id) => TellNow(id);

    /// <summary>
    /// An item a list serves on demand is about to be handed to a client: the provider of the item node that
    /// had its runtime id, if not yet told gone, is told first (or waited for), so UI Automation does not take
    /// the item from the client when it hears of that one. On a client's thread; a raise holds behind the
    /// tell instead (<see cref="Emit"/>). One read while nothing is handed.
    /// </summary>
    private void TellFirst(ElementId listId, int index)
    {
        if (Volatile.Read(ref _untold) != 0) TellNow(VirtualItemId.For(listId, index));
    }

    /// <summary>For tests: waits until the disconnect thread has told every provider handed to it, and raised
    /// every raise held behind them, or <paramref name="timeout"/> passes; true when none is left.</summary>
    internal bool FlushDisconnects(TimeSpan timeout)
    {
        long until = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        var spin = new SpinWait();
        while (Volatile.Read(ref _untold) != 0)
        {
            if (Environment.TickCount64 > until) return false;
            spin.SpinOnce();
        }
        return true;
    }

    /// <summary>
    /// The thread the providers an apply lets go are told gone on (<see cref="Disconnect"/>), and the raises
    /// held behind them raised on (<see cref="Emit"/>): one for the process, made at the first, in the
    /// multithreaded apartment (the providers are free-threaded: no ProviderOptions_UseComThreading, and
    /// IAgileObject). It visits each bridge that handed it something, in turn; the UI thread never waits
    /// for it, but for the one call it may be in at a window's close. A background thread: what is left at
    /// the process's exit is not told.
    /// </summary>
    private static class DisconnectThread
    {
        private static readonly Queue<WindowsAccessibilityBridge> s_bridges = new();
        private static Thread? s_thread;

        public static void Wake(WindowsAccessibilityBridge bridge)
        {
            lock (s_bridges)
            {
                s_bridges.Enqueue(bridge);
                if (s_thread is null)
                {
                    s_thread = new Thread(Run) { IsBackground = true, Name = "HultUI UIA disconnects" };
                    s_thread.SetApartmentState(ApartmentState.MTA);
                    s_thread.Start();
                }
                else Monitor.Pulse(s_bridges);
            }
        }

        private static void Run()
        {
            while (true)
            {
                WindowsAccessibilityBridge bridge;
                lock (s_bridges)
                {
                    while (s_bridges.Count == 0) Monitor.Wait(s_bridges);
                    bridge = s_bridges.Dequeue();
                }
                bridge.Visit();
            }
        }
    }

    /// <summary>For tests: told of each element whose provider the bridge disconnected (<see cref="Disconnect"/>),
    /// on the thread that told it.</summary>
    internal Action<ElementId>? ProviderDisconnected;

    /// <summary>Whether a provider's element left the tree (or the bridge is gone): a node's
    /// element has no wrapper, a virtual list item's list has none.</summary>
    internal bool IsGone(ElementId id)
    {
        if (VirtualItemId.TryDecode(id, out var listId, out _))
            return listId == default || !_wrappers.ContainsKey(listId);
        return !_wrappers.ContainsKey(id);
    }

    /// <summary>
    /// Re-snapshots a parent whose children changed. Its wrapper already points at its node in
    /// the current tree (step 4), never at a diff-supplied parent, which may be a previous-tree
    /// node; a parent no longer in the tree has no wrapper.
    /// </summary>
    private void RefreshParent(ElementId? parentId)
    {
        if (parentId is { } id && _wrappers.TryGetValue(id, out var wrapper))
            wrapper.UpdateFrom(wrapper.Node);
    }

    /// <summary>Focus moved; the element that had it is the one this bridge was last told of.</summary>
    public void NotifyFocusChanged(AccessibilityNode? focused) => MoveFocus(focused, FocusedNodeId);

    /// <summary>Focus moved, and the window marked it on its tree: <paramref name="previous"/>
    /// had it.</summary>
    public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous)
        => MoveFocus(focused, previous?.ElementId);

    /// <summary>The frame's changes are told: the reader's focus is read again, once, after them. A
    /// key that moved a list's or a menu's selection moved its current item with it, and the items'
    /// selected states went out first.</summary>
    public void NotifyChangesApplied(AccessibilityNode root)
    {
        bool moved = _holderMoved, activated = _activated;
        _holderMoved = false;
        _activated = false;
        UpdateFocusTarget(moved, activated);
    }

    // The node a reader is told has the keyboard focus (AccessibilityFocus): the current item of the
    // node that holds the focus (FocusedNodeId) where it is a list, a menu or a menu bar with one, or of
    // a list that takes its focus; else the holder. An item's id is its node's, or, served on demand,
    // its provider's (VirtualItemId). Raw, as the holder's: 0 for none. Written on the UI thread, read
    // by UIA's threads (HasKeyboardFocus, GetFocus).
    private long _targetIdRaw;

    // The lists whose current item stands for the focus of an element above them
    // (AccessibilityNode.FocusHolder): that element's id → the list's. Kept as the tree is applied
    // (Rebase); an entry whose list has gone, or names another holder now, is read as none. UI thread.
    private readonly Dictionary<ElementId, ElementId> _focusTakers = [];

    /// <summary>Whether the node <paramref name="id"/> names is the one a reader is told has the
    /// keyboard focus, for its HasKeyboardFocus: the holder's current item while it has one, so the
    /// holder answers false then, as a WPF list does while its item has the focus. Any thread.</summary>
    internal bool HasReaderFocus(ElementId id) => unchecked((long)id.Value) == Volatile.Read(ref _targetIdRaw);

    /// <summary>Whether <paramref name="id"/> is the node that holds the focus while one of its items
    /// (or a list's that takes its focus) has the reader's focus. Any thread.</summary>
    internal bool StandsForItem(ElementId id)
    {
        long raw = unchecked((long)id.Value);
        return raw == Volatile.Read(ref _focusedIdRaw) && raw != Volatile.Read(ref _targetIdRaw);
    }

    /// <summary>The reader's focus, for GetFocus: the provider of the target node (Fragment,
    /// AddRef'd), an item a list serves on demand made for it; Zero for none. Any thread.</summary>
    internal IntPtr NativeFocusTarget()
    {
        long raw = Volatile.Read(ref _targetIdRaw);
        if (raw == 0) return IntPtr.Zero;
        var id = new ElementId(unchecked((ulong)raw));
        return ServedItem(id, out var listId, out int index) ? NativeVirtualItem(listId, index) : NativeFragment(id);
    }

    /// <summary>Whether <paramref name="id"/> is an item a list serves on demand now, and which.</summary>
    private bool ServedItem(ElementId id, out ElementId listId, out int index) =>
        VirtualItemId.TryDecode(id, out listId, out index) && listId != default && NodeOf(listId) is { IsVirtualItemContainer: true };

    private void MoveFocus(AccessibilityNode? focused, ElementId? previous)
    {
        Volatile.Write(ref _focusedIdRaw, focused is null ? 0L : unchecked((long)focused.ElementId.Value));
        // The node the tree marked focused, which this bridge was not told of (a client that attached
        // after the focus last moved): it loses the focus now, and is told so.
        if (Volatile.Read(ref _targetIdRaw) == 0 && previous is { } p && p != focused?.ElementId && _wrappers.ContainsKey(p))
            Volatile.Write(ref _targetIdRaw, unchecked((long)p.Value));
        // Told once the frame's changes are (NotifyChangesApplied): one focus event a move, on the node
        // the move ends on. A move told at once raised one on what held the focus first: F10 and
        // Alt and a letter told the menu bar, then its title a frame later, and Narrator read the bar
        // again; a click that focused and selected a navigation item told it "not selected", before the
        // rebuild marked it.
        _holderMoved = true;
    }

    // The holder changed since the reader's focus was last told, or the window came to the front: the
    // next NotifyChangesApplied raises the focus event even on the node that has it. UI thread.
    private bool _holderMoved;

    // The window came to the front since the reader's focus was last told. UI thread.
    private bool _activated;

    /// <summary>The window came to the front: the focus event goes out again, on the reader's focus, or on
    /// the window's root when nothing has it, once the frame's changes are told.</summary>
    public void NotifyWindowActivated()
    {
        _activated = true;
        _holderMoved = true;
    }

    /// <summary>
    /// Reads where the reader's focus is (<see cref="AccessibilityFocus.TargetOf"/>) and, when it moved,
    /// tells UI Automation: HasKeyboardFocus false on the node that had it and true on the one that has
    /// it, then the focus event on that one. The state changes first, so a client that asks on the event
    /// reads the new state; and whatever else the change brought (an item's selected state) was told
    /// before this is called. After a focus move (<paramref name="holderMoved"/>) the focus event goes
    /// out even when the target is the same node, as it always did for a move. With no target it goes to
    /// the window's root when a node lost the focus, or the window came to the front
    /// (<paramref name="activated"/>), and then also when the target has no provider. A few reads of the
    /// holder's node and one lookup; nothing when nothing moved.
    /// </summary>
    private void UpdateFocusTarget(bool holderMoved, bool activated)
    {
        long told = Volatile.Read(ref _targetIdRaw);
        long target = ResolveFocusTarget();
        bool renamed = TrackServedTargetName(target, stays: target == told && !holderMoved);
        if (target == told && !holderMoved)
        {
            if (renamed) RaiseServedTargetName(target);
            return;
        }
        Volatile.Write(ref _targetIdRaw, target);
        if (!RaiseEvents) return;
        if (told != target)
        {
            if (told != 0) RaiseFocusState(told, focused: false);
            if (target != 0) RaiseFocusState(target, focused: true);
        }
        if (target != 0 && RaiseFocusEvent(target)) return;
        if (((target == 0 && told != 0) || activated) && WindowInFront()) RaiseRootFocusEvent();
    }

    /// <summary>
    /// Nothing in the window has the focus while the window has the keyboard: the focus left everything (a
    /// press on empty space with a menu open, a menu bar's Escape with nothing focused, the focused
    /// element gone), or the window came to the front with nothing focused. The focus event goes to the
    /// window's root, which GetFocus answers then, as a Win32 window that took the focus is told. A reader
    /// was told nothing: Narrator and NVDA kept the closed menu's entry as the focus, and a window that
    /// came to the front, at launch, by Alt+Tab or from the tray, was silent, where a native one says its
    /// title. One event, only while a client listens; none for a window in the back (a menu its
    /// deactivation closed), whose reader is in another window.
    /// </summary>
    private void RaiseRootFocusEvent()
    {
        IntPtr prov = NativeRootSimple();
        if (prov == IntPtr.Zero) return;
        Raised?.Invoke(new UiaRaised(UiaRaisedKind.Event, UiaInterop.UIA_AutomationFocusChangedEventId, null));
        Emit(new Handed { Id = null, Native = prov, Kind = UiaRaisedKind.Event, What = UiaInterop.UIA_AutomationFocusChangedEventId });
    }

    /// <summary>The window's title, for its root's name; null for a surface inside another window (a WinForms
    /// control), which has none of its own: Windows answers with the control's text. Any thread.</summary>
    internal string? WindowTitle => UiaInterop.GetAncestor(_hwnd, UiaInterop.GA_ROOT) == _hwnd ? _host.WindowTitle : null;

    /// <summary>For tests: whether the window is the one in front, in place of asking Windows.</summary>
    internal Func<bool>? InForeground;

    private bool WindowInFront()
    {
        if (InForeground is { } inForeground) return inForeground();
        var front = UiaInterop.GetForegroundWindow();
        return front != IntPtr.Zero && front == UiaInterop.GetAncestor(_hwnd, UiaInterop.GA_ROOT);
    }

    // The reader's focus while it is a list's item, the name a reader was told it has (with the focus
    // event, by a diff's Name change, or by the last one raised here) and whether the list served it on
    // demand then. 0 and null otherwise. UI thread.
    private long _namedTarget;
    private string? _namedTargetName;
    private bool _namedTargetServed;

    /// <summary>
    /// Keeps the name of the reader's focus <paramref name="target"/> while it is a list's item, and says
    /// whether a reader has to be told it has another one, when the focus <paramref name="stays"/> on it.
    /// An item node's rename is told by the diff, or the refresh made in place, that finds it; an item
    /// served on demand has no node, and its name is read when a client asks for it. A list's contents
    /// changed under the reader's focus (Junction's History, where a commit lands on row 0 under it;
    /// Vesper's list, relabelled in place as a folder is entered) told a reader nothing, where an item
    /// node told the Name change. So it is told here when the item is served on demand now or was then
    /// (a list that crossed the number its items are served from has new nodes, or none: no diff tells
    /// the rename). One label read a frame that applied something, while the focus is on such an item,
    /// kept by the list or made for the read (about 0.1 KB a key move in a list of files), never an
    /// array as long as the list.
    /// </summary>
    private bool TrackServedTargetName(long target, bool stays)
    {
        var id = new ElementId(unchecked((ulong)target));
        bool served = ServedItem(id, out var listId, out int index);
        string? name;
        if (served)
        {
            // Not GetItemLabel: on the UI thread a list on item rows keeps the label it gives, in an array as
            // long as the list, which no walk asks for when its items are served on demand (IAccessibleItemSource.PeekItemLabel).
            try { name = ItemsOf(listId)?.PeekItemLabel(index); }
            catch { name = null; }
        }
        else if (target != 0 && VirtualItemId.TryDecode(id, out listId, out index) && listId != default
            && NodeOf(listId) is { IsVirtualItemContainer: false } list && (uint)index < (uint)list.Children.Count)
            name = list.Children[index].Name;
        else
        {
            _namedTarget = 0;
            _namedTargetName = null;
            _namedTargetServed = false;
            return false;
        }
        bool renamed = stays && _namedTarget == target && (served || _namedTargetServed)
            && !string.Equals(name, _namedTargetName, StringComparison.Ordinal);
        _namedTarget = target;
        _namedTargetName = name;
        _namedTargetServed = served;
        return renamed;
    }

    /// <summary>A Name property change on the reader's focus, a list's item, with the name it has now
    /// (<see cref="TrackServedTargetName"/>): on a provider of the item made for it when the list serves it
    /// on demand, else on its node's wrapper.</summary>
    private void RaiseServedTargetName(long target)
    {
        if (!RaiseEvents) return;
        var id = new ElementId(unchecked((ulong)target));
        var name = _namedTargetName is { } n ? UiaVariant.FromBStr(n) : UiaVariant.Empty;
        if (ServedItem(id, out var listId, out int index))
            RaiseItemProperty(listId, index, UiaInterop.UIA_NamePropertyId, name);
        else if (TryWrapper(id, out var wrapper))
            RaiseProperty(wrapper, UiaInterop.UIA_NamePropertyId, name);
        else name.Free();
    }

    private long ResolveFocusTarget()
    {
        long holderRaw = Volatile.Read(ref _focusedIdRaw);
        if (holderRaw == 0) return 0;
        var holderId = new ElementId(unchecked((ulong)holderRaw));
        if (NodeOf(holderId) is not { } holder) return holderRaw;
        var follower = _focusTakers.TryGetValue(holderId, out var listId) ? NodeOf(listId) : null;
        return unchecked((long)AccessibilityFocus.TargetOf(holder, follower).Value);
    }

    /// <summary>A HasKeyboardFocus property change on the node <paramref name="raw"/> names, with its
    /// state now; nothing for one that has no provider (gone with its menu).</summary>
    private void RaiseFocusState(long raw, bool focused)
    {
        var id = new ElementId(unchecked((ulong)raw));
        if (ServedItem(id, out var listId, out int index))
            RaiseItemProperty(listId, index, UiaInterop.UIA_HasKeyboardFocusPropertyId, UiaVariant.FromBool(focused));
        else if (TryWrapper(id, out var wrapper))
            RaiseProperty(wrapper, UiaInterop.UIA_HasKeyboardFocusPropertyId, UiaVariant.FromBool(focused));
    }

    /// <summary>The focus event on the node <paramref name="raw"/> names; false, and no event, when it has no
    /// provider: its element is hidden from readers since the focus came to it.</summary>
    private bool RaiseFocusEvent(long raw)
    {
        var id = new ElementId(unchecked((ulong)raw));
        bool served = ServedItem(id, out var listId, out int index);
        IntPtr prov = served ? VirtualItem(listId, index, NativeProvider.As.Simple) : NativeFragmentSimple(id);
        if (prov == IntPtr.Zero) return false;
        Raised?.Invoke(new UiaRaised(UiaRaisedKind.Event, UiaInterop.UIA_AutomationFocusChangedEventId, id));
        Emit(new Handed { Id = id, Native = prov, Kind = UiaRaisedKind.Event, What = UiaInterop.UIA_AutomationFocusChangedEventId }, served);
        return true;
    }

    /// <summary>
    /// A UIA notification (seam A2): the reader speaks the text without moving. From the
    /// announcing element's node, or the window's root when it has none. Polite queues behind
    /// what the reader is saying; assertive is "important", spoken at once.
    /// </summary>
    public void Announce(AccessibilityNode? source, string text, AnnouncementPoliteness politeness)
    {
        if (!RaiseEvents) return;
        IntPtr provider = source is not null ? NativeFragmentSimple(source.ElementId) : IntPtr.Zero;
        if (provider == IntPtr.Zero) provider = NativeRootSimple();
        if (provider == IntPtr.Zero) return;
        Raised?.Invoke(new UiaRaised(UiaRaisedKind.Notification, 0, source?.ElementId));
        Emit(new Handed
        {
            Id = source?.ElementId, Native = provider, Kind = UiaRaisedKind.Notification, Text = text,
            Processing = politeness == AnnouncementPoliteness.Assertive
                ? UiaInterop.NotificationProcessing_ImportantAll
                : UiaInterop.NotificationProcessing_All,
        });
    }

    /// <summary>What a reader is told the announcements are: one kind, so it can treat a run of
    /// them alike.</summary>
    private const string NotificationActivity = "HultUI.Announcement";

    private void RaiseStructureChanged(ElementId? parentId, int changeType)
    {
        if (!RaiseEvents) return;
        IntPtr prov = parentId is null ? NativeRootSimple() : NativeFragmentSimple(parentId.Value);
        if (prov == IntPtr.Zero) return;
        Raised?.Invoke(new UiaRaised(UiaRaisedKind.Structure, changeType, parentId));
        Emit(new Handed { Id = parentId, Native = prov, Kind = UiaRaisedKind.Structure, What = changeType });
    }

    private void RaisePropertyChanged(UiaFragment wrapper, string propertyName)
    {
        if (!RaiseEvents) return;
        // A password field, as a Win32 password edit tells a keystroke: the text changed, and the value
        // with no value; a caret or a selection, nothing. Its value was told as the bullets. (Its text
        // pattern, the mask characters, a reader reads on request.)
        if (wrapper.IsPassword)
        {
            if (propertyName == AccessibilityProperties.TextSelection) return;
            if (propertyName == AccessibilityProperties.Value)
            {
                RaiseProperty(wrapper, UiaInterop.UIA_ValueValuePropertyId, UiaVariant.Empty);
                return;
            }
        }
        if (propertyName is AccessibilityProperties.Text or AccessibilityProperties.TextSelection)
        {
            // Events, not property changes: a reader re-reads the text, or reads at the caret.
            RaiseEvent(wrapper.ElementId, propertyName == AccessibilityProperties.Text
                ? UiaInterop.UIA_Text_TextChangedEventId : UiaInterop.UIA_Text_TextSelectionChangedEventId);
            return;
        }
        // A menu's entry offers no SelectionItem: its highlight is told as the focus moving to it.
        if (propertyName == AccessibilityProperties.IsSelected && !UiaFragment.OffersSelection(wrapper.Node)) return;
        if (propertyName == AccessibilityProperties.Role)
        {
            // A role change, as Chromium tells one: the control type, and its localized name with
            // it. This provider gives no localized name (UI Automation makes it from the control
            // type), so that one goes with no value, as an old value goes, and a client reads it.
            wrapper.GetPropertyValue(UiaInterop.UIA_ControlTypePropertyId, out var controlType);
            RaiseProperty(wrapper, UiaInterop.UIA_ControlTypePropertyId, controlType);
            RaiseProperty(wrapper, UiaInterop.UIA_LocalizedControlTypePropertyId, UiaVariant.Empty);
            return;
        }
        if (propertyName == AccessibilityProperties.NativeContent)
        {
            // A foreign tree came or went. Its window moves between the window root and the
            // node, so both have different children now.
            RaiseStructureChanged(wrapper.ElementId, UiaInterop.StructureChangeType_ChildrenInvalidated);
            RaiseStructureChanged(null, UiaInterop.StructureChangeType_ChildrenInvalidated);
            return;
        }
        if (propertyName == AccessibilityProperties.Columns)
        {
            // Every row has other cells, which have no nodes to add or remove.
            if (wrapper.Node.Role == AccessibilityRole.Table)
                RaiseStructureChanged(wrapper.ElementId, UiaInterop.StructureChangeType_ChildrenInvalidated);
            return;
        }
        int propertyId = propertyName switch
        {
            AccessibilityProperties.Name => UiaInterop.UIA_NamePropertyId,
            AccessibilityProperties.Description => UiaInterop.UIA_HelpTextPropertyId,
            AccessibilityProperties.HeadingLevel => UiaInterop.UIA_HeadingLevelPropertyId,
            AccessibilityProperties.Language => UiaInterop.UIA_CulturePropertyId,
            AccessibilityProperties.IsRequired => UiaInterop.UIA_IsRequiredForFormPropertyId,
            AccessibilityProperties.IsReadOnly => UiaInterop.UIA_ValueIsReadOnlyPropertyId,
            AccessibilityProperties.Value => UiaInterop.UIA_ValueValuePropertyId,
            AccessibilityProperties.IsPassword => UiaInterop.UIA_IsPasswordPropertyId,
            AccessibilityProperties.IsSelected => UiaInterop.UIA_SelectionItemIsSelectedPropertyId,
            AccessibilityProperties.IsToggled => UiaInterop.UIA_ToggleToggleStatePropertyId,
            AccessibilityProperties.IsExpanded => UiaInterop.UIA_ExpandCollapseExpandCollapseStatePropertyId,
            AccessibilityProperties.IsEnabled => UiaInterop.UIA_IsEnabledPropertyId,
            AccessibilityProperties.IsFocused => UiaInterop.UIA_HasKeyboardFocusPropertyId,
            AccessibilityProperties.BoundingRect => UiaInterop.UIA_BoundingRectanglePropertyId,
            _ => 0,
        };
        if (propertyId == 0) return;

        wrapper.GetPropertyValue(propertyId, out var newValue);
        RaiseProperty(wrapper, propertyId, newValue);
        // A radio button chosen where the focus already is: the event WPF and WinUI raise with the
        // property. NVDA listens for it alone, and said nothing when Space chose one. Not of a list's
        // item or a tab: the focus moves to it, which a reader says with its state.
        if (propertyName == AccessibilityProperties.IsSelected
            && wrapper is { Selected: true, Node.Role: AccessibilityRole.RadioButton })
            RaiseEvent(wrapper.ElementId, UiaInterop.UIA_SelectionItem_ElementSelectedEventId);
    }

    /// <summary>A field became invalid or valid, or something else is wrong with it: whether its data is
    /// valid, when that changed, and the HelpText, which says what is wrong and which NVDA reads out as it
    /// changes on the focused field. Not twice when its description changed with it, whose own change told
    /// the HelpText.</summary>
    /// <param name="tellWords">Whether the HelpText is told: not of the field the focus is leaving.</param>
    private void RaiseError(UiaFragment wrapper, AccessibilityNode? previous, AccessibilityNode node, bool tellWords)
    {
        if (!RaiseEvents) return;
        if ((previous?.Error is null) != (node.Error is null))
            RaiseProperty(wrapper, UiaInterop.UIA_IsDataValidForFormPropertyId, UiaVariant.FromBool(node.Error is null));
        if (tellWords && previous?.Description == node.Description)
            RaisePropertyChanged(wrapper, AccessibilityProperties.Description);
    }

    /// <summary>
    /// A scroll view scrolled: what Chromium raises for a scroller (ui/accessibility/platform/
    /// browser_accessibility_manager_win.cc, SCROLL_HORIZONTAL/VERTICAL_POSITION_CHANGED), a
    /// HorizontalScrollPercent or VerticalScrollPercent property change on it, for the axis that
    /// moved, with the percent now. Nothing under it is told it moved: its bounds within the
    /// view did not change, and a client that asks gets them on screen.
    /// </summary>
    private void RaiseScrolled(UiaFragment wrapper, AccessibilityNode? previous, AccessibilityNode node)
    {
        if (!RaiseEvents) return;
        var before = previous?.ScrollOffset ?? default;
        var after = node.ScrollOffset;
        // From the node the change carries: it read the live scroll view through a walk of the
        // element tree, on the UI thread, every scroll refresh.
        bool known = TryGetScrollInfo(node, out var info);
        if (before.X != after.X)
            RaiseProperty(wrapper, UiaInterop.UIA_ScrollHorizontalScrollPercentPropertyId,
                known ? UiaVariant.FromDouble(info.HorizontalPercent) : UiaVariant.Empty);
        if (before.Y != after.Y)
            RaiseProperty(wrapper, UiaInterop.UIA_ScrollVerticalScrollPercentPropertyId,
                known ? UiaVariant.FromDouble(info.VerticalPercent) : UiaVariant.Empty);
    }

    /// <summary>
    /// A slider, a progress bar or a number field moved, or its bounds or steps changed: what
    /// Chromium raises for one (browser_accessibility_manager_win.cc: RANGE_VALUE_CHANGED is a
    /// RangeValue.Value property change, RANGE_VALUE_MIN/MAX_CHANGED Minimum and Maximum,
    /// RANGE_VALUE_STEP_CHANGED SmallChange and LargeChange), each with its new value, for the parts
    /// that changed. The window tells a range on a schedule (Window.A11yRangeCoalesceMs), so a
    /// playing video's scrubber is not a whole-tree rebuild a frame.
    /// </summary>
    private void RaiseRange(UiaFragment wrapper, AccessibilityNode? previous, AccessibilityNode node)
    {
        if (!RaiseEvents || node.Range is not { } now) return;
        var before = previous?.Range;
        if (before?.Value != now.Value)
            RaiseProperty(wrapper, UiaInterop.UIA_RangeValueValuePropertyId, UiaVariant.FromDouble(now.Value));
        if (before?.Minimum != now.Minimum)
            RaiseProperty(wrapper, UiaInterop.UIA_RangeValueMinimumPropertyId, UiaVariant.FromDouble(now.Minimum));
        if (before?.Maximum != now.Maximum)
            RaiseProperty(wrapper, UiaInterop.UIA_RangeValueMaximumPropertyId, UiaVariant.FromDouble(now.Maximum));
        if (before?.SmallChange != now.SmallChange || before?.LargeChange != now.LargeChange)
        {
            RaiseProperty(wrapper, UiaInterop.UIA_RangeValueSmallChangePropertyId, UiaVariant.FromDouble(now.SmallChange));
            RaiseProperty(wrapper, UiaInterop.UIA_RangeValueLargeChangePropertyId, UiaVariant.FromDouble(now.LargeChange));
        }
    }

    private void RaiseEvent(ElementId id, int eventId)
    {
        IntPtr source = NativeFragmentSimple(id);
        if (source == IntPtr.Zero) return;
        Raised?.Invoke(new UiaRaised(UiaRaisedKind.Event, eventId, id));
        Emit(new Handed { Id = id, Native = source, Kind = UiaRaisedKind.Event, What = eventId });
    }

    /// <summary>A property change with its new value, which this frees; the old one is left empty,
    /// as UIA allows and Chromium does.</summary>
    private void RaiseProperty(UiaFragment wrapper, int propertyId, UiaVariant newValue)
    {
        IntPtr prov = NativeFragmentSimple(wrapper.ElementId);
        if (prov == IntPtr.Zero) { newValue.Free(); return; }
        Raised?.Invoke(new UiaRaised(UiaRaisedKind.Property, propertyId, wrapper.ElementId));
        Emit(new Handed { Id = wrapper.ElementId, Native = prov, Kind = UiaRaisedKind.Property, What = propertyId, Value = newValue });
    }

    // ── Window procedure: serve WM_GETOBJECT with the native root provider ──

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (!_byHwnd.TryGetValue(hwnd, out var self))
                return UiaInterop.DefWindowProc(hwnd, msg, wParam, lParam);

            if (msg == UiaInterop.WM_GETOBJECT && (int)lParam == UiaInterop.UiaRootObjectId)
            {
                // The first ask opens the window's gate (RootAsked). The host builds the tree before
                // the answer when it can, so the client's first reads find it; otherwise the next frame.
                if (!self._rootAsked)
                {
                    self._rootAsked = true;
                    Interlocked.Increment(ref s_openGates);
                }
                self._host.RootRequested();
                IntPtr root = self.NativeRootSimple(); // UiaReturnRawElementProvider wants IRawElementProviderSimple*
                IntPtr lresult = UiaInterop.UiaReturnRawElementProvider(hwnd, wParam, lParam, root);
                if (root != IntPtr.Zero) Marshal.Release(root); // UIA took its own reference
                return lresult;
            }

            return UiaInterop.CallWindowProc(self._originalWndProc, hwnd, msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[HultUI] accessibility WndProc failed: {ex}");
            return UiaInterop.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    // ── Coordinate conversion ──

    // Element bounds are in density-independent layout units; UIA works in
    // physical screen pixels. Scale by the display scale (DPI) before/after the
    // client<->screen origin shift, which ClientToScreen does in physical pixels.
    internal Rect ToScreen(Rect layoutRect)
    {
        float s = _host.ContentScale;
        var origin = new UiaInterop.PointNative { X = (int)(layoutRect.X * s), Y = (int)(layoutRect.Y * s) };
        UiaInterop.ClientToScreen(_hwnd, ref origin);
        return new Rect(origin.X, origin.Y, layoutRect.Width * s, layoutRect.Height * s);
    }

    internal Point FromScreen(Point screen)
    {
        float s = _host.ContentScale;
        var origin = new UiaInterop.PointNative { X = 0, Y = 0 };
        UiaInterop.ClientToScreen(_hwnd, ref origin);
        if (s <= 0f) s = 1f;
        return new Point((screen.X - origin.X) / s, (screen.Y - origin.Y) / s);
    }

    // ── Actions routed back to the app ──

    /// <summary>A node's text as it is now (seam A1), or null when it has none.</summary>
    internal AccessibleText? GetText(ElementId id) => TryWrapper(id, out var w) ? w.Text : null;

    /// <summary>A node's box in layout units, scroll applied.</summary>
    internal bool TryGetBounds(ElementId id, out Rect bounds)
    {
        bool found = TryWrapper(id, out var w);
        bounds = found ? w!.Bounds : default;
        return found;
    }

    internal void InvokeElement(ElementId id) => _host.InvokeElement(id);
    internal void ToggleElement(ElementId id) => _host.ToggleElement(id);
    internal void SelectElement(ElementId id) => _host.SelectElement(id);
    internal void SetValue(ElementId id, string value) => _host.SetValue(id, value);
    internal void SetSelection(ElementId id, int anchor, int caret) => _host.SetSelection(id, anchor, caret);
    /// <summary>Whether a reader may select in a node's text, or place its caret
    /// (<see cref="AccessibilityNode.TakesSelection"/>).</summary>
    internal bool OffersTextSelection(ElementId id) => NodeOf(id) is { TakesSelection: true };
    internal void ExpandCollapse(ElementId id, bool expand) => _host.ExpandCollapseElement(id, expand);
    internal void ScrollElementIntoView(ElementId id) => _host.ScrollElementIntoView(id);
    /// <summary>Whether a node's value may not be written: a read-only field's
    /// (<see cref="AccessibilityNode.IsReadOnly"/>), or one whose text says so (read from the node, on
    /// any thread, as its text pattern is).</summary>
    internal bool IsValueReadOnly(ElementId id) => NodeOf(id) is { IsReadOnly: true } || GetText(id) is { IsReadOnly: true };
    /// <summary>
    /// A node's value for the Value pattern, from its node, as its ValueValue property answers
    /// (<see cref="UiaFragment.GetPropertyValue"/>): for a node that offers text, the version its
    /// text events describe, on any thread; for a text input, the text the tree was built with and
    /// its last ValueValue event carried. Empty for a password field, whose value is not given, as a
    /// Win32 password edit's is not (<see cref="UiaFragment.IsPassword"/>).
    /// </summary>
    internal string? GetValue(ElementId id) => NodeOf(id) is { } node ? node.IsPassword ? "" : node.Value : null;

    /// <summary>A node's toggle state for the Toggle pattern, as its ToggleState property answers:
    /// a check box's, a switch's (which the element read gave as indeterminate), a toolbar toggle's,
    /// a menu choice's.</summary>
    internal bool? GetToggleState(ElementId id) => TryWrapper(id, out var w) ? w.Toggled : null;
    internal void RequestFocus(ElementId id) => _host.RequestFocus(id);

    /// <summary>For tests: told of the window when the bridge tells UI Automation its providers
    /// are gone (<see cref="ReleaseProviders"/>).</summary>
    internal Action<IntPtr>? ProvidersReleased;

    /// <summary>
    /// Tells UI Automation the window's providers are gone, as a window being destroyed must:
    /// UiaReturnRawElementProvider with no provider releases every reference UI Automation holds to
    /// providers of the window. A client that ever asked for the window's tree keeps a reference to
    /// its root provider until then, and through it this bridge, its host and the closed window's
    /// whole element and accessibility trees: with this machine's UIA client listening, each closed
    /// 60-row window kept ~357 KB, up to about 100 windows at a time.
    /// </summary>
    private void ReleaseProviders()
    {
        UiaInterop.UiaReturnRawElementProvider(_hwnd, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        ProvidersReleased?.Invoke(_hwnd);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_originalWndProc != IntPtr.Zero)
            UiaInterop.SetWindowLongPtr(_hwnd, UiaInterop.GWLP_WNDPROC, _originalWndProc);
        _byHwnd.TryRemove(_hwnd, out _);

        // Every provider an apply let go is told gone before UI Automation lets go of the window's, and every
        // raise held behind them raised: what the disconnect thread has not taken is run here, in order, and
        // the one it may be running waited for.
        TellNow(null);

        // After the window procedure is restored, so no WM_GETOBJECT hands out a provider being
        // torn down; the window itself is destroyed after its bridge, so it still exists here.
        ReleaseProviders();

        // The last window a client asked for: what reads AccessibilityClients hears nobody listens.
        if (_rootAsked && Interlocked.Decrement(ref s_openGates) == 0 && _reportedListening)
        {
            _reportedListening = false;
            AccessibilityClients.Report(false);
        }

        lock (_applyLock) _wrappers.Clear();

        // Drop the bridge's references to cached native objects.
        lock (_nativeLock)
        {
            // Detached too: a client that holds one after the window is gone reads nothing of it.
            foreach (var native in _nativeByElement.Values)
            {
                NativeProvider.Detach(native);
                Marshal.Release(native);
            }
            _nativeByElement.Clear();
            // The root as well: a client holding it would otherwise keep the bridge and the last
            // tree alive, and read the window's name from it.
            if (_rootNative != IntPtr.Zero)
            {
                NativeProvider.Detach(_rootNative);
                Marshal.Release(_rootNative);
                _rootNative = IntPtr.Zero;
            }
        }

        if (_hostProviderPtr != IntPtr.Zero)
        {
            Marshal.Release(_hostProviderPtr);
            _hostProviderPtr = IntPtr.Zero;
        }
    }
}

/// <summary>A UIA event the bridge raised, for tests (<see cref="WindowsAccessibilityBridge.Raised"/>):
/// its kind, the event, property or structure-change id, and the element (null for the root).</summary>
internal readonly record struct UiaRaised(UiaRaisedKind Kind, int Id, ElementId? Element);

internal enum UiaRaisedKind { Event, Property, Structure, Notification }
