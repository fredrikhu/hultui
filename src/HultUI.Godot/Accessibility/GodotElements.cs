using HultUI.Core.Primitives;
using G = global::Godot;
using Flag = Godot.AccessibilityServer.AccessibilityFlags;
using GAction = Godot.AccessibilityServer.AccessibilityAction;
using Popup = Godot.AccessibilityServer.AccessibilityPopupType;
using Role = Godot.AccessibilityServer.AccessibilityRole;
using Server = Godot.AccessibilityServer;

namespace HultUI.Godot.Accessibility;

/// <summary>Godot's accessibility elements for a control, under those of a node in it.</summary>
/// <remarks>The node is <see cref="HultUIControlEvents"/>: Godot makes it a container, which readers do not stop at, and a
/// class derived from the control cannot take its notifications away. Elements of our own and not Godot's "sub-elements":
/// those stay in the order they were made in.</remarks>
internal sealed class GodotElements(G.Node host, Action acted) : IGodotElements
{
    public bool IsListening => host.IsInsideTree() && host.GetTree().IsAccessibilityEnabled();
    public bool ThroughAtSpi => OperatingSystem.IsLinux();

    public void FollowFocus() => acted();

    public void QueueUpdate() => host.QueueAccessibilityUpdate();

    public G.Rid Create(Role role) => Server.CreateElement(WindowId, role);

    /// <summary>The window whose reader has the control: a popup's are in the window it belongs to, as in Godot
    /// (Node::get_accessibility_element).</summary>
    private int WindowId
    {
        get
        {
            var window = host.GetWindow();
            while (IsPopup(window) && window.GetParent()?.GetWindow() is { } under) window = under;
            return window.GetWindowId();
        }
    }

    private static bool IsPopup(G.Window window) =>
        (window.GetFlag(G.Window.Flags.Popup) && window.GetFlag(G.Window.Flags.NoFocus)) || window.GetFlag(G.Window.Flags.MousePassthrough);

    public void Free(G.Rid element) => Server.FreeElement(element);

    public void TellTop(G.Rid top, float scale, List<G.Rid> children, bool changed)
    {
        var own = host.GetAccessibilityElement();
        // The node's name otherwise, which says nothing to a player.
        Server.UpdateSetName(own, "");
        Server.UpdateAddChild(own, top);
        if (!changed) return;
        Server.UpdateSetTransform(top, G.Transform2D.Identity.Scaled(new G.Vector2(scale, scale)));
        foreach (var child in children) Server.UpdateAddChild(top, child);
    }

    public void Tell(G.Rid element, GodotNode node, List<G.Rid> children, Action<GodotActions, GodotRequest> asked)
    {
        Server.UpdateSetRole(element, node.Role);
        // Also when it is empty: Godot remembers the last, and gives it to the element it begins anew here.
        Server.UpdateSetName(element, node.Name);
        if (node.Scroll != default) Server.UpdateSetTransform(element, new G.Transform2D(0, new G.Vector2(-node.Scroll.X, -node.Scroll.Y)));
        Server.UpdateSetBounds(element, ToGodot(node.Bounds));
        foreach (var child in children) Server.UpdateAddChild(element, child);

        if (node.Value.Length > 0) Server.UpdateSetValue(element, node.Value);
        if (node.Description.Length > 0) Server.UpdateSetDescription(element, node.Description);
        if (node.RoleWords.Length > 0) Server.UpdateSetRoleDescription(element, node.RoleWords);
        if (node.Language.Length > 0) Server.UpdateSetLanguage(element, node.Language);
        if (node.Shortcut.Length > 0) Server.UpdateSetShortcut(element, node.Shortcut);
        if (node.Checked is { } on) Server.UpdateSetChecked(element, on);
        if (node.Selected is { } chosen) Server.UpdateSetListItemSelected(element, chosen);
        if (node.Expanded is { } open) Server.UpdateSetListItemExpanded(element, open);
        if (node.SetSize >= 0) Server.UpdateSetListItemCount(element, node.SetSize);
        if (node.SetIndex >= 0) Server.UpdateSetListItemIndex(element, node.SetIndex);
        if (node.Range is { } range)
        {
            Server.UpdateSetNumValue(element, range.Value);
            Server.UpdateSetNumRange(element, range.Minimum, range.Maximum);
            Server.UpdateSetNumStep(element, range.Step);
            if (range.Jump > 0) Server.UpdateSetNumJump(element, range.Jump);
        }
        if (node.Live != Server.AccessibilityLiveMode.Off) Server.UpdateSetLive(element, node.Live);

        TellStates(element, node.States);
        TellActions(element, node.Actions, asked);
    }

