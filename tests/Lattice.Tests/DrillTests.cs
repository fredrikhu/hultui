using Lattice.Core;
using Lattice.Core.Views;
using Xunit;

namespace Lattice.Tests;

/// <summary>Views drilled into a container (DIAGRAMS.md §11, decision 4), and views saved to disk.</summary>
public sealed class DrillTests
{
    private static TypeGraph App => ViewTests.App;

    private static string Ns(string asm, string ns) => ViewIds.Namespace(asm, ns);

    private static string T(string key) => "type:" + key;

    private static Dictionary<(string, string), (int, RefKind)> Edges(LatticeView v) =>
        v.Edges.ToDictionary(e => (e.From, e.To), e => (e.Count, e.Kinds));

    [Fact]
    public void DrilledIntoANamespace_ItsContentsAreInsideTheFramesAroundIt_WithWhatTheyTouchOutside()
    {
        // App.Ui is collapsed in the first view; drilled into, it is open.
        var settings = ViewSettings.Initial(App);
        string ui = Ns("App", "App.Ui");
        var v = LatticeView.Build(App, settings, ui);
        Assert.Equal(ui, v.Drilled);
        Assert.Equal(["asm:App", ui, Ns("App", "App.Ui.Controls")], v.Containers.Select(c => c.Id));

        var nodes = v.Nodes.ToDictionary(n => n.Id);
        // Inside, as the settings have it: Controls is a container not collapsed.
        Assert.False(nodes[T("App|App.Ui.Window")].Outside);
        Assert.Equal(ui, nodes[T("App|App.Ui.Button")].Container);
        Assert.Equal(Ns("App", "App.Ui.Controls"), nodes[T("App|App.Ui.Controls.Knob")].Container);
        // Outside: a type directly in a frame around it is itself; the namespace beside the way in
        // is one node in that frame; another assembly is one node, all of its types in it.
        Assert.Equal((true, "asm:App", ViewItemKind.Type), (nodes[T("App|App.Program")].Outside, nodes[T("App|App.Program")].Container, nodes[T("App|App.Program")].Kind));
        var data = nodes[Ns("App", "App.Data")];
        Assert.Equal((true, "asm:App", ViewItemKind.Namespace, 3), (data.Outside, data.Container, data.Kind, data.TypeCount));
        var lib = nodes["asm:Lib"];
        Assert.Equal((true, (string?)null, ViewItemKind.Assembly, 3), (lib.Outside, lib.Container, lib.Kind, lib.TypeCount));
        Assert.Equal(7, nodes.Count);

        // What is inside and what it touches; not App.Data's references among its own types.
        var edges = Edges(v);
        Assert.Equal((1, RefKind.Creates), edges[(T("App|App.Program"), T("App|App.Ui.Window"))]);
        Assert.Equal((4, RefKind.Calls), edges[(T("App|App.Ui.Window"), Ns("App", "App.Data"))]);
        Assert.Equal((2, RefKind.Signature), edges[(T("App|App.Ui.Button"), "asm:Lib")]);
        Assert.Equal((5, RefKind.Field | RefKind.Calls), edges[(T("App|App.Ui.Window"), T("App|App.Ui.Button"))]);
        Assert.Equal(6, edges.Count);
        Assert.Equal("asm:Lib", v.NodeOfType[App.Find("Lib", "Lib.Core.Font")!.Id]);
    }

    [Fact]
    public void WhatLiesOutside_IsDrawnOnlyWhenItTouchesTheInside()
    {
        // Drilled into Lib, App's only reference in is Button's: Ui stands for it, the rest of App is not drawn.
        var v = LatticeView.Build(App, ViewSettings.Initial(App), "asm:Lib");
        Assert.Equal("asm:Lib", v.Drilled);
        var outside = v.Nodes.Where(n => n.Outside).Select(n => n.Id).ToList();
        Assert.Equal(["asm:App"], outside);
        Assert.Equal((2, RefKind.Signature), Edges(v)[("asm:App", Ns("Lib", "Lib.Core"))]);

        // An external assembly is outside too, drawn when what is inside uses it.
        var external = ViewInitialWithExternal();
        var row = LatticeView.Build(App, external, Ns("App", "App.Data"));
        Assert.Contains(row.Nodes, n => n.Id == "ext:System.Runtime" && n.Outside);
        Assert.DoesNotContain(LatticeView.Build(App, external, Ns("App", "App.Ui")).Nodes, n => n.Id == "ext:System.Runtime");

        static ViewSettings ViewInitialWithExternal() => ViewSettings.Initial(App) with { ShowExternal = true };
    }

