using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using Tmds.DBus.Protocol;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// Low-level marshalling helpers for the AT-SPI wire types that appear
/// everywhere in the protocol: the <c>(so)</c> object reference, the
/// variant-wrapped forms of it, and the <c>au</c> state bitfield.
/// </summary>
/// <remarks>
/// <see cref="MessageWriter"/> and <see cref="Reader"/> are ref structs that
/// carry mutable cursor state, so every helper takes them <c>ref</c> — a
/// by-value copy would write to a detached cursor and silently drop bytes.
/// </remarks>
[SupportedOSPlatform("linux")]
internal static class AtSpiMarshal
{
    /// <summary>Writes the body of an outgoing reply into a ref-struct writer.</summary>
    public delegate void BodyWriter(ref MessageWriter writer);

    /// <summary>
    /// Builds and sends a method reply with the given body signature. Pass an
    /// empty signature for a reply with no body.
    /// </summary>
    public static void Reply(MethodContext context, string signature, BodyWriter body)
    {
        // MessageWriter is a ref struct, so it cannot be a 'using' variable and
        // be passed by ref at the same time — dispose it by hand instead.
        var writer = context.CreateReplyWriter(signature.Length == 0 ? null! : signature);
        try
        {
            body(ref writer);
            context.Reply(writer.CreateMessage());
        }
        finally { writer.Dispose(); }
    }

    /// <summary>Writes a bare <c>(so)</c> object reference (bus name + path).</summary>
    public static void WriteObjectRef(ref MessageWriter writer, string busName, string path)
    {
        writer.WriteStructureStart();
        writer.WriteString(busName);
        writer.WriteObjectPath(path);
    }

    /// <summary>Writes the AT-SPI null reference (<c>""</c>, <c>/org/a11y/atspi/null</c>).</summary>
    public static void WriteNullRef(ref MessageWriter writer) =>
        WriteObjectRef(ref writer, "", AtSpiConstants.NullPath);

    /// <summary>Writes a <c>(so)</c> reference wrapped in a variant.</summary>
    public static void WriteVariantObjectRef(ref MessageWriter writer, string busName, string path)
    {
        writer.WriteSignature("(so)");
        WriteObjectRef(ref writer, busName, path);
    }

    /// <summary>Reads a <c>(so)</c> reference from a message body.</summary>
    public static (string BusName, string Path) ReadObjectRef(ref Reader reader)
    {
        reader.AlignStruct();
        string name = reader.ReadString();
        string path = reader.ReadObjectPathAsString();
        return (name, path);
    }

    /// <summary>
    /// Writes one AT-SPI cache item — the <c>((so)(so)(so)iiassusau)</c> struct
    /// of self-ref, app-ref, parent-ref, index-in-parent, child-count,
    /// interfaces, name, role, description, and state set. Shared by
    /// <c>Cache.GetItems</c> and the <c>Cache.AddAccessible</c> signal.
    /// </summary>
    public static void WriteCacheItem(ref MessageWriter writer, IAtSpiTree tree, AtSpiAccessible node)
    {
        writer.WriteStructureStart();
        WriteObjectRef(ref writer, tree.BusName, node.Path);
        WriteObjectRef(ref writer, tree.BusName, AtSpiConstants.RootPath);
        if (node.IsRoot)
            WriteObjectRef(ref writer, tree.Desktop.BusName, tree.Desktop.Path);
        else
            WriteObjectRef(ref writer, tree.BusName, node.ParentPath);
        writer.WriteInt32(node.IndexInParent);
        writer.WriteInt32(node.ChildCount);
        writer.WriteArray(node.Interfaces);
        writer.WriteString(node.Name);
        writer.WriteUInt32(node.Role);
        writer.WriteString(node.Description);
        WriteStateSet(ref writer, node);
    }

    /// <summary>
    /// Writes an accessible's state set as the AT-SPI <c>au</c> value: two
    /// uint32 words holding the 64-bit <c>AtspiStateType</c> bitfield.
    /// </summary>
    public static void WriteStateSet(ref MessageWriter writer, AtSpiAccessible node)
    {
        ulong bits = StateBits(node);
        writer.WriteArray(new[] { (uint)bits, (uint)(bits >> 32) });
    }

    /// <summary>An accessible's state set: one bit per <c>AtspiStateType</c>.</summary>
    internal static ulong StateBits(AtSpiAccessible node)
    {
        ulong bits = 0;
        void Set(int bit) => bits |= 1ul << bit;

        Set(AtSpiConstants.StateVisible);
        if (!node.Offscreen) Set(AtSpiConstants.StateShowing);
        if (node.Enabled)
        {
            Set(AtSpiConstants.StateEnabled);
            Set(AtSpiConstants.StateSensitive);
        }
        if (node.Focusable) Set(AtSpiConstants.StateFocusable);
        if (node.Focused) Set(AtSpiConstants.StateFocused);
        if (node.Selectable) Set(AtSpiConstants.StateSelectable);
        if (node.Selected) Set(AtSpiConstants.StateSelected);
        if (node.Toggled is { } toggled)
        {
            Set(AtSpiConstants.StateCheckable);
            if (toggled) Set(AtSpiConstants.StateChecked);
        }
        // Expandable says there is something to open, which is what makes a reader say
        // "collapsed" rather than nothing for a closed one.
        if (node.Expanded is { } expanded)
        {
            Set(AtSpiConstants.StateExpandable);
            if (expanded) Set(AtSpiConstants.StateExpanded);
        }
        if (node.Active) Set(AtSpiConstants.StateActive);
        var applied = node.Node;
        if (applied is { IsRequired: true }) Set(AtSpiConstants.StateRequired);
        // Both, as Chromium gives them: Orca takes a text that is not editable for a read-only one.
        if (applied is { IsReadOnly: true }) Set(AtSpiConstants.StateReadOnly);
        else if (applied is { Role: AccessibilityRole.TextInput }) Set(AtSpiConstants.StateEditable);
        if (applied?.Error is not null) Set(AtSpiConstants.StateInvalidEntry);
        // For a text that not every one of its role lets a user select in, as GTK's labels say it: a field's goes
        // without saying.
        if (applied is { TakesSelection: true, Role: not AccessibilityRole.TextInput }) Set(AtSpiConstants.StateSelectableText);
        return bits;
    }
}
