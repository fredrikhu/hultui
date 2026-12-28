using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Testing;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// Tab goes on from the last click, as in a browser (docs/FOCUS.md, "Where Tab goes on from"). A click on
/// anything that takes no focus cleared it, and the next Tab went to the window's first control.
/// </summary>
public class TabFromPressTests
{
    private static HeadlessSession Show(Element root, int width = 400, int height = 400)
    {
        var session = HeadlessSession.Create(width, height);
        session.Window.SetRoot(root);
        session.PumpFrame();
        return session;
    }

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static Element? Tab(HeadlessSession session, bool back = false)
    {
        session.Window.PressKey(KeyCode.Tab, back ? KeyModifiers.Shift : KeyModifiers.None);
        session.PumpFrame();
        return Focused(session);
    }

    private static ButtonElement[] Buttons(int count) =>
        [.. Enumerable.Range(1, count).Select(i => Button.New($"Button {i}").Height(Dimension.Px(30)).FlexShrink(0))];

    private static TextElement Label(string text) => TextB.New(text).Height(Dimension.Px(20)).FlexShrink(0);

    [Fact]
    public void AClickOnText_LeavesTabThere()
    {
        var b = Buttons(4);
        var text = Label("Some text");
        using var session = Show(Flex.Column().Children(b[0], b[1], text, b[2], b[3]));

        session.Window.Click(text);
        Assert.Null(Focused(session));
        Assert.Same(b[2], Tab(session));
        Assert.Same(b[3], Tab(session));

        session.Window.Click(text);
        Assert.Same(b[1], Tab(session, back: true));
        Assert.Same(b[0], Tab(session, back: true));
    }

    /// <summary>The focus the click took away counts for nothing: where the click was does.</summary>
    [Fact]
    public void AClickTakesTheFocusAway_AndItsPlace()
    {
        var b = Buttons(4);
        var text = Label("Some text");
        using var session = Show(Flex.Column().Children(b[0], b[1], text, b[2], b[3]));

        session.Window.Click(b[0]);
        Assert.Same(b[1], Tab(session));
        session.Window.Click(b[3]);
        session.Window.Click(text);
        Assert.Same(b[2], Tab(session));
    }

    [Fact]
    public void PastTheLastControl_TabComesRoundToTheFirst_OrLeavesToTheHost()
    {
        var b = Buttons(2);
        Element above = Label("Above"), below = Label("Below");
        using var session = Show(Flex.Column().Children(above, b[0], b[1], below));

        session.Window.Click(below);
        Assert.False(session.Window.Window.MoveFocus(forward: true, wrap: false));
        Assert.Null(Focused(session));
        Assert.Same(b[0], Tab(session));

        session.Window.Click(above);
        Assert.False(session.Window.Window.MoveFocus(forward: false, wrap: false));
        Assert.Same(b[1], Tab(session, back: true));
    }

    /// <summary>A host hands the focus in at an end, wherever the last click was.</summary>
    [Fact]
    public void FocusEdge_IsAnEnd_WhereverTheClickWas()
    {
        var b = Buttons(3);
        var text = Label("Some text");
        using var session = Show(Flex.Column().Children(b[0], text, b[1], b[2]));

        session.Window.Click(text);
        Assert.True(session.Window.Window.FocusEdge(first: true));
        Assert.Same(b[0], Focused(session));
        session.Window.Click(text);
        Assert.True(session.Window.Window.FocusEdge(first: false));
        Assert.Same(b[2], Focused(session));
    }

    /// <summary>Between two controls of a box, and beside one: on from there, not from the box's first.</summary>
    [Theory]
    [InlineData(200, 45, 1)]    // in the gap under the first
    [InlineData(200, 85, 2)]
    [InlineData(150, 65, 2)]    // beside the second
    [InlineData(5, 65, 1)]      // before it, on its line
    [InlineData(200, 5, 0)]     // above all of them
    [InlineData(200, 380, 0)]   // under all of them: round to the first
    public void AClickOnABoxsOwnGround_GoesByWhereItWas(float x, float y, int next)
    {
        var b = Buttons(3);
        foreach (var button in b) button.Width(Dimension.Px(100));
        // At 10–40, 50–80 and 90–120, from 20 to 120 across.
        using var session = Show(Flex.Column(gap: 10).AlignItems(AlignItems.FlexStart).Height(Dimension.Percent(100))
            .Padding(new Thickness(10, 0, 0, 20)).Children(b));
        Assert.Equal(new Rect(20, 50, 100, 30), b[1].WindowBorderBox);

        session.Window.Click(x, y);
        Assert.Null(Focused(session));
        Assert.Same(b[next], Tab(session));
    }

