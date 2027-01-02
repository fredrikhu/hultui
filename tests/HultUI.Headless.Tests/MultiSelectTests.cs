using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>The dropdown with several choices: its list stays open while rows are ticked, each tick counts at
/// once, and the closed field says what is chosen in the room it has. What it has in common with the dropdown
/// (opening, placing, dismissing) is in <see cref="DropdownTests"/>.</summary>
public class MultiSelectTests
{
    private static readonly string[] Labels = ["bug", "design", "docs", "performance"];

    private static HeadlessSession Show(Element element, bool record = false)
    {
        var session = HeadlessSession.Create(500, 400, options: new HeadlessOptions { RecordDrawCalls = record });
        session.Window.SetRoot(Flex.Column(gap: 12).Padding(new Thickness(20)).AlignItems(AlignItems.FlexStart).Children(
            element, Button.New("After")));
        session.PumpFrame();
        return session;
    }

    private static ContextMenuElement List(HeadlessSession session) =>
        Assert.IsAssignableFrom<ContextMenuElement>(Assert.Single(session.Window.OverlayContents));

    private static void ClickRow(HeadlessSession session, MultiSelectElement field, int index)
    {
        var box = field.WindowBorderBox;
        session.Window.Click(box.X + 15, box.Bottom + 2 + List(session).ItemTop(index) + 4);
        session.PumpFrame();
    }

    // ──── Pointer ────

    [Fact]
    public void ClicksTickRows_AndTheListStaysOpen()
    {
        var told = new List<IReadOnlyList<int>>();
        var labels = MultiSelect.New(Labels).Changed(told.Add);
        using var session = Show(labels);

        session.Window.Click(labels);
        session.PumpFrame();
        ClickRow(session, labels, 2);
        ClickRow(session, labels, 0);
        Assert.True(labels.IsOpen);
        Assert.Equal([0, 2], labels.SelectedIndices);
        Assert.Equal(["bug", "docs"], labels.SelectedItems);
        ClickRow(session, labels, 2);
        Assert.Equal([0], labels.SelectedIndices);
        Assert.Equal([[2], [0, 2], [0]], told);   // each as it was then: what was handed out stays

        session.Window.Click(labels);             // the field again closes it, and takes nothing back
        session.PumpFrame();
        Assert.False(labels.IsOpen);
        Assert.Equal([0], labels.SelectedIndices);
        Assert.Equal(3, told.Count);
    }

    [Fact]
    public void AFinger_TicksRows()
    {
        var labels = MultiSelect.New(Labels);
        using var session = Show(labels);
        session.Window.Tap(labels);
        session.PumpFrame();
        var box = labels.WindowBorderBox;
        session.Window.Tap(box.X + 15, box.Bottom + 2 + List(session).ItemTop(1) + 4);
        session.Window.Tap(box.X + 15, box.Bottom + 2 + List(session).ItemTop(3) + 4);
        session.PumpFrame();
        Assert.True(labels.IsOpen);
        Assert.Equal([1, 3], labels.SelectedIndices);
    }

    // ──── Keys ────

    [Fact]
    public void SpaceAndEnter_Tick_EscapeCloses()
    {
        var told = new List<IReadOnlyList<int>>();
        var labels = MultiSelect.New(Labels).Changed(told.Add);
        using var session = Show(labels);
        labels.Focus();

        session.Window.PressKey(KeyCode.Down);    // opens
        session.Window.PressKey(KeyCode.Down);
        session.Window.PressKey(KeyCode.Space);
        session.Window.PressKey(KeyCode.Down);
        session.Window.PressKey(KeyCode.Enter);
        session.Window.PressKey(KeyCode.Space);   // and off again
        Assert.True(labels.IsOpen);
        Assert.Equal([0], labels.SelectedIndices);
        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrame();
        Assert.False(labels.IsOpen);
        Assert.Equal([0], labels.SelectedIndices);
        Assert.Equal(3, told.Count);
        Assert.Same(labels, session.Window.Window.FocusedElement);
    }

