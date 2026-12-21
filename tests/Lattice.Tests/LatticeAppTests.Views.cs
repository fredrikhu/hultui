using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Lattice.Core;
using Lattice.Core.Views;
using Xunit;

namespace Lattice.Tests;

// Step 7b: drilling down with the breadcrumbs, the kinds filter, the views saved per solution and
// reduced motion.
public sealed partial class LatticeAppTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    /// <summary>Focuses the diagram's own focus target for node <paramref name="id"/>: the host its card is in.</summary>
    private static void FocusNode(HeadlessSession session, string id)
    {
        for (Element? e = Surface(session).NodeElement(id); e is not null; e = e.Parent)
            if (e.IsFocusable)
            {
                e.Focus();
                session.PumpFrame();
                return;
            }
        Assert.Fail($"{id} has no focus target");
    }

    private static void Settle(HeadlessSession session)
    {
        session.PumpFrame();
        session.PumpUntil(() => !Surface(session).IsDrilling && !Surface(session).IsMoving, Wait);
    }

    private static string? Here(HeadlessSession session) => session.Window.FindByAutomationId("lattice-crumb-here")?.Name;

    [Fact]
    public void AFramesDrillButton_ShowsItOnItsOwn_EnterGoesFurther_AndTheBreadcrumbsAndBackspaceLeadBack()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        string reading = Ns("Lattice.Core", "Lattice.Core.Reading");
        Assert.Equal("bin", Here(session));
        Assert.False(session.Window.FindByRole(AccessibilityRole.Button, "Back out a level")!.IsEnabled);

        session.Window.FindByRole(AccessibilityRole.Button, "Drill into Lattice.Core")!.Click();
        Settle(session);
        Assert.Equal(["asm:Lattice.Core"], app.DrillPath);
        Assert.Equal(["asm:Lattice.Core"], Surface(session).ShownPath);
        Assert.Equal("Lattice.Core", Here(session));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Back to bin"));
        // The frame drilled into neither drills nor collapses; Lattice.Tests, which uses its types, is outside.
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Button, "Drill into Lattice.Core"));
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Button, "Collapse Lattice.Core"));
        var tests = Assert.IsType<ViewNode>(app.Diagram.Node("asm:Lattice.Tests")!.Data);
        Assert.True(tests.Outside);
        Assert.NotNull(session.Window.Find(n => n.Role == AccessibilityRole.ListItem
            && n.Name?.StartsWith("Lattice.Tests, assembly", StringComparison.Ordinal) == true
            && n.Name.EndsWith(", outside Lattice.Core", StringComparison.Ordinal)));

        // Enter on a collapsed namespace inside drills into it, named after the step before.
        FocusNode(session, reading);
        session.Window.PressKey(KeyCode.Enter);
        Settle(session);
        Assert.Equal(["asm:Lattice.Core", reading], app.DrillPath);
        Assert.Equal("Reading", Here(session));
        Assert.NotNull(app.Diagram.Node("type:Lattice.Core|Lattice.Core.Reading.AssemblyReader"));
        Assert.Null(app.Diagram.Node(reading));

        // A step of the trail goes back to it, and Backspace in the diagram backs out one more.
        session.Window.FindByRole(AccessibilityRole.Button, "Back to Lattice.Core")!.Click();
        Settle(session);
        Assert.Equal(["asm:Lattice.Core"], app.DrillPath);
        FocusNode(session, reading);
        session.Window.PressKey(KeyCode.Backspace);
        Settle(session);
        Assert.Empty(app.DrillPath);
        Assert.Empty(Surface(session).ShownPath);
        Assert.Equal("bin", Here(session));
    }

    [Fact]
    public void AnOutsideNode_DrillsInOnADoubleClick_AltLeftBacksOut_AndTheFramesAroundStayOpen()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        app.DrillInto("asm:Lattice.Core");
        Settle(session);

        session.Window.DoubleClick(Surface(session).NodeElement("asm:Lattice.Tests")!);
        Settle(session);
        Assert.Equal(["asm:Lattice.Core", "asm:Lattice.Tests"], app.DrillPath);
        Assert.True(Assert.IsType<ViewNode>(app.Diagram.Node("asm:Lattice.Core")!.Data).Outside);
        // Not expanded in place: the view was a drill, and the settings are as they were.
        Assert.DoesNotContain("asm:Lattice.Core", app.View.Collapsed);

        session.Window.PressKey(KeyCode.Left, KeyModifiers.Alt);
        Settle(session);
        Assert.Equal(["asm:Lattice.Core"], app.DrillPath);

        // Space on the frame drilled into, or a drill into it again, changes nothing.
        var view = app.View;
        app.Toggle("asm:Lattice.Core");
        app.DrillInto("asm:Lattice.Core");
        Assert.Equal(view, app.View);
        Assert.Equal(["asm:Lattice.Core"], app.DrillPath);

        // Back to the top while a drill is still on its way in: the surface puts in the view it
        // was going to, which the window has left, and its cards are made from that view.
        app.DrillInto("asm:Lattice.Tests");
        session.PumpFrame();
        Assert.True(Surface(session).IsDrilling);
        app.DrillTo(0);
        Settle(session);
        Assert.Empty(Surface(session).ShownPath);

        // Left out, the drilled container has nothing to show: the view goes back up.
        app.DrillInto("asm:Lattice.Core");
        Settle(session);
        app.SetIncluded("asm:Lattice.Core", false);
        session.PumpFrame();
        Assert.Empty(app.DrillPath);
    }

    [Fact]
    public void TheKindsFilter_DrawsOnlyTheKindsTicked()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        app.SetCollapsed(Ns("Lattice.Tests", "Lattice.Tests.Fixture"), false);
        session.PumpFrame();
        int all = app.Diagram.Edges.Count;
        var button = () => session.Window.FindByAutomationId("lattice-kinds")!;
        Assert.Equal("Kinds of reference: all", button().Name);

        button().Click();
        session.PumpFrame();
        session.Window.FindByRole(AccessibilityRole.Button, "Draw only inheritance")!.Click();
        session.PumpFrame();
        const RefKind inheritance = RefKind.Inherits | RefKind.Implements;
        Assert.Equal(inheritance, app.View.Kinds);
        Assert.True(app.Diagram.Edges.Count is > 0 and var n && n < all, $"{app.Diagram.Edges.Count} of {all}");
        Assert.All(app.Diagram.Edges, e => Assert.Equal(RefKind.None, (RefKind)e.Tag! & ~inheritance));
        // Circle : Shape stays; the fixture's fields and calls go.
        Assert.Contains(app.Diagram.Edges, e => e.From == "type:Lattice.Tests|Lattice.Tests.Fixture.Circle" && e.To == "type:Lattice.Tests|Lattice.Tests.Fixture.Shape");

        // A box of its own, with the popover still open.
        session.Window.FindByRole(AccessibilityRole.Checkbox, "Inherits")!.Click();
        session.PumpFrame();
        Assert.Equal(RefKind.Implements, app.View.Kinds);
        Assert.Equal("Kinds of reference: 1 of 8 kinds", button().Name);
        session.Window.FindByRole(AccessibilityRole.Button, "Draw every kind")!.Click();
        session.PumpFrame();
        Assert.Equal(RefKind.All, app.View.Kinds);
        Assert.Equal(all, app.Diagram.Edges.Count);
    }

    [Fact]
    public void TheView_IsRememberedPerSolution_AndViewsSavedByNameComeBack()
    {
        string bin = Bin();
        string reading = Ns("Lattice.Core", "Lattice.Core.Reading");
        ViewSettings left;
        {
            var (session, app) = Host();
            using var _s = session;
            OpenAndWait(session, app, bin, withTests: false);
            var first = app.View;
            app.SetCollapsed(reading, false);
            app.SetKinds(RefKind.Calls | RefKind.Creates);
            app.DrillInto("asm:Lattice.Core");
            Settle(session);
            left = app.View;

            // Named from the popover: its field has the keyboard when it opens.
            session.Window.FindByAutomationId("lattice-views")!.Click();
            session.PumpFrame();
            session.Window.TypeText("Calls in Core");
            session.Window.PressKey(KeyCode.Enter);
            session.PumpFrame();
            Assert.Equal(["Calls in Core"], app.NamedViews.Select(v => v.Name));
            Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Button, "Show Calls in Core"));

            session.Window.FindByRole(AccessibilityRole.Button, "Start over")!.Click();
            Settle(session);
            Assert.Equal(first, app.View);
            Assert.Empty(app.DrillPath);

            app.ApplyView("Calls in Core");
            Settle(session);
            Assert.Equal(left, app.View);
            Assert.Equal(["asm:Lattice.Core"], app.DrillPath);
            Assert.Equal(["asm:Lattice.Core"], Surface(session).ShownPath);
        }
        Assert.Single(Directory.GetFiles(Path.Combine(_dir.Path, "settings", "views"), "*.json"));

        {
            // Opened again, it is where it was left, with the view saved by name.
            var (session, app) = Host();
            using var _s = session;
            OpenAndWait(session, app, bin, withTests: false);
            Assert.Equal(left, app.View);
            Assert.Equal(["asm:Lattice.Core"], app.DrillPath);
            Assert.NotNull(app.Diagram.Container(reading));
            Assert.Equal(["Calls in Core"], app.NamedViews.Select(v => v.Name));

            session.Window.FindByAutomationId("lattice-views")!.Click();
            session.PumpFrame();
            session.Window.FindByRole(AccessibilityRole.Button, "Delete Calls in Core")!.Click();
            session.PumpFrame();
            Assert.Empty(app.NamedViews);
        }
    }

    [Fact]
    public void ReducedMotion_IsAToolbarToggle_AndTheDiagramJumps()
    {
        var (session, app) = Host();
        using var _s = session;
        OpenAndWait(session, app, Bin());
        string reading = Ns("Lattice.Core", "Lattice.Core.Reading");
        var toggle = () => session.Window.FindByRole(AccessibilityRole.Button, "Reduce motion")!;
        Assert.False(toggle().IsToggled);

        toggle().Click();
        session.PumpFrame();
        Assert.True(app.ReducedMotion);
        Assert.True(toggle().IsToggled);
        Assert.True(new LatticeSettings(SettingsPath).Data.ReducedMotion);

        session.Window.DoubleClick(Surface(session).NodeElement(reading)!);
        session.PumpFrame();
        Assert.False(Surface(session).IsMoving);
        Assert.NotNull(Surface(session).NodeElement("type:Lattice.Core|Lattice.Core.Reading.AssemblyReader"));

        app.DrillInto(reading);
        session.PumpFrame();
        Assert.False(Surface(session).IsDrilling);
        Assert.Equal([reading], Surface(session).ShownPath);
    }
}
