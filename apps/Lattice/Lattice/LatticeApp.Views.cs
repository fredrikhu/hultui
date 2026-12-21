using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Icons;
using Lattice.Core;
using Lattice.Core.Views;
using Text = HultUI.Core.Builders.Text;

namespace Lattice;

// Drilling down, the kinds of reference drawn, the views saved per solution and reduced motion
// (plan 23 §1.1, step 7b): what the window asks of Diagrams II.
public sealed partial class LatticeApp
{
    /// <summary>The kinds of reference, in the order the filter lists them, with what each means.</summary>
    internal static readonly (RefKind Kind, string Name, string What)[] KindList =
    [
        (RefKind.Inherits, "Inherits", "A class's base class"),
        (RefKind.Implements, "Implements", "An interface a type implements"),
        (RefKind.Field, "Fields", "A field's type"),
        (RefKind.Signature, "Signatures", "A parameter, return, property or generic constraint type"),
        (RefKind.Attribute, "Attributes", "An attribute's type"),
        (RefKind.Calls, "Calls", "A method called in a body"),
        (RefKind.Creates, "Creates", "An object or array made in a body"),
        (RefKind.Uses, "Other uses", "Fields read or written, casts, typeof, boxing and locals in a body"),
    ];

    private readonly ViewStore _store;
    private IReadOnlyList<string> _drill = [];
    private SolutionViews? _saved;
    private Popover? _kindsPopover;
    private Popover? _viewsPopover;
    private string _viewName = "";

    /// <summary>The containers drilled into, outermost first; the diagram shows the last.</summary>
    internal IReadOnlyList<string> DrillPath => _drill;

    /// <summary>The views saved by name for what is open.</summary>
    internal IReadOnlyList<NamedView> NamedViews => _saved?.Named ?? [];

    internal bool ReducedMotion => _settings.Data.ReducedMotion;

    // ── Drilling ─────────────────────────────────────────────────────────

    /// <summary>The view drilled into the path's last container. One with nothing in it to show
    /// any more (left out, or no longer a container) is left for the level above it.</summary>
    private LatticeView BuildLattice()
    {
        while (true)
        {
            var lattice = LatticeView.Build(Graph, _view, _drill.Count > 0 ? _drill[^1] : null);
            if (_drill.Count == 0 || lattice.Drilled is not null) return lattice;
            _drill = [.. _drill.Take(_drill.Count - 1)];
        }
    }

    /// <summary>Whether <paramref name="id"/> is the container drilled into or one around it: the
    /// frames the drilled view is drawn in, which neither drill nor collapse.</summary>
    internal bool IsAround(string id) => Lattice.Containers.Any(c => c.Around && c.Id == id);

