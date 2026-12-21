using Lattice.Core;
using Lattice.Core.Reading;
using Lattice.Core.Views;
using Xunit;

namespace Lattice.Tests;

/// <summary>Views of a hand-made graph: containers, collapsing, leaving things out, kinds, the
/// external node.</summary>
public sealed class ViewTests
{
    /// <summary>A graph from "Assembly|Namespace.Name" types and the references between them; a
    /// target in an assembly with no types listed is external.</summary>
    internal static TypeGraph Graph(string[] types, (string From, string To, RefKind Kind, int Count)[] refs)
    {
        static (string Asm, string Ns, string Name) Split(string key)
        {
            int bar = key.IndexOf('|'), dot = key.LastIndexOf('.');
            return dot < bar ? (key[..bar], "", key[(bar + 1)..]) : (key[..bar], key[(bar + 1)..dot], key[(dot + 1)..]);
        }
        var contents = new List<AssemblyContents>();
        foreach (var group in types.Select(Split).GroupBy(t => t.Asm))
        {
            var local = group.ToList();
            var targets = new List<TargetName>();
            var references = new List<LocalReference>();
            foreach (var (from, to, kind, count) in refs)
            {
                var f = Split(from);
                if (f.Asm != group.Key) continue;
                var t = Split(to);
                targets.Add(new TargetName(t.Asm, t.Ns, t.Name));
                references.Add(new LocalReference(local.FindIndex(x => x == f), targets.Count - 1, kind, count));
            }
            contents.Add(new AssemblyContents
            {
                Info = new AssemblyInfo(group.Key, group.Key + ".dll", Guid.NewGuid(), new Version(1, 0), local.Count),
                Types = [.. local.Select(t => new LocalType(t.Ns, t.Name, t.Name, TypeKind.Class, true))],
                Targets = [.. targets],
                References = [.. references],
            });
        }
        return AssemblyReader.Build(contents, []);
    }

    internal static readonly TypeGraph App = Graph(
        [
            "App|App.Program", "App|App.Ui.Window", "App|App.Ui.Button", "App|App.Ui.Controls.Slider", "App|App.Ui.Controls.Knob",
            "App|App.Data.Store", "App|App.Data.Row", "App|App.Data.Sql.Query",
            "Lib|Lib.Core.Text", "Lib|Lib.Core.Font", "Lib|Helpers",
        ],
        [
            ("App|App.Program", "App|App.Ui.Window", RefKind.Creates, 1),
            ("App|App.Ui.Window", "App|App.Ui.Button", RefKind.Field, 2),
            ("App|App.Ui.Window", "App|App.Ui.Button", RefKind.Calls, 3),
            ("App|App.Ui.Button", "App|App.Ui.Controls.Slider", RefKind.Calls, 1),
            ("App|App.Ui.Controls.Slider", "App|App.Ui.Controls.Knob", RefKind.Field, 1),
            ("App|App.Ui.Window", "App|App.Data.Store", RefKind.Calls, 4),
            ("App|App.Data.Store", "App|App.Data.Row", RefKind.Creates, 5),
            ("App|App.Data.Store", "App|App.Data.Sql.Query", RefKind.Calls, 2),
            ("App|App.Ui.Button", "Lib|Lib.Core.Text", RefKind.Signature, 2),
            ("App|App.Data.Row", "System.Runtime|System.String", RefKind.Field, 3),
            ("Lib|Lib.Core.Text", "Lib|Lib.Core.Font", RefKind.Field, 1),
            ("Lib|Helpers", "Lib|Lib.Core.Font", RefKind.Calls, 1),
        ]);

    private static string Ns(string asm, string ns) => ViewIds.Namespace(asm, ns);

    private static string T(string key) => "type:" + key;

    private static Dictionary<(string, string), (int, RefKind)> Edges(LatticeView v) =>
        v.Edges.ToDictionary(e => (e.From, e.To), e => (e.Count, e.Kinds));

