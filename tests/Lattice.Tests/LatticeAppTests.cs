using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Diagrams;
using HultUI.Headless;
using Lattice.Core;
using Lattice.Core.Views;
using Xunit;

namespace Lattice.Tests;

/// <summary>
/// Lattice's window, hosted headlessly: opening, the selection tree (include, containers, filter,
/// keys), the diagram (collapse and expand, selection, the details), problems and MSBuild, and
/// what is remembered. The graph is the tests' own assembly and Lattice.Core, copied to a folder.
/// </summary>
[Collection(Headless)]
public sealed partial class LatticeAppTests : IDisposable
{
    internal const string Headless = "Lattice headless";

    private static readonly string Tests = typeof(LatticeAppTests).Assembly.Location;
    private static readonly string Core = typeof(TypeGraph).Assembly.Location;

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string SettingsPath => Path.Combine(_dir.Path, "settings", "settings.json");

    /// <summary>A folder with the two assemblies, as a bin folder would hold them.</summary>
    private string Bin()
    {
        string bin = Path.Combine(_dir.Path, "bin");
        Directory.CreateDirectory(bin);
        File.Copy(Core, Path.Combine(bin, "Lattice.Core.dll"), overwrite: true);
        File.Copy(Tests, Path.Combine(bin, "Lattice.Tests.dll"), overwrite: true);
        return bin;
    }

    private (HeadlessSession Session, LatticeApp App) Host(int width = 1400, int height = 860)
    {
        var session = HeadlessSession.Create(width, height);
        var settings = new LatticeSettings(SettingsPath);
        var app = new LatticeApp(session.Application, session.Window.Window, settings);
        session.Application.Theme = LatticeApp.ThemeFor(settings.Data);
        session.Application.SetRoot(app.Mount());
        session.PumpFrame();
        return (session, app);
    }

    /// <param name="withTests">Put Lattice.Tests back in, which the first view leaves out: it is a
    /// test project.</param>
    private static void OpenAndWait(HeadlessSession session, LatticeApp app, string path, bool withTests = true)
    {
        app.Open(path);
        Finish(session, app);
        if (withTests && app.View.Excluded.Contains("asm:Lattice.Tests"))
        {
            app.SetIncluded("asm:Lattice.Tests", true);
            session.PumpFrame();
            // It fades in, and the rest move aside: a click meanwhile lands where things were.
            session.PumpUntil(() => !Surface(session).IsMoving, TimeSpan.FromSeconds(30));
            Assert.False(Surface(session).IsMoving);
        }
    }

    /// <summary>The load runs on the pool, and what it found arrives by a post the next pump runs.</summary>
    private static void Finish(HeadlessSession session, LatticeApp app)
    {
        for (int i = 0; i < 4 && (app.IsReading || !app.LastLoad.IsCompleted); i++)
        {
            Assert.True(app.LastLoad.Wait(TimeSpan.FromSeconds(60)), "the load did not finish");
            session.PumpFrame();
        }
        Assert.False(app.IsReading);
        session.PumpFrame();
    }

    private static DiagramSurfaceElement Surface(HeadlessSession session) =>
        Assert.IsType<DiagramSurfaceElement>(session.Window.FindByAutomationId("lattice-diagram")!.Element);

    private static string Ns(string asm, string ns) => ViewIds.Namespace(asm, ns);

    [Fact]
    public void WithNothingOpen_ItSaysWhatItOpens_AndOffersTheButtons()
    {
        var (session, _) = Host();
        using var _s = session;
        Assert.NotNull(session.Window.FindByText("Nothing open"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Open"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Open folder"));
        Assert.Equal("Lattice", session.Window.Window.Title);
    }