    private static bool IsContainerId(string id) =>
        id.StartsWith("asm:", StringComparison.Ordinal) || id.StartsWith("ns:", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="id"/> (a frame, or a node standing for a container) can
    /// be drilled into from here.</summary>
    internal bool CanDrill(string id) => IsContainerId(id) && !IsAround(id) && (_diagram.Node(id) is not null || _diagram.Container(id) is not null);

    /// <summary>Shows container <paramref name="id"/> on its own, with what it references outside
    /// it around it. One already on the drill path goes back to it.</summary>
    internal void DrillInto(string id)
    {
        int at = -1;
        for (int i = 0; i < _drill.Count; i++)
            if (_drill[i] == id) at = i;
        if (at >= 0)
        {
            DrillTo(at + 1);
            return;
        }
        if (!CanDrill(id) || LatticeView.Build(Graph, _view, id).Drilled is null) return;
        _drill = [.. _drill, id];
        Changed();
    }

    /// <summary>Back to the level <paramref name="depth"/> containers down: 0 is the whole solution.</summary>
    internal void DrillTo(int depth)
    {
        if (depth < 0 || depth >= _drill.Count) return;
        _drill = [.. _drill.Take(depth)];
        Changed();
    }

    internal void DrillOut() => DrillTo(_drill.Count - 1);

    /// <summary>Space on a frame or node: a frame collapses, a collapsed container drawn inside
    /// expands. The frames around a drilled view, and what lies outside it, stay as they are.</summary>
    internal void Toggle(string id)
    {
        if (IsAround(id)) return;
        if (_diagram.Container(id) is not null) SetCollapsed(id, true);
        else if (_diagram.Node(id)?.Data is ViewNode { Kind: ViewItemKind.Namespace or ViewItemKind.Assembly, Outside: false })
            SetCollapsed(id, false);
    }

    /// <summary>What a drill path's step is called: a namespace by its name, shortened after the
    /// one before it when it is inside it (HultUI.Core › Layout); an assembly by its name.</summary>
    internal string CrumbName(int depth)
    {
        if (depth == 0) return _loaded is null ? "Lattice" : SourceName(_loaded.Source);
        string name = NameOf(_drill[depth - 1]);
        if (depth < 2) return name;
        string before = NameOf(_drill[depth - 2]);
        return name.Length > before.Length + 1 && name.StartsWith(before, StringComparison.Ordinal) && name[before.Length] == '.'
            ? name[(before.Length + 1)..]
            : name;
    }

    /// <summary>The namespace or assembly a container id names.</summary>
    private static string NameOf(string id)
    {
        if (id.StartsWith("ns:", StringComparison.Ordinal))
        {
            int slash = id.IndexOf('/');
            return slash < 0 ? id[3..] : id[(slash + 1)..];
        }
        return ViewIds.AssemblyOf(id);
    }

    /// <summary>The line over the diagram: where it is drilled to, each step a way back.</summary>
    private Element DrillBar(Theme theme)
    {
        var bar = Flex.Row(gap: 2).AlignItems(AlignItems.Center)
            .Padding(new Thickness(3, 8))
            .FlexShrink(0)
            .Border(new Thickness(0, 0, 1, 0), theme.Border)
            .AutomationId("lattice-drill-bar");
        bar.Role = AccessibilityRole.Group;
        bar.AccessibleName = "Drill path";

        var back = ToolButton("arrow-left", null, $"Back out a level (Backspace in the diagram, {Shortcuts.Keys("back")})",
            DrillOut, "lattice-drill-out", theme).Enabled(_drill.Count > 0);
        back.AccessibleName = "Back out a level";
        bar.AddChild(back);

        for (int depth = 0; depth <= _drill.Count; depth++)
        {
            if (depth > 0) bar.AddChild(Phosphor.Draw("caret-right", 11f, theme.Secondary));
            string name = CrumbName(depth);
            if (depth == _drill.Count)
            {
                var here = Text.New(name).FontSize(12f).FontWeight(FontWeight.SemiBold).MaxLines(1)
                    .Padding(new Thickness(2, 6)).AutomationId("lattice-crumb-here");
                if (depth > 0) here.Tooltip(NameOf(_drill[depth - 1]));
                bar.AddChild(here);
                continue;
            }
            int to = depth;
            var crumb = Button.New(ButtonVariant.Ghost).OnClick(_ => DrillTo(to)).AutomationId("lattice-crumb");
            crumb.AddChild(Text.New(name).FontSize(12f).MaxLines(1).TextColor(theme.Secondary));
            crumb.Box.Padding = new Thickness(2, 6);
            crumb.AccessibleName = $"Back to {name}";
            crumb.Tooltip(depth == 0 ? "Back to the whole solution" : $"Back to {NameOf(_drill[depth - 1])}");
            bar.AddChild(crumb);
        }

        bar.AddChild(Flex.Row().FlexGrow(1));
        bar.AddChild(Text.New(_drill.Count == 0
                ? "Double-click a frame, or press Enter on one, to show it on its own"
                : "Drawn with what it references outside it, and what references it")
            .FontSize(11.5f).TextColor(theme.Secondary).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).FlexShrink(1).MinWidth(0)
            .AutomationId("lattice-drill-hint"));
        return bar;
    }

    // ── Kinds of reference ───────────────────────────────────────────────

    internal void SetKind(RefKind kind, bool shown) =>
        SetKinds(shown ? _view.Kinds | kind : _view.Kinds & ~kind);

    internal void SetKinds(RefKind kinds) => SetView(_view with { Kinds = kinds & RefKind.All });

    /// <summary>"Kinds" when every kind is drawn, else how many of them are.</summary>
    internal string KindsLabel()
    {
        int shown = KindList.Count(k => (_view.Kinds & k.Kind) != 0);
        return shown == KindList.Length ? "Kinds" : $"{shown} of {KindList.Length} kinds";
    }

    private Popover KindsPopover => _kindsPopover ??= new Popover(BuildKinds)
    {
        AccessibleName = "Kinds of reference drawn",
        AutomationId = "lattice-kinds-popover",
    };

    private Element BuildKinds()
    {
        var theme = _app.Theme;
        var card = Flex.Column(gap: 6).Padding(new Thickness(10, 12)).Width(250);
        card.AddChild(Text.New("Draw references that are").FontWeight(FontWeight.SemiBold));
        foreach (var (kind, name, what) in KindList)
        {
            var check = Checkbox.New((_view.Kinds & kind) != 0, name).OnCheckedChanged(on => SetKind(kind, on))
                .AutomationId("lattice-kind");
            check.Tooltip(what);
            card.AddChild(check);
        }
        var presets = Flex.Row(gap: 6).Padding(new Thickness(4, 0, 0, 0));
        var all = Button.New("All", ButtonVariant.Secondary).OnClick(_ => SetKinds(RefKind.All)).AutomationId("lattice-kinds-all");
        all.AccessibleName = "Draw every kind";
        presets.AddChild(all);
        var inheritance = Button.New("Inheritance", ButtonVariant.Secondary)
            .OnClick(_ => SetKinds(RefKind.Inherits | RefKind.Implements)).AutomationId("lattice-kinds-inheritance");
        inheritance.AccessibleName = "Draw only inheritance";
        inheritance.Tooltip("Only base classes and interfaces");
        presets.AddChild(inheritance);
        card.AddChild(presets);
        card.AddChild(Text.New("Each edge sums the references of the kinds ticked.").FontSize(11.5f).TextColor(theme.Secondary));
        return card;
    }