    [Fact]
    public void AClickInARow_GoesByWhereItWas()
    {
        var b = Buttons(4);
        foreach (var button in b) button.Width(Dimension.Px(50));
        using var session = Show(Flex.Column().Children(
            Flex.Row(gap: 20).Height(Dimension.Px(30)).Children(b[0], b[1], b[2]), b[3]));

        session.Window.Click(60, 15);   // between the first and the second
        Assert.Same(b[1], Tab(session));
        session.Window.Click(300, 15);  // past the third
        Assert.Same(b[3], Tab(session));
        session.Window.Click(300, 15);
        Assert.Same(b[2], Tab(session, back: true));
    }

    /// <summary>A card's close button, put in its corner, is its last child and stands above the rest.</summary>
    [Fact]
    public void AClickBesideAButtonOutOfTheFlow_GoesByTheRest()
    {
        var b = Buttons(4);
        foreach (var button in b) button.Width(Dimension.Px(100));
        b[2].Position.Type = PositionType.Absolute;
        (b[2].Position.Top, b[2].Position.Right) = (Dimension.Px(0), Dimension.Px(0));
        using var session = Show(Flex.Column().Children(
            Flex.Column(gap: 20).AlignItems(AlignItems.FlexStart).Children(b[0], b[1], b[2]), b[3]));

        session.Window.Click(380, 40);   // under the close button, between the other two
        Assert.Same(b[1], Tab(session));
        Assert.Same(b[2], Tab(session));
    }

