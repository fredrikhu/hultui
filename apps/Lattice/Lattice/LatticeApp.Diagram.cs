using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Diagrams;
using HultUI.Icons;
using Lattice.Core;
using Lattice.Core.Views;
using Text = HultUI.Core.Builders.Text;

namespace Lattice;

public sealed partial class LatticeApp
{
    /// <summary>How many references each way the details list before "and N more".</summary>
    internal const int DetailsReferences = 12;

    private Element DiagramPane(Theme theme)
    {
        var pane = Flex.Column(gap: 0).MinHeight(0).AutomationId("lattice-diagram-pane");
        if (_diagram.Nodes.Count == 0)
        {
            var empty = Flex.Column(gap: 8).FlexGrow(1)
                .AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center).Padding(24);
            empty.AddChild(Text.New(Graph.Assemblies.Count == 0 ? "No assemblies were read" : "Nothing is included")
                .FontSize(16f).FontWeight(FontWeight.SemiBold));
            empty.AddChild(Text.New(Graph.Assemblies.Count == 0
                    ? "Build the solution, then read it again, or ask MSBuild where its projects build."
                    : "Tick what to draw in the tree.")
                .TextColor(theme.Secondary));
            pane.AddChild(empty);
            return pane;
        }

        pane.AddChild(DrillBar(theme));
        var surface = HultUI.Diagrams.Diagram.Surface(_diagram)
            .Node(NodeCard)
            .Container(FrameTitle)
            .EdgeStyle(e => e.Tag is RefKind k && (k & ~(RefKind.Inherits | RefKind.Implements)) == 0 ? EdgeLook.Dashed : EdgeLook.Solid)
            .EdgeDescription(e => e.Tag is RefKind k ? KindsText(k) : null)
            .Selected(_selected)
            .OnSelect(n => Select(n.Id))
            .OnToggle(Toggle)
            .OnDrill(DrillInto)
            .OnDrillOut(DrillOut)
            .DrillPath(_drill)
            .ReducedMotion(_settings.Data.ReducedMotion ? true : null)   // off: as the desktop says
            // What is placed afresh (something included or left out) is fitted again; a collapse or
            // an expand moves in place, and the camera shows what it became.
            .FitOnReshape()
            .FlexGrow(1)
            .MinHeight(0)
            .AutomationId("lattice-diagram");
        surface.AccessibleName = "Diagram";
        surface.WithRef(_surfaceRef);
        pane.AddChild(surface);
        return pane;
    }

    /// <summary>A node: its kind's mark and name; a collapsed container says how many types it
    /// holds, and a double click opens it in place, or, outside a drilled view, drills into it.
    /// What lies outside a drilled view is drawn faint, as external assemblies are.</summary>
    private Element NodeCard(DiagramNode node)
    {
        var theme = _app.Theme;
        var n = (ViewNode)node.Data!;
        bool faint = n.Kind == ViewItemKind.External || n.Outside;
        var card = Flex.Row(gap: 6).AlignItems(AlignItems.Center)
            .Padding(new Thickness(5, 9))
            .CornerRadius(6)
            .Border(new Thickness(1), faint ? theme.Border with { A = 120 } : theme.Border)
            .Background(faint ? theme.Background : theme.Surface);
        // From the node, not the window: the surface may still be drawing a view the window has left.
        string outside = n.OutsideOf is { } drilled ? $", outside {NameOf(drilled)}" : "";
        card.Tooltip(n.Type is { } t ? $"{t.FullName} ({TypeKindName(t)}, {t.Assembly}{outside})" : $"{n.FullName} ({Describe(n)}{outside})");

        card.AddChild(Phosphor.Draw(n.Kind switch
        {
            ViewItemKind.Assembly => "package",
            ViewItemKind.Namespace => "folders",
            ViewItemKind.External => "share-network",
            ViewItemKind.Others => "dots-three",
            _ => "cube",
        }, 14f, n.Kind == ViewItemKind.Type ? KindColor(n.Type!, theme) : theme.Primary));
        var label = Text.New(n.Label).MaxLines(1).FontSize(13f).TextColor(faint ? theme.Secondary : theme.TextColor);
        if (n.Type is { IsPublic: false }) label.Italic();
        if (n.Kind is ViewItemKind.Namespace or ViewItemKind.Assembly) label.FontWeight(FontWeight.SemiBold);
        card.AddChild(label);
        if (n.Kind is not (ViewItemKind.Type or ViewItemKind.Others))
            card.AddChild(Text.New(n.TypeCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
                .FontSize(11f).TextColor(theme.Secondary).MaxLines(1));
        if (n.Kind is ViewItemKind.Namespace or ViewItemKind.Assembly)
            card.On<DoubleClickEvent>(e =>
            {
                if (n.Outside) DrillInto(n.Id);
                else SetCollapsed(n.Id, false);
                e.Handled = true;
            });
        card.AccessibleName = $"{n.Label}, {Describe(n)}{outside}";
        return card;
    }

    /// <summary>A frame's title: its mark, its name, and buttons that drill into it and collapse
    /// it into one node. The frame drilled into, and the ones around it, have neither.</summary>
    private Element FrameTitle(DiagramContainer container)
    {
        var theme = _app.Theme;
        var c = (ViewContainer)container.Data!;
        var row = Flex.Row(gap: 5).AlignItems(AlignItems.Center).Padding(new Thickness(1, 2));
        row.AddChild(Phosphor.Draw(c.Kind == ViewItemKind.Assembly ? "package" : "folders", 13f, theme.Primary));
        row.AddChild(Text.New(c.Title).FontSize(12f).FontWeight(FontWeight.SemiBold).MaxLines(1));
        row.Tooltip(c.FullName);
        if (c.Around) return row;
        var drill = Button.New(ButtonVariant.Ghost)
            .OnClick(e => { DrillInto(c.Id); e.Handled = true; })
            .AutomationId("lattice-drill");
        drill.AddChild(Phosphor.Draw("magnifying-glass-plus", 12f, theme.Secondary));
        drill.Box.Padding = new Thickness(2);
        drill.Tooltip($"Show {c.FullName} on its own, with what it references around it (Enter)");
        drill.AccessibleName = $"Drill into {c.Title}";
        row.AddChild(drill);
        var collapse = Button.New(ButtonVariant.Ghost)
            .OnClick(e => { SetCollapsed(c.Id, true); e.Handled = true; })
            .AutomationId("lattice-collapse");
        collapse.AddChild(Phosphor.Draw("arrows-in", 12f, theme.Secondary));
        collapse.Box.Padding = new Thickness(2);
        collapse.Tooltip($"Collapse {c.FullName} into one node");
        collapse.AccessibleName = $"Collapse {c.Title}";
        row.AddChild(collapse);
        return row;
    }

    /// <summary>A type's mark: classes in the theme's colour, interfaces teal, structs and enums
    /// amber, delegates red; lighter shades on a dark background.</summary>
    internal static Color KindColor(TypeNode t, Theme theme)
    {
        bool dark = (0.2126 * theme.Background.R + 0.7152 * theme.Background.G + 0.0722 * theme.Background.B) / 255 < 0.4;
        return t.Kind switch
        {
            TypeKind.Interface => dark ? new Color(45, 212, 191) : new Color(13, 148, 136),
            TypeKind.Struct or TypeKind.Enum => dark ? new Color(251, 191, 36) : new Color(217, 119, 6),
            TypeKind.Delegate => theme.Danger,
            _ => theme.Primary,
        };
    }

    internal static string Describe(ViewNode n) => n.Kind switch
    {
        ViewItemKind.Type => n.Type is { } t ? (t.IsPublic ? "" : "internal ") + TypeKindName(t) : "type",
        ViewItemKind.Namespace => $"namespace, {Count(n.TypeCount, "type", "types")}",
        ViewItemKind.Assembly => $"assembly, {Count(n.TypeCount, "type", "types")}",
        ViewItemKind.Others => $"the rest outside, summed: {Count(n.TypeCount, "type", "types")}",
        _ => $"external assembly, {Count(n.TypeCount, "type", "types")} used",
    };

    /// <summary>The kinds of reference an edge stands for, in words.</summary>
    internal static string KindsText(RefKind kinds)
    {
        var words = new List<string>();
        void Add(RefKind k, string w) { if ((kinds & k) != 0) words.Add(w); }
        Add(RefKind.Inherits, "inherits");
        Add(RefKind.Implements, "implements");
        Add(RefKind.Field, "fields");
        Add(RefKind.Signature, "signatures");
        Add(RefKind.Attribute, "attributes");
        Add(RefKind.Calls, "calls");
        Add(RefKind.Creates, "creates");
        Add(RefKind.Uses, "uses");
        return string.Join(", ", words);
    }

    // ── Details ──────────────────────────────────────────────────────────

    private Element Details(Theme theme)
    {
        var scroll = ScrollView.Vertical().MinHeight(0)
            .Background(theme.Surface)
            .Border(new Thickness(0, 0, 0, 1), theme.Border)
            .AutomationId("lattice-details");
        var column = Flex.Column(gap: 10).Padding(new Thickness(12, 14));
        scroll.AddChild(column);

        var node = _selected is null ? null : Lattice.Nodes.FirstOrDefault(n => n.Id == _selected);
        if (node is null)
        {
            column.AddChild(Text.New("Nothing selected").FontWeight(FontWeight.SemiBold));
            column.AddChild(Text.New(
                    "Click a node to see its references. Double-click a collapsed namespace or assembly to open it, " +
                    "and a frame to show it on its own; the buttons on a frame's title do the same and collapse it. " +
                    "In the diagram, arrows move between nodes, Space opens or collapses, Enter drills in and Backspace " +
                    "backs out. Shift and an arrow go through a node's references one at a time, and Enter then follows " +
                    "one to its other end. Drag to pan, Ctrl+wheel to zoom, 0 to fit, or use the buttons in the corner.")
                .TextColor(theme.Secondary));
            return scroll;
        }

        var head = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        head.AddChild(Text.New(node.Label).FontSize(15f).FontWeight(FontWeight.SemiBold).FlexShrink(1).MinWidth(0)
            .AutomationId("lattice-details-name"));
        column.AddChild(head);
        column.AddChild(Text.New(Describe(node)).TextColor(theme.Secondary));
        column.AddChild(Text.New(node.FullName).FontSize(12f).TextColor(theme.Secondary));
        if (node.Type is { } type)
            column.AddChild(Text.New($"In {type.Assembly}").FontSize(12f).TextColor(theme.Secondary));
        if (node.OutsideOf is { } drilled)
            column.AddChild(Text.New($"Outside {NameOf(drilled)}").FontSize(12f).TextColor(theme.Secondary)
                .AutomationId("lattice-details-outside"));

        var actions = Flex.Row(gap: 6).FlexWrap(FlexWrap.Wrap);
        if (node.Kind is ViewItemKind.Namespace or ViewItemKind.Assembly)
        {
            if (!node.Outside)
                actions.AddChild(Action("Expand", "arrows-out", () => SetCollapsed(node.Id, false), "lattice-expand", theme));
            actions.AddChild(Action("Drill in", "magnifying-glass-plus", () => DrillInto(node.Id), "lattice-drill-in", theme));
        }
        if (node.Container is { } around && !IsAround(around) && Lattice.Containers.FirstOrDefault(c => c.Id == around) is { } frame)
            actions.AddChild(Action($"Collapse {frame.Title}", "arrows-in", () => SetCollapsed(frame.Id, true), "lattice-collapse-around", theme));
        if (node.Kind != ViewItemKind.Others)
            actions.AddChild(Action("Leave out", "eye-slash", () => SetIncluded(node.Id, false), "lattice-leave-out", theme));
        column.AddChild(actions);

        var lattice = Lattice;
        var byId = lattice.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        References("Uses", lattice.Edges.Where(e => e.From == node.Id).Select(e => (byId[e.To], e)), "lattice-uses");
        References("Used by", lattice.Edges.Where(e => e.To == node.Id).Select(e => (byId[e.From], e)), "lattice-used-by");
        return scroll;

        void References(string title, IEnumerable<(ViewNode Other, ViewEdge Edge)> refs, string id)
        {
            var list = refs.OrderByDescending(r => r.Edge.Count).ThenBy(r => r.Other.Label, StringComparer.OrdinalIgnoreCase).ToList();
            var section = Flex.Column(gap: 4).AutomationId(id);
            section.AddChild(Text.New(list.Count == 0 ? $"{title}: nothing shown" : $"{title} ({list.Count})")
                .FontSize(11f).FontWeight(FontWeight.SemiBold).TextColor(theme.Secondary).Padding(new Thickness(6, 0, 0, 0)));
            foreach (var (other, edge) in list.Take(DetailsReferences))
            {
                var b = Button.New(ButtonVariant.Ghost).OnClick(_ => Select(other.Id))
                    .JustifyContent(JustifyContent.FlexStart).AlignItems(AlignItems.Stretch);
                var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center).FlexGrow(1).MinWidth(0);
                var text = Flex.Column(gap: 1).FlexGrow(1).MinWidth(0).AlignItems(AlignItems.FlexStart);
                text.AddChild(Text.New(other.Label).TextColor(theme.TextColor).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
                text.AddChild(Text.New(KindsText(edge.Kinds)).FontSize(11f).TextColor(theme.Secondary).MaxLines(1)
                    .TextOverflow(TextOverflow.Ellipsis));
                row.AddChild(text);
                row.AddChild(Text.New(edge.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
                    .FontSize(12f).TextColor(theme.Secondary).FlexShrink(0));
                b.AddChild(row);
                b.Box.Padding = new Thickness(4, 6);
                b.AccessibleName = $"{other.Label}: {Count(edge.Count, "reference", "references")}, {KindsText(edge.Kinds)}";
                b.Tooltip(other.FullName);
                section.AddChild(b);
            }
            if (list.Count > DetailsReferences)
                section.AddChild(Text.New($"and {list.Count - DetailsReferences} more").FontSize(11.5f).TextColor(theme.Secondary)
                    .Padding(new Thickness(0, 6)));
            column.AddChild(section);
        }
    }

    private static ButtonElement Action(string label, string icon, System.Action onClick, string id, Theme theme)
    {
        var b = Button.New(ButtonVariant.Secondary).OnClick(_ => onClick()).AutomationId(id);
        var row = Flex.Row(gap: 5).AlignItems(AlignItems.Center);
        row.AddChild(Phosphor.Draw(icon, 13f, theme.TextColor));
        row.AddChild(Text.New(label).MaxLines(1).FontSize(12f));
        b.AddChild(row);
        b.AccessibleName = label;
        return b;
    }
}
