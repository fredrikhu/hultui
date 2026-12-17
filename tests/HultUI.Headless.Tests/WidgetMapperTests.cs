using HultUI.Core.Widgets;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The widget mapper (docs/design/WIDGETS.md §4): which of HultUI's layouts each part becomes, the calls
/// made on it, and what the widgets spike found Android needs (every container emptied first, nine
/// containers at most, a drawn check box before Android 12).
/// </summary>
public sealed class WidgetMapperTests
{
    private static readonly WidgetAction Add = WidgetAction.Background("add");
    private static readonly WidgetAction Toggle = WidgetAction.Background("toggle", "walk");

    private static MappedView Top(WidgetNode node, int level = 35) => Assert.Single(WidgetMapper.Map(node, level).Children);

    [Fact]
    public void TheTreeSitsInHultUIsRoot_WhichIsEmptiedFirst_AndTheTopPartFillsIt()
    {
        var root = WidgetMapper.Map(Widget.Column(Widget.Text("Today")), 35);

        Assert.Equal((WidgetViewKind.Root, "hultui_widget_root"), (root.Kind, root.Layout));
        Assert.Equal([WidgetCall.Empty.Instance], root.Calls);
        var top = Assert.Single(root.Children);
        Assert.Equal((WidgetViewKind.Container, "hultui_widget_column_fill"), (top.Kind, top.Layout));
        Assert.Equal(WidgetCall.Empty.Instance, top.Calls[0]);
    }

    [Fact]
    public void EveryContainer_IsEmptiedBeforeItsChildrenAreAdded()
    {
        var top = Top(Widget.Column(Widget.Row(Widget.Stack(Widget.Text("a")), Widget.Column(Widget.Text("b")))));

        var containers = top.All().Where(v => v.Kind == WidgetViewKind.Container).ToList();
        Assert.Equal(4, containers.Count);
        Assert.All(containers, c => Assert.Equal(WidgetCall.Empty.Instance, c.Calls[0]));
        Assert.All(top.All().Where(v => v.Kind != WidgetViewKind.Container), v => Assert.DoesNotContain(WidgetCall.Empty.Instance, v.Calls));
    }

    [Fact]
    public void AContainersLayout_FollowsItsParent_FillInTheRoot_WrapInARow_TheGivenWidthElsewhere()
    {
        var top = Top(Widget.Column(Widget.Row(Widget.Column(), Widget.Stack()), Widget.Stack(Widget.Row())));

        Assert.Equal("hultui_widget_column_fill", top.Layout);
        Assert.Equal("hultui_widget_row", top.Children[0].Layout);
        Assert.Equal(["hultui_widget_column_wrap", "hultui_widget_stack_wrap"], top.Children[0].Children.Select(c => c.Layout));
        Assert.Equal("hultui_widget_stack", top.Children[1].Layout);
        Assert.Equal("hultui_widget_row", top.Children[1].Children[0].Layout);
    }

    [Fact]
    public void AText_HasALayoutPerStyleAndColour_AndALineCountOnlyWhereItIsTwo()
    {
        var top = Top(Widget.Column(
            Widget.Text("Today").Style(WidgetTextStyle.Title),
            Widget.Text("3 left").Style(WidgetTextStyle.Caption).Color(WidgetColor.Muted).MaxLines(2)));

        Assert.Equal("hultui_widget_text_title_onsurface", top.Children[0].Layout);
        Assert.Equal([new WidgetCall.Text("Today")], top.Children[0].Calls);
        Assert.Equal("hultui_widget_text_caption_muted", top.Children[1].Layout);
        Assert.Equal([new WidgetCall.Text("3 left"), new WidgetCall.MaxLines(2)], top.Children[1].Calls);
    }

    [Fact]
    public void FromAndroid12_ACheckBoxIsReal_TheLauncherFlipsIt_AndTheIntentGetsTheNewState()
    {
        var check = Top(Widget.Check("Walk", true, Toggle), level: 31);

        Assert.Equal((WidgetViewKind.Check, "hultui_widget_check"), (check.Kind, check.Layout));
        Assert.Equal([new WidgetCall.Text("Walk"), new WidgetCall.Checked(true), new WidgetCall.CheckedChange(Toggle)], check.Calls);
    }

    [Fact]
    public void BeforeAndroid12_ACheckBoxIsDrawn_ATapCarriesTheStateItTurnsInto_AndTalkBackHearsTheState()
    {
        var off = Top(Widget.Check("Walk", false, Toggle), level: 29);
        var on = Top(Widget.Check("Walk", true, Toggle).Description("Walked today"), level: 30);

        Assert.Equal([new WidgetCall.Text("Walk"), new WidgetCall.Box(false), new WidgetCall.Click(Toggle, true), new WidgetCall.Description("Walk, not ticked")], off.Calls);
        Assert.Equal([new WidgetCall.Text("Walk"), new WidgetCall.Box(true), new WidgetCall.Click(Toggle, false), new WidgetCall.Description("Walked today")], on.Calls);
    }