    [Fact]
    public void TheFirstView_ShowsEachAssemblysNamespacesAsNodes()
    {
        var settings = ViewSettings.Initial(App);
        Assert.Equal(
            new[] { Ns("App", "App.Data"), Ns("App", "App.Data.Sql"), Ns("App", "App.Ui"), Ns("App", "App.Ui.Controls"), Ns("Lib", "Lib.Core") },
            settings.Containers.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { Ns("App", "App.Data"), Ns("App", "App.Ui"), Ns("Lib", "Lib.Core") }, settings.Collapsed.Order(StringComparer.Ordinal));

        var v = LatticeView.Build(App, settings);
        Assert.Equal(["asm:App", "asm:Lib"], v.Containers.Select(c => c.Id));
        var nodes = v.Nodes.ToDictionary(n => n.Id);
        Assert.Equal(5, nodes.Count);
        // The namespace named as its assembly sits in the assembly's own frame; so does the global one.
        Assert.Equal("asm:App", nodes[T("App|App.Program")].Container);
        Assert.Equal("asm:Lib", nodes[T("Lib|Helpers")].Container);
        var ui = nodes[Ns("App", "App.Ui")];
        Assert.Equal(("Ui", ViewItemKind.Namespace, 4, "asm:App", "App.Ui"), (ui.Label, ui.Kind, ui.TypeCount, ui.Container, ui.FullName));
        Assert.Equal("Core", nodes[Ns("Lib", "Lib.Core")].Label);

        var edges = Edges(v);
        Assert.Equal(4, edges.Count); // references inside a collapsed namespace are not edges
        Assert.Equal((1, RefKind.Creates), edges[(T("App|App.Program"), Ns("App", "App.Ui"))]);
        Assert.Equal((4, RefKind.Calls), edges[(Ns("App", "App.Ui"), Ns("App", "App.Data"))]);
        Assert.Equal((2, RefKind.Signature), edges[(Ns("App", "App.Ui"), Ns("Lib", "Lib.Core"))]);
        Assert.Equal((1, RefKind.Calls), edges[(T("Lib|Helpers"), Ns("Lib", "Lib.Core"))]);
    }

    [Fact]
    public void Expanding_ShowsTheTypes_AndTheNamespacesInside()
    {
        var settings = ViewSettings.Initial(App).Collapse(Ns("App", "App.Ui"), false);
        var v = LatticeView.Build(App, settings);
        var containers = v.Containers.ToDictionary(c => c.Id);
        Assert.Equal(["asm:App", "asm:Lib", Ns("App", "App.Ui"), Ns("App", "App.Ui.Controls")], v.Containers.Select(c => c.Id));
        Assert.Equal(("Ui", "asm:App"), (containers[Ns("App", "App.Ui")].Title, containers[Ns("App", "App.Ui")].Parent));
        Assert.Equal(("Controls", Ns("App", "App.Ui")), (containers[Ns("App", "App.Ui.Controls")].Title, containers[Ns("App", "App.Ui.Controls")].Parent));

        var nodes = v.Nodes.ToDictionary(n => n.Id);
        Assert.Equal(Ns("App", "App.Ui"), nodes[T("App|App.Ui.Button")].Container);
        Assert.Equal(Ns("App", "App.Ui.Controls"), nodes[T("App|App.Ui.Controls.Knob")].Container);
        Assert.Equal("Knob", nodes[T("App|App.Ui.Controls.Knob")].Label);
        Assert.Same(App.Find("App", "App.Ui.Controls.Knob"), nodes[T("App|App.Ui.Controls.Knob")].Type);

        var edges = Edges(v);
        Assert.Equal((5, RefKind.Field | RefKind.Calls), edges[(T("App|App.Ui.Window"), T("App|App.Ui.Button"))]);
        Assert.Equal((4, RefKind.Calls), edges[(T("App|App.Ui.Window"), Ns("App", "App.Data"))]);
        Assert.Equal((1, RefKind.Creates), edges[(T("App|App.Program"), T("App|App.Ui.Window"))]);
    }

    [Fact]
    public void ANamespaceThatIsNotAContainer_FoldsIntoTheNearestOneAroundIt()
    {
        var settings = ViewSettings.Initial(App).Collapse(Ns("App", "App.Ui"), false).Container(Ns("App", "App.Ui.Controls"), false);
        var v = LatticeView.Build(App, settings);
        Assert.DoesNotContain(v.Containers, c => c.Id == Ns("App", "App.Ui.Controls"));
        var knob = v.Nodes.Single(n => n.Id == T("App|App.Ui.Controls.Knob"));
        Assert.Equal(Ns("App", "App.Ui"), knob.Container);
        // With no namespace a container at all, everything is in its assembly.
        var flat = LatticeView.Build(App, new ViewSettings());
        Assert.Equal(["asm:App", "asm:Lib"], flat.Containers.Select(c => c.Id));
        Assert.Equal(11, flat.Nodes.Count);
    }

    [Fact]
    public void LeavingThingsOut_TakesTheirEdgesWithThem()
    {
        var initial = ViewSettings.Initial(App);
        var noLib = LatticeView.Build(App, initial.Exclude("asm:Lib"));
        Assert.DoesNotContain(noLib.Nodes, n => n.Id.Contains("Lib", StringComparison.Ordinal));
        Assert.DoesNotContain(noLib.Containers, c => c.Id == "asm:Lib");
        Assert.Equal(2, noLib.Edges.Count);

        // A namespace left out takes its own types, not the ones below it.
        var expanded = initial.Collapse(Ns("App", "App.Ui"), false);
        var noUi = LatticeView.Build(App, expanded.Exclude(Ns("App", "App.Ui")));
        Assert.DoesNotContain(noUi.Nodes, n => n.Id == T("App|App.Ui.Button"));
        Assert.Contains(noUi.Nodes, n => n.Id == T("App|App.Ui.Controls.Knob"));

        var noButton = LatticeView.Build(App, expanded.Exclude(T("App|App.Ui.Button")));
        Assert.DoesNotContain(noButton.Edges, e => e.From == T("App|App.Ui.Button") || e.To == T("App|App.Ui.Button"));
        Assert.DoesNotContain(noButton.Edges, e => e.To == Ns("Lib", "Lib.Core")
            && e.From != T("Lib|Helpers")); // Button's was the only one from App
    }