    [Fact]
    public void CtrlA_TicksAll_AndThenNone()
    {
        var told = new List<int>();
        var labels = MultiSelect.New(Labels, [1]).Changed(chosen => told.Add(chosen.Count));
        using var session = Show(labels);
        labels.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        Assert.Equal([4, 0], told);
        Assert.True(labels.IsOpen);
        session.Window.PressKey(KeyCode.Up, KeyModifiers.Alt);
        Assert.False(labels.IsOpen);
    }

    /// <summary>The list opens at the first tick, and letters go to the row that begins with them. A space
    /// within a name that is being typed is part of it, not a tick.</summary>
    [Fact]
    public void TypingFindsARow_WithSpacesInItsName()
    {
        var who = MultiSelect.New(["Ada Lovelace", "Alan Kay", "Alan Turing", "Grace Hopper"], [3]);
        using var session = Show(who);
        who.Focus();
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal(3, List(session).HoveredIndex);
        foreach (var key in new[] { KeyCode.A, KeyCode.L, KeyCode.A, KeyCode.N, KeyCode.Space, KeyCode.T }) session.Window.PressKey(key);
        Assert.Equal(2, List(session).HoveredIndex);
        Assert.Equal([3], who.SelectedIndices);
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal([2, 3], who.SelectedIndices);
    }

    [Fact]
    public void TabLeavesIt_AndClosesTheList()
    {
        var labels = MultiSelect.New(Labels);
        using var session = Show(labels);
        labels.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.False(labels.IsOpen);
        Assert.IsType<ButtonElement>(session.Window.Window.FocusedElement);
    }

    // ──── What the field shows ────

    private static List<string> Drawn(HeadlessSession session)
    {
        session.PumpFrames(2);
        session.Window.RenderLog.Clear();
        session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
        return [.. session.Window.RenderLog.Named("DrawText").Select(o => o.Args.Split('"')[1])];
    }

    [Fact]
    public void ItShowsTheNames_OrHowMany_WhereTheyDoNotFit()
    {
        var labels = MultiSelect.New(Labels).Width(160);
        labels.Placeholder = "Any label";
        using var session = Show(labels, record: true);
        Assert.Contains("Any label", Drawn(session));
        labels.SelectedIndices = [1, 0];
        Assert.Contains("bug, design", Drawn(session));
        labels.SelectedIndices = [0, 1, 2, 3];
        Assert.Contains("4 selected", Drawn(session));
        labels.Width(400);
        labels.MarkLayoutDirty();
        Assert.Contains("bug, design, docs, performance", Drawn(session));
        labels.Summarize(chosen => chosen.Count == Labels.Length ? "All labels" : $"{chosen.Count} of {Labels.Length}");
        Assert.Contains("All labels", Drawn(session));
        labels.SelectedIndices = [0];
        Assert.Contains("1 of 4", Drawn(session));
    }

    /// <summary>What is chosen changes in the open list and not the field's width: the list would move away from
    /// under the pointer.</summary>
    [Fact]
    public void ItsWidthIsTheSame_WhateverIsChosen()
    {
        var labels = MultiSelect.New(Labels);
        using var session = Show(labels);
        float width = labels.Layout.AbsoluteBorderBox.Width;
        foreach (int[] chosen in new int[][] { [0], [0, 1, 2], [0, 1, 2, 3], [] })
        {
            labels.SelectedIndices = chosen;
            session.PumpFrames(2);
            Assert.Equal(width, labels.Layout.AbsoluteBorderBox.Width);
        }
    }

    // ──── The choice from code ────

    [Fact]
    public void IndicesFromCode_AreOrdered_Distinct_AndWithinTheItems()
    {
        int told = 0;
        var labels = MultiSelect.New(Labels, [3, 1, 3, 9, -1]).Changed(_ => told++);
        Assert.Equal([1, 3], labels.SelectedIndices);
        labels.Items = ["bug", "design"];
        Assert.Equal([1], labels.SelectedIndices);
        labels.SelectedIndices = [];
        Assert.Empty(labels.SelectedItems);
        Assert.Equal(0, told);
    }

    private sealed class Page : Component
    {
        public IReadOnlyList<string> Items = Labels;
        public IReadOnlyList<int> Chosen = [];
        public void Refresh() => MarkDirty();
        // The list of items is made anew in each build, as an app that maps its own things to names does.
        public override Element Build() => MultiSelect.New([.. Items], Chosen).Changed(chosen => { Chosen = chosen; MarkDirty(); });
    }

