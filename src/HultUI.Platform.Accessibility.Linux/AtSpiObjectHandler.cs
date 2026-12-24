using System.Runtime.Versioning;
using Tmds.DBus.Protocol;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// Answers every incoming method call on the <c>/org/a11y/atspi/accessible/*</c>
/// subtree. A single handler serves the whole tree (<see cref="HandlesChildPaths"/>
/// = true), dispatching by the request's object path against the current
/// <see cref="IAtSpiTree"/> snapshot — so nodes appear and disappear by
/// dictionary mutation, never by registering or tearing down bus objects.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class AtSpiObjectHandler : IPathMethodHandler
{
    private readonly IAtSpiTree _tree;

    public AtSpiObjectHandler(IAtSpiTree tree) => _tree = tree;

    public string Path => AtSpiConstants.AccessibleNamespace;
    public bool HandlesChildPaths => true;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var request = context.Request;
        string iface = request.InterfaceAsString ?? "";
        string member = request.MemberAsString ?? "";

        if (iface == AtSpiConstants.PeerInterface)
        {
            HandlePeer(context, member);
            return default;
        }

        if (iface == AtSpiConstants.IntrospectableInterface && member == "Introspect")
        {
            Reply(context, "s", (ref MessageWriter w) => w.WriteString(IntrospectXml));
            return default;
        }

        string path = request.PathAsString ?? "";
        var node = _tree.Find(path);
        if (node is null)
        {
            context.ReplyError("org.freedesktop.DBus.Error.UnknownObject", path);
            return default;
        }

        switch (iface)
        {
            case AtSpiConstants.PropertiesInterface: HandleProperties(context, member, node); break;
            case AtSpiConstants.AccessibleInterface: HandleAccessible(context, member, node); break;
            case AtSpiConstants.ComponentInterface: HandleComponent(context, member, node); break;
            case AtSpiConstants.ApplicationInterface: HandleApplication(context, member, node); break;
            case AtSpiConstants.ActionInterface: HandleAction(context, member, node); break;
            case AtSpiConstants.TextInterface: HandleText(context, member, node); break;
            default: context.ReplyUnknownMethodError(); break;
        }
        return default;
    }

    // ──────────────────────────────────────────── org.freedesktop.DBus.Peer

    private static void HandlePeer(MethodContext context, string member)
    {
        switch (member)
        {
            case "Ping":
                Reply(context, "", static (ref MessageWriter _) => { });
                break;
            case "GetMachineId":
                Reply(context, "s", static (ref MessageWriter w) => w.WriteString(MachineId));
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
    }

    // ────────────────────────────────────── org.freedesktop.DBus.Properties

    private void HandleProperties(MethodContext context, string member, AtSpiAccessible node)
    {
        switch (member)
        {
            case "Get":
            {
                var reader = context.Request.GetBodyReader();
                string iface = reader.ReadString();
                string prop = reader.ReadString();
                Reply(context, "v", (ref MessageWriter w) => WritePropertyVariant(ref w, iface, prop, node));
                break;
            }
            case "GetAll":
            {
                var reader = context.Request.GetBodyReader();
                string iface = reader.ReadString();
                Reply(context, "a{sv}", (ref MessageWriter w) => WriteAllProperties(ref w, iface, node));
                break;
            }
            case "Set":
            {
                var reader = context.Request.GetBodyReader();
                string iface = reader.ReadString();
                string prop = reader.ReadString();
                if (iface == AtSpiConstants.ApplicationInterface && prop == "Id")
                {
                    reader.ReadSignature(); // variant signature "i"
                    _tree.ApplicationId = reader.ReadInt32();
                }
                else if (iface == AtSpiConstants.ValueInterface && prop == "CurrentValue" && node.Range is not null)
                {
                    reader.ReadSignature(); // variant signature "d"
                    _tree.SetCurrentValue(node, reader.ReadDouble());
                }
                Reply(context, "", static (ref MessageWriter _) => { });
                break;
            }
            default:
                context.ReplyUnknownMethodError();
                break;
        }
    }

    private void WritePropertyVariant(ref MessageWriter w, string iface, string prop, AtSpiAccessible node)
    {
        if (iface == AtSpiConstants.AccessibleInterface)
        {
            switch (prop)
            {
                case "Name": w.WriteVariantString(node.Name); return;
                case "Description": w.WriteVariantString(node.Description); return;
                case "HelpText": w.WriteVariantString(""); return;
                case "Locale": w.WriteVariantString(AtSpiAccessible.LocaleOf(node.Language)); return;
                case "AccessibleId": w.WriteVariantString(""); return;
                case "ChildCount": w.WriteVariantInt32(node.ChildCount); return;
                case "Parent":
                    if (node.IsRoot)
                        AtSpiMarshal.WriteVariantObjectRef(ref w, _tree.Desktop.BusName, _tree.Desktop.Path);
                    else
                        AtSpiMarshal.WriteVariantObjectRef(ref w, _tree.BusName, node.ParentPath);
                    return;
            }
        }
        else if (iface == AtSpiConstants.ApplicationInterface)
        {
            switch (prop)
            {
                case "ToolkitName": w.WriteVariantString("HultUI"); return;
                case "Version": w.WriteVariantString(FrameworkVersion); return;
                case "AtspiVersion": w.WriteVariantString("2.1"); return;
                case "Id": w.WriteVariantInt32(_tree.ApplicationId); return;
            }
        }
        else if (iface == AtSpiConstants.ActionInterface && prop is "NActions" or "NbActions")
        {
            w.WriteVariantInt32(node.HasAction ? 1 : 0);
            return;
        }
        else if (iface == AtSpiConstants.TextInterface && prop is "CharacterCount" or "CaretOffset")
        {
            var text = node.CurrentText;
            w.WriteVariantInt32(text is null ? 0 : prop == "CharacterCount" ? AtSpiText.CharacterCount(text) : AtSpiText.CaretOffset(text));
            return;
        }
        else if (iface == AtSpiConstants.ValueInterface && node.Range is { } range)
        {
            switch (prop)
            {
                case "MinimumValue": WriteVariantDouble(ref w, range.Minimum); return;
                case "MaximumValue": WriteVariantDouble(ref w, range.Maximum); return;
                case "MinimumIncrement": WriteVariantDouble(ref w, range.SmallChange); return;
                case "CurrentValue": WriteVariantDouble(ref w, range.Value); return;
                case "Text": w.WriteVariantString(""); return;
            }
        }

        // Unknown property — an empty string keeps the reply well-formed.
        w.WriteVariantString("");
    }

    private void WriteAllProperties(ref MessageWriter w, string iface, AtSpiAccessible node)
    {
        var dict = w.WriteDictionaryStart();
        if (iface == AtSpiConstants.AccessibleInterface)
        {
            WriteStringEntry(ref w, "Name", node.Name);
            WriteStringEntry(ref w, "Description", node.Description);
            WriteStringEntry(ref w, "Locale", AtSpiAccessible.LocaleOf(node.Language));
            WriteStringEntry(ref w, "AccessibleId", "");
            WriteInt32Entry(ref w, "ChildCount", node.ChildCount);
            w.WriteDictionaryEntryStart();
            w.WriteString("Parent");
            if (node.IsRoot)
                AtSpiMarshal.WriteVariantObjectRef(ref w, _tree.Desktop.BusName, _tree.Desktop.Path);
            else
                AtSpiMarshal.WriteVariantObjectRef(ref w, _tree.BusName, node.ParentPath);
        }
        else if (iface == AtSpiConstants.ApplicationInterface)
        {
            WriteStringEntry(ref w, "ToolkitName", "HultUI");
            WriteStringEntry(ref w, "Version", FrameworkVersion);
            WriteStringEntry(ref w, "AtspiVersion", "2.1");
            WriteInt32Entry(ref w, "Id", _tree.ApplicationId);
        }
        else if (iface == AtSpiConstants.TextInterface && node.CurrentText is { } text)
        {
            WriteInt32Entry(ref w, "CharacterCount", AtSpiText.CharacterCount(text));
            WriteInt32Entry(ref w, "CaretOffset", AtSpiText.CaretOffset(text));
        }
        else if (iface == AtSpiConstants.ValueInterface && node.Range is { } range)
        {
            WriteDoubleEntry(ref w, "MinimumValue", range.Minimum);
            WriteDoubleEntry(ref w, "MaximumValue", range.Maximum);
            WriteDoubleEntry(ref w, "MinimumIncrement", range.SmallChange);
            WriteDoubleEntry(ref w, "CurrentValue", range.Value);
            WriteStringEntry(ref w, "Text", "");
        }
        w.WriteDictionaryEnd(dict);
    }

    private static void WriteVariantDouble(ref MessageWriter w, double value)
    {
        w.WriteSignature("d");
        w.WriteDouble(value);
    }

    private static void WriteDoubleEntry(ref MessageWriter w, string key, double value)
    {
        w.WriteDictionaryEntryStart();
        w.WriteString(key);
        WriteVariantDouble(ref w, value);
    }

    private static void WriteStringEntry(ref MessageWriter w, string key, string value)
    {
        w.WriteDictionaryEntryStart();
        w.WriteString(key);
        w.WriteVariantString(value);
    }

    private static void WriteInt32Entry(ref MessageWriter w, string key, int value)
    {
        w.WriteDictionaryEntryStart();
        w.WriteString(key);
        w.WriteVariantInt32(value);
    }

    // ─────────────────────────────────────────── org.a11y.atspi.Accessible

    private void HandleAccessible(MethodContext context, string member, AtSpiAccessible node)
    {
        switch (member)
        {
            case "GetChildAtIndex":
            {
                var reader = context.Request.GetBodyReader();
                int index = reader.ReadInt32();
                // An item of a list served on demand is made here, the first time it is asked for.
                string? childPath = node.ChildPathAt(index);
                Reply(context, "(so)", (ref MessageWriter w) =>
                {
                    if (childPath is null) AtSpiMarshal.WriteNullRef(ref w);
                    else AtSpiMarshal.WriteObjectRef(ref w, _tree.BusName, childPath);
                });
                break;
            }
            case "GetChildren":
                Reply(context, "a(so)", (ref MessageWriter w) =>
                {
                    var arr = w.WriteArrayStart(DBusType.Struct);
                    if (node.Served is { } served)
                    {
                        // Every item's path, made as it is written, no object for any: a client that
                        // asks for all of a long list's children gets them, and may hold any.
                        served.HandedOutAll();
                        for (int i = 0, count = served.Count; i < count; i++)
                            AtSpiMarshal.WriteObjectRef(ref w, _tree.BusName, served.PathOf(i));
                    }
                    else
                        foreach (var childPath in node.ChildPaths)
                            AtSpiMarshal.WriteObjectRef(ref w, _tree.BusName, childPath);
                    w.WriteArrayEnd(arr);
                });
                break;
            case "GetIndexInParent":
                Reply(context, "i", (ref MessageWriter w) => w.WriteInt32(node.IndexInParent));
                break;
            case "GetRole":
                Reply(context, "u", (ref MessageWriter w) => w.WriteUInt32(node.Role));
                break;
            // English for both: a client's library translates the standard roles itself, by GetRole.
            case "GetRoleName":
            case "GetLocalizedRoleName":
                Reply(context, "s", (ref MessageWriter w) => w.WriteString(AtSpiConstants.RoleName(node.Role)));
                break;
            case "GetState":
                Reply(context, "au", (ref MessageWriter w) => AtSpiMarshal.WriteStateSet(ref w, node));
                break;
            case "GetAttributes":
                string? level = node.Node is { } applied ? AtSpiAccessible.LevelOf(applied) : null;
                Reply(context, "a{ss}", (ref MessageWriter w) => WriteAttributes(ref w, (AtSpiConstants.AttributeLevel, level)));
                break;
            case "GetApplication":
                Reply(context, "(so)", (ref MessageWriter w) =>
                    AtSpiMarshal.WriteObjectRef(ref w, _tree.BusName, AtSpiConstants.RootPath));
                break;
            case "GetInterfaces":
                Reply(context, "as", (ref MessageWriter w) => w.WriteArray(node.Interfaces));
                break;
            case "GetRelationSet":
                // Only to an object there is: a label may be hidden from readers.
                var relation = node.Node is { } related ? AtSpiAccessible.RelationOf(related) : null;
                string? target = relation is { } r && _tree.Find(AtSpiAccessible.PathFor(r.Target)) is { } other ? other.Path : null;
                Reply(context, "a(ua(so))", (ref MessageWriter w) =>
                {
                    var arr = w.WriteArrayStart(DBusType.Struct);
                    if (target is not null)
                    {
                        w.WriteStructureStart();
                        w.WriteUInt32(relation!.Value.Type);
                        var targets = w.WriteArrayStart(DBusType.Struct);
                        AtSpiMarshal.WriteObjectRef(ref w, _tree.BusName, target);
                        w.WriteArrayEnd(targets);
                    }
                    w.WriteArrayEnd(arr);
                });
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
    }

    // ──────────────────────────────────────────── org.a11y.atspi.Component

    private void HandleComponent(MethodContext context, string member, AtSpiAccessible node)
    {
        // Bounds are stored in device pixels (layout × display scale). The
        // coordType arg (SCREEN vs WINDOW) is ignored: under Wayland a client has
        // no reliable window screen origin, so both resolve to window-relative
        // pixels. On X11 the screen offset could be added when it lands.
        switch (member)
        {
            case "GetExtents":
            {
                var box = node.Box;   // once: the UI thread may move the node meanwhile
                Reply(context, "(iiii)", (ref MessageWriter w) =>
                {
                    w.WriteStructureStart();
                    w.WriteInt32(box.X);
                    w.WriteInt32(box.Y);
                    w.WriteInt32(box.Width);
                    w.WriteInt32(box.Height);
                });
                break;
            }
            case "GetPosition":
            {
                var box = node.Box;
                Reply(context, "ii", (ref MessageWriter w) =>
                {
                    w.WriteInt32(box.X);
                    w.WriteInt32(box.Y);
                });
                break;
            }
            case "GetSize":
            {
                var box = node.Box;
                Reply(context, "ii", (ref MessageWriter w) =>
                {
                    w.WriteInt32(box.Width);
                    w.WriteInt32(box.Height);
                });
                break;
            }
            case "GetLayer":
                Reply(context, "u", static (ref MessageWriter w) => w.WriteUInt32(AtSpiConstants.LayerWidget));
                break;
            case "GetMDIZOrder":
                Reply(context, "n", static (ref MessageWriter w) => w.WriteInt16(0));
                break;
            case "GetAlpha":
                Reply(context, "d", static (ref MessageWriter w) => w.WriteDouble(1.0));
                break;
            case "Contains":
            {
                var reader = context.Request.GetBodyReader();
                int x = reader.ReadInt32();
                int y = reader.ReadInt32();
                var box = node.Box;
                bool inside = x >= box.X && x < box.X + box.Width &&
                              y >= box.Y && y < box.Y + box.Height;
                Reply(context, "b", (ref MessageWriter w) => w.WriteBool(inside));
                break;
            }
            case "GetAccessibleAtPoint":
                Reply(context, "(so)", static (ref MessageWriter w) => AtSpiMarshal.WriteNullRef(ref w));
                break;
            case "GrabFocus":
                bool focused = _tree.GrabFocus(node);
                Reply(context, "b", (ref MessageWriter w) => w.WriteBool(focused));
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
    }

    // ────────────────────────────────────────── org.a11y.atspi.Application

    private void HandleApplication(MethodContext context, string member, AtSpiAccessible node)
    {
        _ = node;
        switch (member)
        {
            case "GetLocale":
                Reply(context, "s", static (ref MessageWriter w) => w.WriteString(AtSpiAccessible.LocaleOf(null)));
                break;
            case "RegisterEventListener":
            case "DeregisterEventListener":
                // We always emit; there is nothing to gate, so accept and ignore.
                Reply(context, "", static (ref MessageWriter _) => { });
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
    }

    // ─────────────────────────────────────────────── org.a11y.atspi.Action

    private void HandleAction(MethodContext context, string member, AtSpiAccessible node)
    {
        switch (member)
        {
            case "GetName":
                Reply(context, "s", (ref MessageWriter w) => w.WriteString(node.ActionName));
                break;
            case "GetLocalizedName":
                Reply(context, "s", (ref MessageWriter w) => w.WriteString(node.LocalizedActionName));
                break;
            case "GetDescription":
            case "GetKeyBinding":
                Reply(context, "s", static (ref MessageWriter w) => w.WriteString(""));
                break;
            case "GetActions":
                Reply(context, "a(sss)", (ref MessageWriter w) =>
                {
                    var arr = w.WriteArrayStart(DBusType.Struct);
                    if (node.HasAction)
                    {
                        w.WriteStructureStart();
                        w.WriteString(node.LocalizedActionName);   // as the interface has it
                        w.WriteString("");
                        w.WriteString("");
                    }
                    w.WriteArrayEnd(arr);
                });
                break;
            case "DoAction":
                bool performed = _tree.DoAction(node);
                Reply(context, "b", (ref MessageWriter w) => w.WriteBool(performed));
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
    }

    /// <summary>A dictionary of those of the attributes that have a value.</summary>
    private static void WriteAttributes(ref MessageWriter w, params ReadOnlySpan<(string Name, string? Value)> all)
    {
        var attributes = w.WriteDictionaryStart();
        foreach (var (name, value) in all)
        {
            if (value is null) continue;
            w.WriteDictionaryEntryStart();
            w.WriteString(name);
            w.WriteString(value);
        }
        w.WriteDictionaryEnd(attributes);
    }

    // ───────────────────────────────────────────────── org.a11y.atspi.Text

    private void HandleText(MethodContext context, string member, AtSpiAccessible node)
    {
        var text = node.CurrentText;
        if (text is null)
        {
            context.ReplyUnknownMethodError();
            return;
        }
        var reader = context.Request.GetBodyReader();
        switch (member)
        {
            case "GetText":
            {
                int start = reader.ReadInt32(), end = reader.ReadInt32();
                string s = AtSpiText.GetText(text, start, end);
                Reply(context, "s", (ref MessageWriter w) => w.WriteString(s));
                break;
            }
            case "GetStringAtOffset":
            {
                int offset = reader.ReadInt32();
                uint granularity = reader.ReadUInt32();
                var r = AtSpiText.GetStringAtOffset(text, offset, granularity);
                ReplyStringRange(context, r);
                break;
            }
            case "GetTextAtOffset":
            case "GetTextBeforeOffset":
            case "GetTextAfterOffset":
            {
                int offset = reader.ReadInt32();
                uint boundary = reader.ReadUInt32();
                int relative = member == "GetTextBeforeOffset" ? -1 : member == "GetTextAfterOffset" ? 1 : 0;
                ReplyStringRange(context, AtSpiText.GetTextRelative(text, offset, boundary, relative));
                break;
            }
            case "GetCharacterAtOffset":
            {
                int c = AtSpiText.GetCharacterAtOffset(text, reader.ReadInt32());
                Reply(context, "i", (ref MessageWriter w) => w.WriteInt32(c));
                break;
            }
            case "GetCharacterExtents":
            {
                int offset = reader.ReadInt32();
                ReplyBox(context, AtSpiText.GetCharacterExtents(text, offset, node.Scale));
                break;
            }
            case "GetRangeExtents":
            {
                int start = reader.ReadInt32(), end = reader.ReadInt32();
                ReplyBox(context, AtSpiText.GetRangeExtents(text, start, end, node.Scale));
                break;
            }
            case "GetOffsetAtPoint":
            {
                int x = reader.ReadInt32(), y = reader.ReadInt32();
                int offset = AtSpiText.GetOffsetAtPoint(text, x, y, node.Scale);
                Reply(context, "i", (ref MessageWriter w) => w.WriteInt32(offset));
                break;
            }
            case "GetNSelections":
            {
                int n = AtSpiText.SelectionCount(text);
                Reply(context, "i", (ref MessageWriter w) => w.WriteInt32(n));
                break;
            }
            case "GetSelection":
            {
                var (start, end) = AtSpiText.GetSelection(text, reader.ReadInt32());
                Reply(context, "ii", (ref MessageWriter w) => { w.WriteInt32(start); w.WriteInt32(end); });
                break;
            }
            case "GetAttributes":
            case "GetAttributeRun":
            {
                var (style, start, end) = AtSpiText.GetStyleRun(text, reader.ReadInt32());
                Reply(context, "a{ss}ii", (ref MessageWriter w) =>
                {
                    // Not the app's language: the user may have written the text.
                    WriteAttributes(ref w, (AtSpiConstants.AttributeParagraphStyle, style), (AtSpiConstants.AttributeLanguage, node.Language));
                    w.WriteInt32(start);
                    w.WriteInt32(end);
                });
                break;
            }
            case "GetDefaultAttributes":
            case "GetDefaultAttributeSet":
                Reply(context, "a{ss}", static (ref MessageWriter w) =>
                {
                    var d = w.WriteDictionaryStart();
                    w.WriteDictionaryEnd(d);
                });
                break;
            case "GetAttributeValue":
            {
                int offset = reader.ReadInt32();
                string? value = reader.ReadString() switch
                {
                    AtSpiConstants.AttributeParagraphStyle => AtSpiText.GetStyleRun(text, offset).Style,
                    AtSpiConstants.AttributeLanguage => node.Language,
                    _ => null,
                };
                Reply(context, "s", (ref MessageWriter w) => w.WriteString(value ?? ""));
                break;
            }
            case "GetBoundedRanges":
                Reply(context, "a(iisv)", static (ref MessageWriter w) =>
                {
                    var arr = w.WriteArrayStart(DBusType.Struct);
                    w.WriteArrayEnd(arr);
                });
                break;
            case "SetCaretOffset":
                Select(context, node, AtSpiText.SetCaretOffset(text, reader.ReadInt32()));
                break;
            case "AddSelection":
            {
                int start = reader.ReadInt32(), end = reader.ReadInt32();
                Select(context, node, AtSpiText.AddSelection(text, start, end));
                break;
            }
            case "SetSelection":
            {
                int index = reader.ReadInt32(), start = reader.ReadInt32(), end = reader.ReadInt32();
                Select(context, node, AtSpiText.SetSelection(text, index, start, end));
                break;
            }
            case "RemoveSelection":
                Select(context, node, AtSpiText.RemoveSelection(text, reader.ReadInt32()));
                break;
            case "ScrollSubstringTo":
            case "ScrollSubstringToPoint":
                // Not offered.
                Reply(context, "b", static (ref MessageWriter w) => w.WriteBool(false));
                break;
            default:
                context.ReplyUnknownMethodError();
                break;
        }
    }

    /// <summary>
    /// Selects from the anchor to the caret in the node's text, and answers whether it was taken; no
    /// range is refused. The answer waits until the UI thread has selected, as GTK's does: Orca
    /// reads the text back at once (it copies the selection it made, and says where it put the caret).
    /// The bus thread does not wait.
    /// </summary>
    private void Select(MethodContext context, AtSpiAccessible node, (int Anchor, int Caret)? range)
    {
        context.DisposesAsynchronously = true;
        if (range is not { } r || !_tree.SetSelection(node, r.Anchor, r.Caret, done: () => Answer(true))) Answer(false);

        void Answer(bool taken)
        {
            using (context) Reply(context, "b", (ref MessageWriter w) => w.WriteBool(taken));
        }
    }

    private static void ReplyStringRange(MethodContext context, (string Text, int Start, int End) r) =>
        Reply(context, "sii", (ref MessageWriter w) =>
        {
            w.WriteString(r.Text);
            w.WriteInt32(r.Start);
            w.WriteInt32(r.End);
        });

    private static void ReplyBox(MethodContext context, (int X, int Y, int Width, int Height) box) =>
        Reply(context, "iiii", (ref MessageWriter w) =>
        {
            w.WriteInt32(box.X);
            w.WriteInt32(box.Y);
            w.WriteInt32(box.Width);
            w.WriteInt32(box.Height);
        });

    // ──────────────────────────────────────────────────────────── helpers

    private static void Reply(MethodContext context, string signature, AtSpiMarshal.BodyWriter writeBody) =>
        AtSpiMarshal.Reply(context, signature, writeBody);

    private static readonly string FrameworkVersion =
        typeof(AtSpiObjectHandler).Assembly.GetName().Version?.ToString() ?? "1.0";

    private static readonly string MachineId = ReadMachineId();

    private static string ReadMachineId()
    {
        foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
        {
            try
            {
                if (File.Exists(path)) return File.ReadAllText(path).Trim();
            }
            catch { /* fall through */ }
        }
        return new string('0', 32);
    }

    private const string IntrospectXml =
        "<!DOCTYPE node PUBLIC \"-//freedesktop//DTD D-BUS Object Introspection 1.0//EN\" " +
        "\"http://www.freedesktop.org/standards/dbus/1.0/introspect.dtd\">\n" +
        "<node>\n" +
        "  <interface name=\"org.a11y.atspi.Accessible\"/>\n" +
        "  <interface name=\"org.a11y.atspi.Component\"/>\n" +
        "  <interface name=\"org.a11y.atspi.Text\"/>\n" +
        "  <interface name=\"org.a11y.atspi.Value\"/>\n" +
        "</node>";
}