    [Fact]
    public void OnlyTheKindsAskedFor_AreDrawn_AndCounted()
    {
        var expanded = ViewSettings.Initial(App).Collapse(Ns("App", "App.Ui"), false);
        var calls = LatticeView.Build(App, expanded with { Kinds = RefKind.Calls });
        var edges = Edges(calls);
        Assert.Equal((3, RefKind.Calls), edges[(T("App|App.Ui.Window"), T("App|App.Ui.Button"))]);
        Assert.False(edges.ContainsKey((T("App|App.Program"), T("App|App.Ui.Window")))); // Creates
        Assert.All(calls.Edges, e => Assert.Equal(RefKind.Calls, e.Kinds));
    }

    [Fact]
    public void ExternalTypes_AreOneNodePerAssembly_WhenShown()
    {
        var hidden = LatticeView.Build(App, ViewSettings.Initial(App));
        Assert.DoesNotContain(hidden.Nodes, n => n.Kind == ViewItemKind.External);

        var shown = LatticeView.Build(App, ViewSettings.Initial(App) with { ShowExternal = true });
        var bcl = Assert.Single(shown.Nodes, n => n.Kind == ViewItemKind.External);
        Assert.Equal(("ext:System.Runtime", "System.Runtime", (string?)null), (bcl.Id, bcl.Label, bcl.Container));
        Assert.Equal((3, RefKind.Field), Edges(shown)[(Ns("App", "App.Data"), "ext:System.Runtime")]);
    }

    [Fact]
    public void ACollapsedAssembly_IsOneNode()
    {
        var v = LatticeView.Build(App, ViewSettings.Initial(App).Collapse("asm:App"));
        var app = Assert.Single(v.Nodes, n => n.Id == "asm:App");
        Assert.Equal((ViewItemKind.Assembly, 8, (string?)null), (app.Kind, app.TypeCount, app.Container));
        Assert.Equal(["asm:Lib"], v.Containers.Select(c => c.Id));
        Assert.Equal((2, RefKind.Signature), Edges(v)[("asm:App", Ns("Lib", "Lib.Core"))]);
        Assert.Equal("asm:App", v.NodeOfType[App.Find("App", "App.Ui.Controls.Knob")!.Id]);
    }

    [Fact]
    public void TheSameGraphAndSettings_MakeAnEqualView()
    {
        var settings = ViewSettings.Initial(App).Collapse(Ns("App", "App.Ui"), false) with { ShowExternal = true };
        var a = LatticeView.Build(App, settings);
        var b = LatticeView.Build(App, settings);
        // Settings are equal by what they hold: a change undone is the settings it started from.
        Assert.Equal(ViewSettings.Initial(App), ViewSettings.Initial(App));
        Assert.Equal(settings, settings.Collapse("asm:App").Collapse("asm:App", false));
        Assert.Equal(settings.GetHashCode(), settings.Exclude("asm:Lib").Exclude("asm:Lib", false).GetHashCode());
        Assert.NotEqual(settings, settings.Exclude("asm:Lib"));
        Assert.Equal(a.Nodes, b.Nodes);
        Assert.Equal(a.Containers, b.Containers);
        Assert.Equal(a.Edges, b.Edges);
        // Outer containers come before the ones inside them.
        var seen = new HashSet<string>();
        foreach (var c in a.Containers)
        {
            if (c.Parent is not null) Assert.Contains(c.Parent, seen);
            seen.Add(c.Id);
        }
    }

    [Fact]
    public void AViewOfARealAssembly_FoldsAndSums()
    {
        var g = new AssemblyReader().Read([typeof(ViewTests).Assembly.Location, typeof(TypeGraph).Assembly.Location]).Graph;
        var v = LatticeView.Build(g, ViewSettings.Initial(g));
        // Lattice.Core's namespaces are nodes in its frame; the fixture's are in the tests' frame.
        Assert.Contains(v.Nodes, n => n.Id == Ns("Lattice.Core", "Lattice.Core.Reading") && n.Container == "asm:Lattice.Core");
        Assert.Contains(v.Nodes, n => n.Id == Ns("Lattice.Tests", "Lattice.Tests.Fixture") && n.Label == "Fixture");
        Assert.Contains(v.Edges, e => e.From == Ns("Lattice.Tests", "Lattice.Tests.Fixture") && e.To == "type:Lattice.Core|Lattice.Core.TypeGraph");
        Assert.All(v.Edges, e => Assert.NotEqual(e.From, e.To));
    }
}