    [Fact]
    public void AfterAPressOnADrawnCheckBox_WhatIsSaid_IsThatBoxsNewDescription_FoundByItsAction()
    {
        // The update replaces the pressed row, so the screen reader hears its new state through this.
        var tree = WidgetMapper.Map(Widget.Column(
            Widget.Check("Read", true, WidgetAction.Background("toggle", "read")),
            Widget.Check("Walk", false, Toggle),
            Widget.Button("Walk", WidgetAction.Background("toggle", "walk-later")),
            Widget.Text("Walk").OnTap(WidgetAction.Open("toggle", "walk"))), 29);

        Assert.Equal("Walk, not ticked", WidgetMapper.DrawnCheckDescription(tree, "toggle", "walk"));
        Assert.Equal("Read, ticked", WidgetMapper.DrawnCheckDescription(tree, "toggle", "read"));
        // Not a drawn box's action, or no box with it: nothing to say.
        Assert.Null(WidgetMapper.DrawnCheckDescription(tree, "toggle", "walk-later"));
        Assert.Null(WidgetMapper.DrawnCheckDescription(tree, "toggle", "gone"));
        Assert.Null(WidgetMapper.DrawnCheckDescription(tree, "toggle", null));
        // From 12 the box is real, and the screen reader hears the launcher flip it.
        var real = WidgetMapper.Map(Widget.Check("Walk", false, Toggle), 31);
        Assert.Null(WidgetMapper.DrawnCheckDescription(real, "toggle", "walk"));
    }

    [Fact]
    public void AButtonOrCheckBoxsOwnActionWins_OverATapSetOnIt_ElseATapIsAClick()
    {
        var open = WidgetAction.Open("today");
        var top = Top(Widget.Column(Widget.Button("+1", Add).OnTap(open), Widget.Text("Count").OnTap(open)).OnTap(open));

        Assert.Equal([new WidgetCall.Text("+1"), new WidgetCall.Click(Add, null)], top.Children[0].Calls);
        Assert.Equal([new WidgetCall.Text("Count"), new WidgetCall.Click(open, null)], top.Children[1].Calls);
        Assert.Equal(new WidgetCall.Click(open, null), top.Calls[^1]);
    }

    [Fact]
    public void WhatEveryPartTakes_ComesAfterItsOwnCalls()
    {
        var text = Top(Widget.Text("Hi").Padding(4).Background(WidgetColor.Accent).Description("Hello"));

        Assert.Equal([new WidgetCall.Text("Hi"), new WidgetCall.Padding(4), new WidgetCall.Background(WidgetColor.Accent), new WidgetCall.Description("Hello")], text.Calls);
    }

    [Theory]
    [InlineData(WidgetLayout.Column, WidgetAlign.Center, WidgetMapper.CenterHorizontal)]
    [InlineData(WidgetLayout.Column, WidgetAlign.End, WidgetMapper.End)]
    [InlineData(WidgetLayout.Row, WidgetAlign.Center, WidgetMapper.CenterVertical)]
    [InlineData(WidgetLayout.Row, WidgetAlign.End, WidgetMapper.Bottom)]
    public void Alignment_IsGravityAcrossTheDirection_SetOnlyWhereItIsntTheStart(WidgetLayout layout, WidgetAlign align, int gravity)
    {
        var container = layout == WidgetLayout.Column ? Widget.Column() : Widget.Row();

        Assert.Equal([WidgetCall.Empty.Instance, new WidgetCall.Gravity(gravity)], Top(container.Align(align)).Calls);
        Assert.Equal([WidgetCall.Empty.Instance], Top(container).Calls);
    }

    [Theory]
    [InlineData(WidgetAlign.Center, WidgetMapper.CenterHorizontal | WidgetMapper.CenterVertical)]
    [InlineData(WidgetAlign.End, WidgetMapper.End | WidgetMapper.Bottom)]
    public void AnAlignedStack_PutsEachChildInACellAsBigAsItself_WhoseGravityPlacesIt(WidgetAlign align, int gravity)
    {
        var stack = Top(Widget.Stack(Widget.Text("a"), Widget.Text("b")).Align(align));
        var plain = Top(Widget.Stack(Widget.Text("a"), Widget.Text("b")));

        Assert.Equal([WidgetCall.Empty.Instance], stack.Calls);
        Assert.All(stack.Children, cell =>
        {
            Assert.Equal((WidgetViewKind.Container, WidgetMapper.StackCellLayout), (cell.Kind, cell.Layout));
            Assert.Equal([WidgetCall.Empty.Instance, new WidgetCall.Gravity(gravity)], cell.Calls);
            Assert.Equal(WidgetViewKind.Text, Assert.Single(cell.Children).Kind);
        });
        // At the start, a FrameLayout's own placement: no cells.
        Assert.All(plain.Children, child => Assert.Equal(WidgetViewKind.Text, child.Kind));
    }