    // ── Saved views ──────────────────────────────────────────────────────

    /// <summary>The view the solution is left in, written down for the next time it is opened.</summary>
    private void RememberView()
    {
        if (_loaded is null || _saved is null) return;
        _saved.Last = SavedView.From(_view, _drill, Graph);
        _store.Save(_saved);
    }

    /// <summary>Saves what is shown under <paramref name="name"/>, in place of a view of that name.</summary>
    internal void SaveViewAs(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || _saved is null) return;
        var view = new NamedView { Name = name, View = SavedView.From(_view, _drill, Graph) };
        int at = _saved.Named.FindIndex(v => string.Equals(v.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (at >= 0) _saved.Named[at] = view;
        else _saved.Named.Add(view);
        _store.Save(_saved);
        _viewName = "";
        _viewsPopover?.Refresh();
        MarkDirty();
    }

    /// <summary>Shows the view saved as <paramref name="name"/>.</summary>
    internal void ApplyView(string name)
    {
        if (_saved?.Named.FirstOrDefault(v => v.Name == name) is not { } named) return;
        _view = named.View.ToSettings(_firstView);
        _drill = [.. named.View.Drill];
        Changed();
    }

    internal void DeleteView(string name)
    {
        if (_saved is null || _saved.Named.RemoveAll(v => v.Name == name) == 0) return;
        _store.Save(_saved);
        _viewsPopover?.Refresh();
        MarkDirty();
    }

    /// <summary>Back to the view a first opening shows.</summary>
    internal void StartOver()
    {
        _view = _firstView;
        _drill = [];
        Changed();
    }

    private Popover ViewsPopover => _viewsPopover ??= new Popover(BuildViews)
    {
        AccessibleName = "Saved views",
        AutomationId = "lattice-views-popover",
    };

    private Element BuildViews()
    {
        var theme = _app.Theme;
        var card = Flex.Column(gap: 6).Padding(new Thickness(10, 12)).Width(300);
        card.AddChild(Text.New("Saved views").FontWeight(FontWeight.SemiBold));

        var row = Flex.Row(gap: 6).AlignItems(AlignItems.Center);
        var input = TextInput.New(_viewName).FlexGrow(1).MinWidth(0)
            .PlaceholderText("Name what is shown")
            .OnTextChanged(t => _viewName = t)
            .AutomationId("lattice-view-name");
        input.AccessibleName = "Name for the view";
        input.On<KeyDownEvent>(e =>
        {
            if (e.Key is not (KeyCode.Enter or KeyCode.NumpadEnter) || e.Modifiers != KeyModifiers.None) return;
            SaveViewAs(_viewName);
            e.Handled = true;
        });
        row.AddChild(input);
        var save = Button.New("Save", ButtonVariant.Secondary).OnClick(_ => SaveViewAs(_viewName)).AutomationId("lattice-view-save");
        save.AccessibleName = "Save the view";
        row.AddChild(save);
        card.AddChild(row);

        if (NamedViews.Count == 0)
            card.AddChild(Text.New("None yet. A view keeps what is included, the containers, what is collapsed, " +
                "the kinds drawn and where it is drilled to.").FontSize(11.5f).TextColor(theme.Secondary));
        foreach (var named in NamedViews.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            string name = named.Name;
            var line = Flex.Row(gap: 2).AlignItems(AlignItems.Center);
            var open = Button.New(ButtonVariant.Ghost)
                .OnClick(_ =>
                {
                    ApplyView(name);
                    _viewsPopover?.Close();
                })
                .JustifyContent(JustifyContent.FlexStart).FlexGrow(1).MinWidth(0)
                .AutomationId("lattice-view");
            open.AddChild(Text.New(name).MaxLines(1).TextOverflow(TextOverflow.Ellipsis));
            open.Box.Padding = new Thickness(4, 6);
            open.AccessibleName = $"Show {name}";
            line.AddChild(open);
            var delete = Button.New(ButtonVariant.Ghost).OnClick(_ => DeleteView(name)).AutomationId("lattice-view-delete");
            delete.AddChild(Phosphor.Draw("trash", 13f, theme.Secondary));
            delete.Box.Padding = new Thickness(4);
            delete.AccessibleName = $"Delete {name}";
            delete.Tooltip($"Delete the view {name}");
            line.AddChild(delete);
            card.AddChild(line);
        }

        card.AddChild(Box.New().Height(1).Background(theme.Border).Margin(new Thickness(2, 0)));
        var over = Button.New("Start over", ButtonVariant.Ghost)
            .OnClick(_ =>
            {
                StartOver();
                _viewsPopover?.Close();
            })
            .JustifyContent(JustifyContent.FlexStart)
            .AutomationId("lattice-start-over");
        over.Tooltip("Back to the view this solution opened in the first time");
        over.AccessibleName = "Start over";
        card.AddChild(over);
        return card;
    }

    // ── Motion ───────────────────────────────────────────────────────────

    internal void ToggleReducedMotion()
    {
        _settings.Data.ReducedMotion = !_settings.Data.ReducedMotion;
        _settings.Save();
        MarkDirty();
    }
}