    [Fact]
    public void PastMaxOutside_TheRestInEachFrameIsSummedIntoOneNode()
    {
        // A hub used by 15 assemblies, the i-th with i + 1 references.
        int users = LatticeView.MaxOutside + 3;
        var types = new List<string> { "Hub|Hub.Core" };
        var refs = new List<(string, string, RefKind, int)>();
        for (int i = 0; i < users; i++)
        {
            types.Add($"U{i:00}|U{i:00}.User");
            refs.Add(($"U{i:00}|U{i:00}.User", "Hub|Hub.Core", RefKind.Calls, i + 1));
        }
        var graph = ViewTests.Graph([.. types], [.. refs]);
        var v = LatticeView.Build(graph, new ViewSettings(), "asm:Hub");

        var outside = v.Nodes.Where(n => n.Outside).ToList();
        Assert.Equal(LatticeView.MaxOutside + 1, outside.Count);
        // The heaviest kept; the three lightest summed, their references with them.
        Assert.DoesNotContain(outside, n => n.Id is "asm:U00" or "asm:U01" or "asm:U02");
        Assert.Contains(outside, n => n.Id == "asm:U03");
        var more = outside.Single(n => n.Kind == ViewItemKind.Others);
        Assert.Equal((ViewIds.Others(null), "3 more assemblies", (string?)null, 3), (more.Id, more.Label, more.Container, more.TypeCount));
        Assert.Equal("U02, U01, U00", more.FullName);   // heaviest first
        Assert.Equal((1 + 2 + 3, RefKind.Calls), Edges(v)[(more.Id, T("Hub|Hub.Core"))]);
        Assert.Equal(more.Id, v.NodeOfType[graph.Find("U01", "U01.User")!.Id]);
    }

    [Fact]
    public void DrilledIntoWhatIsNotThere_IsNotDrilled()
    {
        Assert.Null(LatticeView.Build(App, ViewSettings.Initial(App), Ns("App", "App.Nowhere")).Drilled);
        // Left out, or no longer a container, there is nothing to drill into.
        string ui = Ns("App", "App.Ui");
        Assert.Null(LatticeView.Build(App, ViewSettings.Initial(App).Exclude("asm:App"), ui).Drilled);
        Assert.Null(LatticeView.Build(App, ViewSettings.Initial(App).Container(ui, false), ui).Drilled);
        // Not drilled, nothing is outside.
        Assert.DoesNotContain(LatticeView.Build(App, ViewSettings.Initial(App)).Nodes, n => n.Outside);
        Assert.Null(LatticeView.Build(App, ViewSettings.Initial(App)).Drilled);
    }

    [Fact]
    public void ASavedView_ComesBackAsItWas_AndAnAssemblyAddedSinceStartsAsAFirstView()
    {
        var settings = ViewSettings.Initial(App).Collapse(Ns("App", "App.Ui"), false).Exclude(T("App|App.Program"))
            with { Kinds = RefKind.Calls | RefKind.Field, ShowExternal = true };
        var saved = SavedView.From(settings, [Ns("App", "App.Ui")], App);
        Assert.Equal(["App", "Lib"], saved.Assemblies);
        Assert.Equal([Ns("App", "App.Ui")], saved.Drill);
        Assert.Equal(settings, saved.ToSettings(ViewSettings.Initial(App)));

        // Saved before Lib was read: Lib's namespaces start as a first view has them.
        saved.Assemblies = ["App"];
        saved.Containers = [.. saved.Containers.Where(id => !id.StartsWith("ns:Lib/", StringComparison.Ordinal))];
        saved.Collapsed = [.. saved.Collapsed.Where(id => !id.StartsWith("ns:Lib/", StringComparison.Ordinal))];
        var back = saved.ToSettings(ViewSettings.Initial(App));
        Assert.Contains(Ns("Lib", "Lib.Core"), back.Containers);
        Assert.Contains(Ns("Lib", "Lib.Core"), back.Collapsed);
        Assert.DoesNotContain(Ns("App", "App.Ui"), back.Collapsed);

        // Kinds that no longer exist are dropped.
        saved.Kinds = (int)RefKind.All | 1 << 20;
        Assert.Equal(RefKind.All, saved.ToSettings(ViewSettings.Initial(App)).Kinds);
    }

    [Fact]
    public void IdsNameTheirAssembly_EvenWhenTheyAreNotIds()
    {
        Assert.Equal("Lattice.Core", ViewIds.AssemblyOf("ns:Lattice.Core/Lattice.Core.Views"));
        Assert.Equal("Lattice.Core", ViewIds.AssemblyOf("type:Lattice.Core|Lattice.Core.TypeGraph"));
        Assert.Equal("App", ViewIds.AssemblyOf("asm:App"));
        Assert.Equal("broken", ViewIds.AssemblyOf("ns:broken"));
        Assert.Equal("no colon", ViewIds.AssemblyOf("no colon"));
    }
}