    [Fact]
    public void AFolder_OpensAsEachAssemblysNamespaces_WithTheTreeBeside()
    {
        var (session, app) = Host();
        using var _s = session;
        string bin = Bin();
        OpenAndWait(session, app, bin, withTests: false);

        Assert.Equal("bin — Lattice", session.Window.Window.Title);
        Assert.Equal(["Lattice.Core", "Lattice.Tests"], app.Graph.Assemblies.Select(a => a.Name));
        Assert.Empty(app.Problems);

        // The tests are read, but a first view leaves them out: the tree says why.
        Assert.Null(app.Diagram.Node(Ns("Lattice.Tests", "Lattice.Tests.Fixture")));
        Assert.Contains(app.Diagram.Nodes, n => n.Container == "asm:Lattice.Core");
        var include = session.Window.FindByRole(AccessibilityRole.Checkbox, "Include Lattice.Tests");
        Assert.NotNull(include);
        Assert.False(include.IsToggled);
        Assert.NotNull(session.Window.Find(n => n.Name == "tests"));
        app.SetIncluded("asm:Lattice.Tests", true);
        session.PumpFrame();

        var surface = Surface(session);
        Assert.NotNull(surface.Placed);
        // Namespaces are nodes, each assembly a frame; the assemblies' own namespaces' types sit in it.
        Assert.NotNull(app.Diagram.Node(Ns("Lattice.Core", "Lattice.Core.Reading")));
        Assert.NotNull(app.Diagram.Node(Ns("Lattice.Tests", "Lattice.Tests.Fixture")));
        Assert.Equal("asm:Lattice.Core", app.Diagram.Node("type:Lattice.Core|Lattice.Core.TypeGraph")!.Container);
        Assert.NotNull(surface.NodeElement(Ns("Lattice.Core", "Lattice.Core.Views")));
        Assert.Contains("2 assemblies", app.Summary(), StringComparison.Ordinal);

        // Two assemblies: both open in the tree, namespaces before types.
        var rows = app.TreeRows();
        Assert.Equal("asm:Lattice.Core", rows[0].Item.Id);
        Assert.Equal(RowKind.Namespace, rows[1].Item.Kind);
        Assert.Equal("Reading", rows[1].Item.Label);
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Checkbox, "Include Lattice.Tests"));
    }

    [Fact]
    public void UncheckingInTheTree_LeavesItOut_AndCheckingPutsItBack()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());

        var include = session.Window.FindByRole(AccessibilityRole.Checkbox, "Include Lattice.Tests")!;
        Assert.True(include.Node.IsToggled == true);
        include.Click();
        session.PumpFrame();
        Assert.Contains("asm:Lattice.Tests", app.View.Excluded);
        Assert.DoesNotContain(app.Diagram.Nodes, n => n.Id.Contains("Lattice.Tests", StringComparison.Ordinal));
        Assert.True(session.Window.FindByRole(AccessibilityRole.Checkbox, "Include Lattice.Tests")!.Node.IsToggled == false);

        session.Window.FindByRole(AccessibilityRole.Checkbox, "Include Lattice.Tests")!.Click();
        session.PumpFrame();
        Assert.NotNull(app.Diagram.Node(Ns("Lattice.Tests", "Lattice.Tests.Fixture")));

        // A namespace takes the ones below it with it.
        app.SetIncluded(Ns("Lattice.Tests", "Lattice.Tests.Fixture"), false);
        Assert.Contains(Ns("Lattice.Tests", "Lattice.Tests.Fixture.Inner"), app.View.Excluded);
        app.SetIncluded(Ns("Lattice.Tests", "Lattice.Tests.Fixture"), true);
        Assert.DoesNotContain(app.View.Excluded, id => id.Contains("Fixture", StringComparison.Ordinal));
    }

    [Fact]
    public void ANamespaceThatIsNotAContainer_FoldsIntoTheFrameAroundIt()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());

        session.Window.FindByRole(AccessibilityRole.Button, "Fold Fixture into its parent")!.Click();
        session.PumpFrame();
        Assert.DoesNotContain(Ns("Lattice.Tests", "Lattice.Tests.Fixture"), app.View.Containers);
        // Its types are in the assembly's frame now, and the namespace below it is a frame of its own.
        Assert.Equal("asm:Lattice.Tests", app.Diagram.Node("type:Lattice.Tests|Lattice.Tests.Fixture.Canvas")!.Container);
        Assert.NotNull(app.Diagram.Container(Ns("Lattice.Tests", "Lattice.Tests.Fixture.Inner")));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Draw Fixture as a frame"));
    }

    [Fact]
    public void ADoubleClick_OpensACollapsedNamespace_AndItsFramesButtonClosesItAgain()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        string reading = Ns("Lattice.Core", "Lattice.Core.Reading");

        session.Window.DoubleClick(Surface(session).NodeElement(reading)!);
        session.PumpFrame();
        // The frame grows out of the node; its title's button is in reach once it has.
        session.PumpUntil(() => !Surface(session).IsMoving, TimeSpan.FromSeconds(30));
        Assert.DoesNotContain(reading, app.View.Collapsed);
        Assert.NotNull(app.Diagram.Container(reading));
        Assert.Equal(reading, app.Diagram.Node("type:Lattice.Core|Lattice.Core.Reading.AssemblyReader")!.Container);
        Assert.NotNull(Surface(session).NodeElement("type:Lattice.Core|Lattice.Core.Reading.AssemblyReader"));

        session.Window.FindByRole(AccessibilityRole.Button, "Collapse Reading")!.Click();
        session.PumpFrame();
        Assert.Contains(reading, app.View.Collapsed);
        Assert.Equal(reading, app.SelectedNode);
        Assert.Null(app.Diagram.Node("type:Lattice.Core|Lattice.Core.Reading.AssemblyReader"));
    }

    /// <summary>Shift and an arrow from a node: a reader hears each reference's other end and its kinds, which
    /// the lines show only by being dashed. Enter goes there, and does not drill into the node.</summary>
    [Fact]
    public void TheKeys_GoThroughANodesReferences_AndFollowOne()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        Surface(session).NodeElement(Ns("Lattice.Tests", "Lattice.Tests.Fixture"))!.Parent!.Focus();

        string? name = null;
        for (int i = 0; i < 50 && name?.StartsWith("To TypeGraph", StringComparison.Ordinal) != true; i++)
        {
            session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
            name = session.Window.Window.FocusedElement!.AccessibleName;
        }
        Assert.StartsWith("To TypeGraph", name, StringComparison.Ordinal);
        Assert.Matches(@"^Edge \d+ of \d+\. .*fields", session.Window.Window.FocusedElement!.AccessibleDescription);

        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame();
        Assert.Equal("type:Lattice.Core|Lattice.Core.TypeGraph", app.SelectedNode);
        Assert.Empty(Surface(session).ShownPath);
    }

    [Fact]
    public void ASelectedNode_ShowsItsReferences_AndOneOfThemSelectsItsNode()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        string fixture = Ns("Lattice.Tests", "Lattice.Tests.Fixture");

        session.Window.Click(Surface(session).NodeElement(fixture)!);
        session.PumpFrame();
        Assert.Equal(fixture, app.SelectedNode);
        Assert.Equal(fixture, Surface(session).SelectedNode);
        Assert.Equal("Fixture", session.Window.FindByAutomationId("lattice-details-name")!.Name);
        // Graphed holds a TypeGraph field, so the fixture uses Lattice.Core's TypeGraph.
        var uses = session.Window.Find(n => n.Role == AccessibilityRole.Button && n.Name?.StartsWith("TypeGraph:", StringComparison.Ordinal) == true);
        Assert.NotNull(uses);
        Assert.Contains("fields", uses!.Name, StringComparison.Ordinal);
        uses.Click();
        session.PumpFrame();
        Assert.Equal("type:Lattice.Core|Lattice.Core.TypeGraph", app.SelectedNode);

        session.Window.FindByRole(AccessibilityRole.Button, "Leave out")!.Click();
        session.PumpFrame();
        Assert.Null(app.SelectedNode);
        Assert.Null(app.Diagram.Node("type:Lattice.Core|Lattice.Core.TypeGraph"));
        Assert.Contains("type:Lattice.Core|Lattice.Core.TypeGraph", app.View.Excluded);
    }

    [Fact]
    public void TheFilter_ShowsWhatMatches_WithWhatHoldsIt()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());

        app.SetFilter("canvas");
        session.PumpFrame();
        var rows = app.TreeRows();
        Assert.Equal(["Lattice.Tests", "Fixture", "Canvas"], rows.Select(r => r.Item.Label));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Checkbox, "Include Canvas"));

        // A row picked selects the node it is drawn in: the collapsed namespace.
        app.PickRow(rows[2].Item);
        Assert.Equal(Ns("Lattice.Tests", "Lattice.Tests.Fixture"), app.SelectedNode);
    }

    [Fact]
    public void TheTreesKeys_WalkOpenAndInclude()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        var tree = session.Window.FindByAutomationId("lattice-tree")!.Element;
        tree.Focus();

        session.Window.PressKey(KeyCode.Down);           // Lattice.Core
        session.Window.PressKey(KeyCode.Left);           // closes it
        session.PumpFrame();
        Assert.Equal("asm:Lattice.Tests", app.TreeRows()[1].Item.Id);
        session.Window.PressKey(KeyCode.Down);           // Lattice.Tests
        session.Window.PressKey(KeyCode.Space);          // leaves it out
        session.PumpFrame();
        Assert.Contains("asm:Lattice.Tests", app.View.Excluded);
        session.Window.PressKey(KeyCode.Right);          // goes into it
        session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        Assert.Equal(RowKind.Namespace, app.TreeRows()[2].Item.Kind);
    }

    [Fact]
    public void External_AddsANodePerAssemblyNotRead()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        Assert.DoesNotContain(app.Diagram.Nodes, n => n.Id.StartsWith("ext:", StringComparison.Ordinal));

        session.Window.PressKey(KeyCode.E, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.True(app.View.ShowExternal);
        Assert.NotNull(app.Diagram.Node("ext:System.Runtime"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Hide external assemblies"));
    }

    [Fact]
    public void ReadingAgain_KeepsTheView()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        app.SetCollapsed(Ns("Lattice.Core", "Lattice.Core.Views"), false);
        var view = app.View;
        var shape = app.Diagram;

        session.Window.PressKey(KeyCode.F5);
        Finish(session, app);
        Assert.Equal(view, app.View);
        Assert.True(shape.SameShape(app.Diagram));
    }

    [Fact]
    public void WhatCannotBeOpened_SaysWhy()
    {
        var (session, app) = Host();
        using var _s = session;
        string text = _dir.File("notes.txt", "-");
        app.Open(text);
        session.PumpFrame();
        Assert.NotNull(session.Window.FindByText("Nothing could be opened"));
        Assert.Contains("Lattice opens", Assert.Single(app.Problems).Message, StringComparison.Ordinal);

        app.Open(Path.Combine(_dir.Path, "missing.slnx"));
        session.PumpFrame();
        Assert.Equal("there is no such file or folder", Assert.Single(app.Problems).Message);
    }

    [Fact]
    public void ASolutionWithProjectsNotBuilt_SaysSo_AndMsBuildCanBeAsked()
    {
        _dir.File("Core/Core.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><AssemblyName>Lattice.Core</AssemblyName><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>""");
        _dir.File("Unbuilt/Unbuilt.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>""");
        Directory.CreateDirectory(Path.Combine(_dir.Path, "Core/bin/Release/net11.0"));
        File.Copy(Core, Path.Combine(_dir.Path, "Core/bin/Release/net11.0/Lattice.Core.dll"));
        var sln = _dir.File("S.slnx", """<Solution><Project Path="Core/Core.csproj" /><Project Path="Unbuilt/Unbuilt.csproj" /></Solution>""");

        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, sln);
        Assert.Equal("Lattice.Core", Assert.Single(app.Graph.Assemblies).Name);
        Assert.Equal("Unbuilt", Assert.Single(app.Unbuilt).Name);
        Assert.Equal("1 project has no built assembly", session.Window.FindByAutomationId("lattice-problem-summary")!.Name);

        session.Window.FindByRole(AccessibilityRole.Button, "Ask MSBuild where the projects build")!.Click();
        session.PumpFrame();
        Assert.True(app.IsAskingMsBuild);
        Finish(session, app);
        Assert.False(app.IsAskingMsBuild);
        Assert.StartsWith("not built: no Unbuilt.dll", Assert.Single(app.Problems).Message, StringComparison.Ordinal);
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Button, "Ask MSBuild where the projects build"));

        session.Window.FindByRole(AccessibilityRole.Button, "Show the problems")!.Click();
        session.PumpFrame();
        Assert.NotNull(session.Window.FindByText("Unbuilt.csproj"));
    }

    [Fact]
    public void ABigFirstView_StartsWithEachAssemblyCollapsed()
    {
        var types = new List<string>();
        foreach (var asm in new[] { "A", "B" })
            for (int i = 0; i < 40; i++) types.Add($"{asm}|{asm}.N{i:00}.T");
        var graph = ViewTests.Graph([.. types], []);
        Assert.Equal(80, LatticeView.Build(graph, ViewSettings.Initial(graph)).Nodes.Count);

        var first = LatticeApp.FirstView(graph);
        Assert.Equal(["asm:A", "asm:B"], LatticeView.Build(graph, first).Nodes.Select(n => n.Id));
        Assert.Equal(ViewSettings.Initial(ViewTests.Graph(["A|A.X.T"], [])), LatticeApp.FirstView(ViewTests.Graph(["A|A.X.T"], [])) with { });
    }

    [Fact]
    public void IdsNameTheirAssembly()
    {
        Assert.Equal("A.B", LatticeApp.AssemblyOf("asm:A.B"));
        Assert.Equal("A.B", LatticeApp.AssemblyOf("ns:A.B/A.B.C"));
        Assert.Equal("A.B", LatticeApp.AssemblyOf("type:A.B|A.B.C.D"));
        Assert.Equal("System.Runtime", LatticeApp.AssemblyOf("ext:System.Runtime"));
    }

    [Fact]
    public void TheThemeAndWhereTheFolderWas_AreRemembered()
    {
        string bin = Bin();
        {
            var (session, app) = Host();
            using var _s = session;
            OpenAndWait(session, app, bin);
            session.Window.FindByRole(AccessibilityRole.Button, "Use the light theme")!.Click();
            session.PumpFrame();
        }
        var settings = new LatticeSettings(SettingsPath);
        Assert.True(settings.Data.Light);
        Assert.Equal(_dir.Path, settings.Data.LastFolder);
    }
}