    private static void TellStates(G.Rid element, GodotStates states)
    {
        if (states == GodotStates.None) return;
        if ((states & GodotStates.Disabled) != 0) Server.UpdateSetFlag(element, Flag.Disabled, true);
        if ((states & GodotStates.ReadOnly) != 0) Server.UpdateSetFlag(element, Flag.Readonly, true);
        if ((states & GodotStates.Required) != 0) Server.UpdateSetFlag(element, Flag.Required, true);
        if ((states & GodotStates.Modal) != 0) Server.UpdateSetFlag(element, Flag.Modal, true);
        if ((states & GodotStates.Multiselectable) != 0) Server.UpdateSetFlag(element, Flag.Multiselectable, true);
        if ((states & GodotStates.ClipsChildren) != 0) Server.UpdateSetFlag(element, Flag.ClipsChildren, true);
        if ((states & GodotStates.OpensList) != 0) Server.UpdateSetPopupType(element, Popup.List);
        if ((states & GodotStates.OpensMenu) != 0) Server.UpdateSetPopupType(element, Popup.Menu);
    }

    private static void TellActions(G.Rid element, GodotActions actions, Action<GodotActions, GodotRequest> asked)
    {
        for (int left = (int)actions; left != 0; left &= left - 1)
        {
            // Godot's callback does not say which action it is for.
            var action = (GodotActions)(left & -left);
            Server.UpdateAddAction(element, ToGodot(action), G.Callable.From<G.Variant>(with => asked(action, Read(with))));
        }
    }

    private static GAction ToGodot(GodotActions action) => action switch
    {
        GodotActions.Click => GAction.Click,
        GodotActions.Focus => GAction.Focus,
        GodotActions.Expand => GAction.Expand,
        GodotActions.Collapse => GAction.Collapse,
        GodotActions.Increment => GAction.Increment,
        GodotActions.Decrement => GAction.Decrement,
        GodotActions.SetValue => GAction.SetValue,
        GodotActions.SelectText => GAction.SetTextSelection,
        GodotActions.ScrollIntoView => GAction.ScrollIntoView,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    private static GodotRequest Read(G.Variant with)
    {
        switch (with.VariantType)
        {
            case G.Variant.Type.String: return new GodotRequest(Text: with.AsString());
            case G.Variant.Type.Float or G.Variant.Type.Int: return new GodotRequest(Number: with.AsDouble());
            case G.Variant.Type.Dictionary:
                var selection = with.AsGodotDictionary();
                return new GodotRequest(Selection: (selection["start_element"].AsRid(), selection["start_char"].AsInt32(),
                    selection["end_element"].AsRid(), selection["end_char"].AsInt32()));
            default: return default;
        }
    }

    // ──── text ────

    /// <summary>Godot tells where each character is from its own measure of the line, in its own font. What HultUI drew is
    /// as wide or not, so the line is stretched to it: a reader's box around a word is a little off, not a word off.</summary>
    public (G.Rid Element, float Width) AddLine(G.Rid field, int at, GodotTextLine line)
    {
        var server = G.TextServerManager.GetPrimaryInterface();
        var shaped = server.CreateShapedText();
        try
        {
            if (line.Text.Length > 0)
                server.ShapedTextAddString(shaped, line.Text, G.ThemeDB.FallbackFont.GetRids(), Math.Max(1, (long)(line.Box.Height * 0.75f)));
            float width = line.Text.Length > 0 ? server.ShapedTextGetSize(shaped).X : 0;
            var element = Server.CreateSubTextEditElements(field, shaped, line.Box.Height, at, isLastLine: !line.Breaks);
            Server.UpdateSetTransform(element, ToLine(width, line.Box));
            return (element, width);
        }
        finally
        {
            server.FreeRid(shaped);
        }
    }

    public void MoveLine(G.Rid element, float width, GodotTextLine line)
    {
        Server.UpdateSetBounds(element, new G.Rect2(0, 0, width, line.Box.Height));
        Server.UpdateSetTransform(element, ToLine(width, line.Box));
    }

    private static G.Transform2D ToLine(float width, Rect box) =>
        new(new G.Vector2(width > 0 && box.Width > 0 ? box.Width / width : 1, 0), new G.Vector2(0, 1), new G.Vector2(box.X, box.Y));

    public void Select(G.Rid field, G.Rid line, int at, G.Rid toLine, int to) => Server.UpdateSetTextSelection(field, line, at, toLine, to);

    private static G.Rect2 ToGodot(Rect box) => new(box.X, box.Y, box.Width, box.Height);
}