    [Fact]
    public void Rebuilt_TheListTheUserTicksInStaysOpen_UntilItsItemsAreOthers()
    {
        var page = new Page();
        using var session = Show(page.Mount());
        var labels = LayoutProbe.Descendants<MultiSelectElement>(session.Window.Window.Root!).Single();
        session.Window.Click(labels);
        session.PumpFrames(2);
        var list = List(session);
        ClickRow(session, labels, 1);
        ClickRow(session, labels, 3);
        session.PumpFrames(2);
        Assert.Equal([1, 3], page.Chosen);
        Assert.Equal([1, 3], labels.SelectedIndices);
        Assert.True(labels.IsOpen);
        Assert.Same(list, List(session));

        page.Items = ["bug", "design"];
        page.Refresh();
        session.PumpFrames(2);
        Assert.False(labels.IsOpen);
        Assert.Equal([1], labels.SelectedIndices);
    }

    // ──── Screen readers ────

    /// <summary>The field is a combo box whose value is the names, also where it draws how many; the open list
    /// says which rows are ticked, and the reader is on the current one.</summary>
    [Fact]
    public void AReader_HearsTheNames_AndTheTickedRows()
    {
        var labels = MultiSelect.New(Labels, [0, 1, 2]).AccessibleName("Labels").Width(120);
        using var session = Show(labels);
        HeadlessElement Field() => session.Window.FindByRole(AccessibilityRole.ComboBox, "Labels")!;
        Assert.Equal("bug, design, docs", Field().Value);
        labels.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);

        var source = (IAccessibleItemSource)List(session);
        Assert.True(source.CanSelectMultiple);
        Assert.Equal([0, 1, 2], source.SelectedIndices);
        Assert.Equal(0, source.CurrentIndex);
        session.Window.PressKey(KeyCode.Down);
        session.Window.PressKey(KeyCode.Space);
        session.PumpFrames(2);
        Assert.Equal(1, source.CurrentIndex);
        Assert.Equal([0, 2], source.SelectedIndices);
        Assert.Equal("bug, docs", Field().Value);
    }

    [Fact]
    public void AReader_OpensIt_AndTicksRows()
    {
        var told = new List<IReadOnlyList<int>>();
        var labels = MultiSelect.New(Labels, [1]).AccessibleName("Labels").Changed(told.Add);
        using var session = Show(labels);
        var router = session.Window.InstallActionRouter();
        router.ExpandCollapseElement(labels.Id, true);
        session.PumpFrames(2);
        Assert.True(labels.IsOpen);
        var list = List(session);

        var windows = new UiaHostBridge(session.Window.Window, (AccessibilityActionRouter)router);
        windows.SetItemSelected(list.Id, 3, true);
        session.PumpFrames(2);
        windows.SetItemSelected(list.Id, 1, false);
        session.PumpFrames(2);
        router.InvokeElement(VirtualItemId.For(list.Id, 0));
        session.PumpFrames(2);
        Assert.Equal([[1, 3], [3], [0, 3]], told);
        Assert.True(labels.IsOpen);
        router.ExpandCollapseElement(labels.Id, false);
        session.PumpFrames(2);
        Assert.False(labels.IsOpen);
    }

    // ──── Tests of an app ────

    [Fact]
    public void ALocator_ChoosesSeveral()
    {
        int told = 0;
        var labels = MultiSelect.New(Labels, [0, 1]).AccessibleName("Labels").Changed(_ => told++);
        using var session = Show(labels);
        var field = session.GetByRole(AccessibilityRole.ComboBox, "Labels");
        field.SelectOptions(["performance", "design"]);
        Assert.Equal([1, 3], labels.SelectedIndices);
        Assert.Equal(2, told);
        Assert.False(labels.IsOpen);
        field.SelectOptions([]);
        Assert.Empty(labels.SelectedIndices);
        Assert.Contains("\"bug\", \"design\"", Assert.Throws<InvalidOperationException>(() => field.SelectOptions(["tests"])).Message);
        Assert.Contains("SelectOptions", Assert.Throws<InvalidOperationException>(() => field.SelectOption("bug")).Message);
    }
}