    [Fact]
    public void AnAlignedStack_CountsTwice_TowardsTheNestingLimit()
    {
        static WidgetNode InEightColumns(WidgetNode node)
        {
            for (int i = 0; i < 8; i++) node = Widget.Column(node);
            return node;
        }

        // The ninth container is the stack: aligned, its cells would be the tenth level.
        var e = Assert.Throws<ArgumentException>(() => WidgetMapper.Map(InEightColumns(Widget.Stack(Widget.Text("leaf")).Align(WidgetAlign.Center)), 35, "W"));
        Assert.Contains("W nests 10 rows, columns and stacks", e.Message);
        Assert.Contains("an aligned stack counts twice", e.Message);
        // Unaligned, nine containers: root, nine and the leaf.
        Assert.Equal(11, WidgetMapper.Map(InEightColumns(Widget.Stack(Widget.Text("leaf"))), 35).Depth);
    }

    [Fact]
    public void SpacersAndBars_TakeTheRowsWidth_OrTheColumnsHeight()
    {
        var top = Top(Widget.Column(Widget.Row(Widget.Spacer(), Widget.Progress(0.25)), Widget.Spacer(), Widget.Progress(0.5)));

        Assert.Equal(["hultui_widget_spacer_row", "hultui_widget_progress_row"], top.Children[0].Children.Select(c => c.Layout));
        Assert.Equal([new WidgetCall.Progress(25)], top.Children[0].Children[1].Calls);
        Assert.Equal("hultui_widget_spacer_column", top.Children[1].Layout);
        Assert.Equal("hultui_widget_progress", top.Children[2].Layout);
    }

    [Fact]
    public void AnImage_HasALayoutPerSize_AndCarriesItsSource()
    {
        var image = WidgetImage.FromEncoded([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var top = Top(Widget.Image(image, WidgetImageSize.Poster).Description("A poster"));

        Assert.Equal((WidgetViewKind.Image, "hultui_widget_image_poster"), (top.Kind, top.Layout));
        Assert.Equal([new WidgetCall.Image(image, WidgetImageSize.Poster), new WidgetCall.Description("A poster")], top.Calls);
    }

    [Fact]
    public void NineNestedContainers_AreTaken_TheTenthIsRefused_WithItsPath()
    {
        static WidgetNode Nested(int depth)
        {
            WidgetNode node = Widget.Text("leaf");
            for (int i = 0; i < depth; i++) node = Widget.Column(Widget.Spacer(), node);
            return node;
        }

        // Root, nine containers and a leaf: what the spike found Android takes.
        Assert.Equal(11, WidgetMapper.Map(Nested(9), 35).Depth);
        var e = Assert.Throws<ArgumentException>(() => WidgetMapper.Map(Nested(10), 35, "TodayWidget"));
        Assert.Contains("TodayWidget nests 10 rows, columns and stacks at Column[1] > Column[1] > ", e.Message);
        Assert.Contains("Android takes 9", e.Message);
    }

    [Theory]
    [InlineData(172, 224, 160, 190)] // a 2 × 2 on the API 35 emulator: the large tree
    [InlineData(130, 198, 110, 50)]  // a 2 × 2 on API 29, portrait: only the small one fits
    [InlineData(203, 125, 160, 100)] // a 3 × 2 on API 29, landscape
    [InlineData(100, 40, 110, 50)]   // none fits: the smallest
    public void ASizeIsChosen_AsAndroid12sSizeMapChoosesIt(float width, float height, float chosenWidth, float chosenHeight)
    {
        WidgetSize[] sizes = [new(110, 50), new(160, 100), new(160, 190)];

        Assert.Equal(new WidgetSize(chosenWidth, chosenHeight), WidgetMapper.Choose(sizes, width, height));
    }

    [Fact]
    public void AContentsSizes_AreOneToSixteen_Positive_NoneTwice()
    {
        Assert.Throws<ArgumentException>(() => WidgetMapper.CheckSizes([], "W"));
        Assert.Throws<ArgumentException>(() => WidgetMapper.CheckSizes(null, "W"));
        Assert.Throws<ArgumentException>(() => WidgetMapper.CheckSizes([.. Enumerable.Range(1, 17).Select(i => new WidgetSize(i, i))], "W"));
        Assert.Throws<ArgumentException>(() => WidgetMapper.CheckSizes([new(0, 10)], "W"));
        Assert.Throws<ArgumentException>(() => WidgetMapper.CheckSizes([new(float.PositiveInfinity, 10)], "W"));
        var e = Assert.Throws<ArgumentException>(() => WidgetMapper.CheckSizes([new(10, 10), new(10, 10)], "TodayWidget"));
        Assert.Contains("TodayWidget lists 10 × 10 dp twice", e.Message);
        Assert.Equal(2, WidgetMapper.CheckSizes([new(10, 10), new(20, 10)], "W").Count);
    }
}
