using System.Runtime.Versioning;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// Read-only view of the exported accessible tree, consumed by the D-Bus method
/// handlers on the bus receive thread. The bridge keeps its objects in a concurrent
/// map and writes each property whole on the UI thread, so lookups here are lock-free.
/// </summary>
[SupportedOSPlatform("linux")]
internal interface IAtSpiTree
{
    /// <summary>Our unique bus name on the a11y bus.</summary>
    string BusName { get; }

    /// <summary>The desktop reference (our root's parent) returned by Embed.</summary>
    (string BusName, string Path) Desktop { get; }

    /// <summary>The application root's object, or null before the first build.</summary>
    AtSpiAccessible? Root { get; }

    /// <summary>Looks up a node by its D-Bus object path, or null if unknown.</summary>
    AtSpiAccessible? Find(string path);

    /// <summary>All exported nodes, in the tree's order, for the Cache bulk-fetch.</summary>
    IReadOnlyCollection<AtSpiAccessible> All { get; }

    /// <summary>The application id the registry assigns via Properties.Set.</summary>
    int ApplicationId { get; set; }

    /// <summary>
    /// Performs the node's default action (click / toggle / select) by routing to
    /// the action host on the UI thread. Returns false when no action host is
    /// wired or the node exposes no action.
    /// </summary>
    bool DoAction(AtSpiAccessible node);

    /// <summary>Gives the node the keyboard (Component.GrabFocus), through the action host.
    /// False when it cannot take focus or nothing routes the request.</summary>
    bool GrabFocus(AtSpiAccessible node);

    /// <summary>Sets a range's value (Value.CurrentValue), through the action host. False when the
    /// node has no range, it is read-only, or nothing routes the request.</summary>
    bool SetCurrentValue(AtSpiAccessible node, double value);

    /// <summary>
    /// Selects the node's text from <paramref name="anchor"/> to <paramref name="caret"/>, through the
    /// action host; equal offsets place the caret. <paramref name="done"/> runs on the UI thread, once
    /// the node's text has the selection. False, and no <paramref name="done"/>, for anything but an
    /// enabled field, read-only or not: a password's, a terminal's and a canvas's text is only read.
    /// </summary>
    bool SetSelection(AtSpiAccessible node, int anchor, int caret, Action done);
}