    [Fact]
    public void InAScrolledView_AClickIsWhereItIsSeen()
    {
        var b = Buttons(40);
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 10).Children(b));
        using var session = Show(Flex.Column().Height(Dimension.Percent(100)).Children(scroll));
        scroll.ScrollOffsetY = 400;
        session.PumpFrame();

        var seen = b.First(x => x.WindowBorderBox.Y > 100);
        session.Window.Click(200, seen.WindowBorderBox.Bottom + 5);
        Assert.Null(Focused(session));
        Assert.Same(b[Array.IndexOf(b, seen) + 1], Tab(session));
        Assert.Equal(400, scroll.ScrollOffsetY);
    }

    /// <summary>A click on text that Tab skips focuses it (a line of a diff): it was no stop, so Tab had
    /// nowhere to go on from.</summary>
    [Fact]
    public void AClickOnWhatTabSkips_LeavesTabThere()
    {
        var b = Buttons(3);
        var code = Label("let x = 1;").Selectable();
        code.TabIndex = -1;
        using var session = Show(Flex.Column().Children(b[0], b[1], code, b[2]));

        session.Window.Click(code);
        Assert.Same(code, Focused(session));
        Assert.Same(b[2], Tab(session));
        session.Window.Click(code);
        Assert.Same(b[1], Tab(session, back: true));
    }

    /// <summary>Inside a pane that takes the focus at a click, Tab goes on from the click in it, and
    /// Shift+Tab before its first control goes out of it, not to the pane, which has the focus.</summary>
    [Fact]
    public void InAPaneTheClickFocuses_TabGoesOnFromTheClick()
    {
        var b = Buttons(5);
        Element text = Label("Some text"), top = Label("Top");
        var pane = Flex.Column().Children(top, b[1], b[2], text, b[3]);
        pane.IsFocusable = true;
        using var session = Show(Flex.Column().Children(b[0], pane, b[4]));

        session.Window.Click(text);
        Assert.Same(pane, Focused(session));
        Assert.Same(b[3], Tab(session));
        Assert.Same(b[4], Tab(session));

        session.Window.Click(text);
        Assert.Same(b[2], Tab(session, back: true));
        session.Window.Click(top);
        Assert.Same(b[0], Tab(session, back: true));
        Assert.Same(pane, Tab(session));   // by Tab: from the pane, and no longer from the click
        Assert.Same(b[1], Tab(session));
    }

    /// <summary>A click on a button is on its label. Its TabIndex says what follows it, not where the label is.</summary>
    [Fact]
    public void AClickOnAButton_KeepsItsTabIndex()
    {
        var b = Buttons(3);
        (b[0].TabIndex, b[1].TabIndex, b[2].TabIndex) = (2, 1, 3);
        var text = Label("Some text");
        using var session = Show(Flex.Column().Children(b[0], b[1], text, b[2]));

        session.Window.Click(b[1]);
        Assert.Same(b[1], Focused(session));
        Assert.Same(b[0], Tab(session));
        Assert.Same(b[2], Tab(session));

        session.Window.Click(text);
        Assert.Same(b[2], Tab(session));
        Assert.Same(b[1], Tab(session));
    }

    /// <summary>The press goes to the label's field, which is where Tab goes on from.</summary>
    [Fact]
    public void AClickOnAFieldsLabel_IsOnTheField()
    {
        var b = Buttons(2);
        var field = new Ref<TextInputElement>();
        var label = Label("Name").LabelFor(field);
        using var session = Show(Flex.Column().Children(label, b[0], TextInput.New().WithRef(field), b[1]));

        session.Window.Click(label);
        Assert.Same(field.Current, Focused(session));
        Assert.Same(b[1], Tab(session));
    }

    /// <summary>A button that a click on it takes away (Delete, Dismiss) leaves Tab where it was.</summary>
    [Fact]
    public void AButtonThatRemovesItself_LeavesTabWhereItWas()
    {
        var b = Buttons(4);
        var row = Flex.Column().Children(b[1], b[2]);
        using var session = Show(Flex.Column().Children(b[0], row, b[3]));
        b[1].OnClick(_ => row.RemoveChild(b[1]));
        b[2].OnClick(_ => row.ReplaceChildren());

        session.Window.Click(b[1]);
        session.PumpFrame();
        Assert.Null(Focused(session));
        Assert.Same(b[2], Tab(session));

        session.Window.Click(b[2]);
        session.PumpFrame();
        Assert.Null(Focused(session));
        Assert.Same(b[3], Tab(session));
    }

    [Fact]
    public void TextThatIsReplacedAfterTheClick_LeavesTabWhereItWas()
    {
        var b = Buttons(3);
        var text = Label("Some text");
        var holder = Flex.Column().Children(b[1], Flex.Row().Children(text));
        using var session = Show(Flex.Column().Children(b[0], holder, b[2]));

        session.Window.Click(text);
        holder.ReplaceChildren(b[1], Label("Other text"));
        session.PumpFrame();
        Assert.Same(b[2], Tab(session));

        // With nothing before it in the box: at the start of the box.
        holder.ReplaceChildren(text, b[1]);
        session.PumpFrame();
        session.Window.Click(text);
        holder.RemoveChild(text);
        session.PumpFrame();
        Assert.Same(b[1], Tab(session));
    }

    /// <summary>Between two links of a text that is no stop but for them: the next one, and the one before.</summary>
    [Fact]
    public void AClickBesideTheLinksInAText_GoesToTheNextLink()
    {
        const string words = "Read the terms and the privacy policy first";
        var b = Buttons(2);
        var text = TextB.New(words).Links(
            [new(words.IndexOf("terms", StringComparison.Ordinal), 5, "terms"),
             new(words.IndexOf("privacy", StringComparison.Ordinal), 14, "policy")], _ => { });
        using var session = Show(Flex.Column().Children(b[0], text, b[1]), width: 600);
        var links = LinkNodes.Of(text)!;
        float y = text.WindowContentBox.Y + text.WindowContentBox.Height / 2, x = text.WindowContentBox.X;
        float first = x + links.BoxOf(0)!.Value.X - text.Layout.AbsoluteContentBox.X;
        float between = x + (links.BoxOf(0)!.Value.Right + links.BoxOf(1)!.Value.X) / 2 - text.Layout.AbsoluteContentBox.X;
        float after = x + links.BoxOf(1)!.Value.Right + 8 - text.Layout.AbsoluteContentBox.X;

        session.Window.Click(first - 5, y);
        Assert.Null(Focused(session));
        Assert.Same(text, Tab(session));
        Assert.Equal(0, links.Current);
        session.Window.Click(between, y);
        Assert.Same(text, Tab(session));
        Assert.Equal(1, links.Current);
        Assert.Same(b[1], Tab(session));

        session.Window.Click(between, y);
        Assert.Same(text, Tab(session, back: true));
        Assert.Equal(0, links.Current);
        session.Window.Click(after, y);
        Assert.Same(b[1], Tab(session));
        session.Window.Click(first - 5, y);
        Assert.Same(b[0], Tab(session, back: true));
    }

    /// <summary>A dialog takes the focus itself at a click beside its controls. Once it has closed, Tab goes
    /// on from the click before it opened.</summary>
    [Fact]
    public void InADialog_TabGoesOnFromTheClickInIt_AndAfterwardsFromTheOneBefore()
    {
        var b = Buttons(3);
        var text = Label("Some text");
        var root = Flex.Column().Children(b[0], b[1], text, b[2]);
        using var session = Show(root);
        session.Window.Click(text);

        var inside = Buttons(3);
        var heading = Label("Heading");
        IDialogController<string>? dialog = null;
        _ = Dialog.Show<string>(root.OverlayHost!, controller =>
        {
            dialog = controller;
            return Flex.Column().Width(200).Children(inside[0], inside[1], heading, inside[2]);
        });
        for (int i = 0; i < 12; i++) session.PumpFrame();   // past the fade-in
        Assert.Same(inside[0], Focused(session));

        session.Window.Click(heading);
        Assert.Same(inside[2], Tab(session));
        Assert.Same(inside[0], Tab(session));   // round, inside the dialog
        session.Window.Click(heading);
        Assert.Same(inside[1], Tab(session, back: true));

        dialog!.Close("done");
        for (int i = 0; i < 12; i++) session.PumpFrame();
        Assert.Null(Focused(session));
        Assert.Same(b[2], Tab(session));
    }

    /// <summary>Code that takes the focus for a while and gives back none leaves Tab at the click.</summary>
    [Fact]
    public void FocusFromCode_ThenNone_LeavesTabAtTheClick()
    {
        var b = Buttons(4);
        var text = Label("Some text");
        using var session = Show(Flex.Column().Children(b[0], b[1], text, b[2], b[3]));

        session.Window.Click(text);
        b[0].Focus();
        session.Window.Window.ClearFocus();
        Assert.Same(b[2], Tab(session));

        session.Window.Click(text);
        b[0].Focus();
        Assert.Same(b[1], Tab(session));   // what has the focus goes before the click
        session.Window.Window.ClearFocus();
        Assert.Same(b[0], Tab(session));   // and Tab's own move ends it
    }

    /// <summary>A finger's tap is a click. One that scrolls leaves the focus and the place alone.</summary>
    [Fact]
    public void ATap_LeavesTabThere_AndAScrollDoesNot()
    {
        var b = Buttons(40);
        var text = Label("Some text");
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 10).Children([.. b[..3], text, .. b[3..]]));
        using var session = Show(Flex.Column().Height(Dimension.Percent(100)).Children(scroll));

        session.Window.Tap(text);
        Assert.Null(Focused(session));
        Assert.Same(b[3], Tab(session));

        session.Window.TouchDown(1, 200, 45);
        for (int y = 40; y >= 0; y -= 10) session.Window.TouchMove(1, 200, y);
        session.Window.TouchUp(1);
        session.PumpFrame();
        Assert.Same(b[3], Focused(session));
        Assert.Same(b[4], Tab(session));
    }

    /// <summary>A list's header is its last child and stands above its rows. A click under the last row is
    /// after the rows.</summary>
    [Fact]
    public void UnderAListsRows_TabGoesOnPastTheList()
    {
        var b = Buttons(3);
        var list = VirtualListElement<int>.New().Items([1, 2]).ItemHeight(30)
            .RenderWith(i => Button.New($"Row {i}")).Height(Dimension.Px(200)).FlexShrink(0);
        list.Header = b[1];
        using var session = Show(Flex.Column().Children(b[0], list, b[2]));
        session.PumpFrame();

        session.Window.Click(200, list.WindowBorderBox.Bottom - 20);
        Assert.Same(b[2], Tab(session));
        session.Window.Click(200, list.WindowBorderBox.Bottom - 20);
        Assert.Equal("Row 2", Assert.IsType<ButtonElement>(Tab(session, back: true)).Label);
    }

    /// <summary>Another tree in the window: what was clicked in the last one counts for nothing, and is let go.</summary>
    [Fact]
    public void ANewRoot_StartsAtItsFirstControl()
    {
        var b = Buttons(4);
        var text = Label("Some text");
        using var session = Show(Flex.Column().Children(b[0], text, b[1]));

        session.Window.Click(text);
        session.Window.SetRoot(Flex.Column().Children(b[2], b[3]));
        session.PumpFrame();
        Assert.Same(b[2], Tab(session));
    }

    /// <summary>A click notes the place, and a Tab finds it on the walk it makes of the tree anyway.</summary>
    [Fact]
    public void ThePlace_AllocatesNothing()
    {
        var b = Buttons(200);
        var text = Label("Some text");
        var column = Flex.Column().Children([.. b[..100], text, .. b[100..]]);
        using var session = Show(column);
        FocusTraversal.FindNext(column, null);   // the list the walk keeps, grown

        TabPlace onText = default, between = default;
        Assert.Equal(0, Allocations.Least(() =>
        {
            onText = FocusTraversal.PlaceOf(text, new Point(5, text.WindowBorderBox.Y + 5));
            between = FocusTraversal.PlaceOf(column, new Point(5, b[50].WindowBorderBox.Bottom));
        }));
        Assert.Equal((new TabPlace(text), new TabPlace(b[50], After: true)), (onText, between));

        Element? after = null, before = null;
        Assert.Equal(0, Allocations.Least(() =>
        {
            after = FocusTraversal.FindFrom(column, onText, forward: true);
            before = FocusTraversal.FindFrom(column, onText, forward: false);
        }));
        Assert.Equal((b[100], b[99]), (after, before));
    }
}
