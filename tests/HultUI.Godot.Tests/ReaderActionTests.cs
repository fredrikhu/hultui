using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Godot.Accessibility;
using G = global::Godot;
using Live = Godot.AccessibilityServer.AccessibilityLiveMode;

namespace HultUI.Godot.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>Where a screen reader is in a game that shows HultUI, what it is told, and what it can do there.</summary>
public class ReaderActionTests
{
    private static VirtualListElement<string> List(int count) =>
        VirtualListElement<string>.New().ItemHeight(20).Height(60).FlexShrink(0)
            .RenderWith(t => Flex.Row().Children(Text.New(t)))
            .Items(Enumerable.Range(0, count).Select(i => $"item {i}").ToList());

    // ──── when anybody listens ────

    [Fact]
    public void NoTreeIsBuiltBeforeAReaderAsks()
    {
        using var reader = new Reader(Box.New().Children(Button.New("Play")), listens: false);
        for (int i = 0; i < 5; i++) reader.Frame();
        Assert.Equal(0, reader.Session.Window.AccessibilityTreesBuilt);
        Assert.Equal(0, reader.Godot.Elements);

        reader.Godot.QueueUpdate();
        reader.Frame();
        reader.Frame();
        Assert.Equal("Button \"Play\"", reader.Read());
    }

    [Fact]
    public void AFrameWithNoReaderAllocatesNothingHere()
    {
        using var reader = new Reader(Box.New().Children(Button.New("Play")), listens: false);
        reader.Bridge.Tick(1, G.Transform2D.Identity);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) reader.Bridge.Tick(i, G.Transform2D.Identity);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void AReaderThatClosedAndCameBackHasWhatChangedMeanwhile()
    {
        var words = Text.New("before");
        using var reader = new Reader(Box.New().Children(words));

        reader.Godot.IsListening = false;
        for (int i = 0; i < 10; i++) reader.Frame();
        Assert.False(reader.Bridge.IsActive);
        int built = reader.Session.Window.AccessibilityTreesBuilt;
        words.Content = "after";
        for (int i = 0; i < 10; i++) reader.Frame();
        Assert.Equal(built, reader.Session.Window.AccessibilityTreesBuilt);

        reader.Godot.IsListening = true;
        for (int i = 0; i < 10; i++) reader.Frame();
        Assert.Equal("StaticText = \"after\"", reader.Read());
    }

    [Fact]
    public void AControlTakenOutOfTheSceneAndPutBackIsToldWhole()
    {
        var play = Button.New("Play");
        using var reader = new Reader(Box.New().Children(play));
        play.Focus();
        reader.Frame();

        reader.Bridge.Stop();
        Assert.Equal(0, reader.Godot.Elements);
        // In the same frame.
        reader.Godot.QueueUpdate();
        reader.Godot.Flush(reader.Bridge);
        reader.Frame();
        Assert.Equal("Button \"Play\"", reader.Read());
        Assert.Equal("Button \"Play\"", reader.Godot.Focused);
    }

    // ──── the focus ────

    [Fact]
    public void TheReaderIsWhereTheFocusIs()
    {
        var play = Button.New("Play");
        var quit = Button.New("Quit");
        using var reader = new Reader(Box.New().Children(play, quit));
        Assert.Equal("(the control)", reader.Godot.Focused);

        play.Focus();
        reader.Frame();
        Assert.Equal("Button \"Play\"", reader.Godot.Focused);
        reader.Session.Window.PressKey(KeyCode.Tab);
        reader.Frame();
        Assert.Equal("Button \"Quit\"", reader.Godot.Focused);
    }

    [Fact]
    public void AReaderThatComesFindsTheFocusWhereItWas()
    {
        var quit = Button.New("Quit");
        using var reader = new Reader(Box.New().Children(Button.New("Play"), quit), listens: false);
        quit.Focus();
        reader.Frame();
        reader.Godot.QueueUpdate();
        reader.Frame();
        reader.Frame();
        Assert.Equal("Button \"Quit\"", reader.Godot.Focused);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(3000)]
    public void InAListTheReaderIsOnItsCurrentItem(int count)
    {
        var list = List(count).SelectedIndex(0);
        using var reader = new Reader(Box.New().Children(list));
        list.Focus();
        reader.Frame();
        Assert.Equal("ListBoxOption \"item 0\"", reader.Godot.Focused);
        // The app moves it, as it handles the arrow keys.
        for (int i = 1; i < 5; i++)
        {
            list.SelectedIndex(i);
            reader.Frame();
            Assert.Equal($"ListBoxOption \"item {i}\"", reader.Godot.Focused);
            Assert.True(reader.Godot.Tree[reader.Godot.Focus].Node!.Selected);
        }
        list.SelectedIndex(count - 1);
        reader.Frame();
        Assert.Equal($"ListBoxOption \"item {count - 1}\"", reader.Godot.Focused);
    }

    [Fact]
    public void TheCurrentItemIsToldWhereverTheListIsScrolled()
    {
        var list = List(3000).SelectedIndex(2);
        using var reader = new Reader(Box.New().Children(list));
        list.Focus();
        reader.Frame();
        list.ScrollOffsetY = 20 * 1000;
        reader.Frame();
        Assert.Equal("ListBoxOption \"item 2\"", reader.Godot.Focused);
        Assert.Contains("\"item 1001\"", reader.Read());
    }

    // ──── what is said ────

    [Fact]
    public void AnAnnouncementIsAnElementOfItsOwn_AndGoes()
    {
        var play = Button.New("Play");
        using var reader = new Reader(Box.New().Children(play));
        int elements = reader.Godot.Elements;

        // Twice the same: told twice.
        play.Announce("Saved");
        play.Announce("Saved", AnnouncementPoliteness.Assertive);
        reader.Frame();
        var said = reader.Godot.All().Where(e => e.Told.Node?.Value == "Saved").Select(e => e.Told.Node!.Live);
        Assert.Equal([Live.Polite, Live.Assertive], said);

        for (int i = 0; i < 40; i++) reader.Frame();
        Assert.DoesNotContain("Saved", reader.Read());
        Assert.Equal(elements, reader.Godot.Elements);
    }

    [Fact]
    public void WhatIsSaidAsTheFocusMovesIsToldAfterIt()
    {
        var play = Button.New("Play");
        using var reader = new Reader(Box.New().Children(play));
        play.Focus();
        play.Announce("Saved");
        reader.Frame();
        Assert.Equal("Button \"Play\"", reader.Godot.Focused);
        Assert.DoesNotContain("Saved", reader.Read());
        reader.Frame();
        Assert.Contains("Saved", reader.Read());
    }

    // ──── what a reader does ────

    [Fact]
    public void AReaderClicksTogglesOpensAndMoves()
    {
        int clicks = 0;
        var box = Checkbox.New(false, "Music");
        var slider = Slider.New(30);
        slider.AccessibleName = "Volume";
        var dropdown = Dropdown.New(["Easy", "Hard"], 0);
        using var reader = new Reader(Box.New().Children(Button.New("Play").OnClick(_ => clicks++), box, slider, dropdown));

        reader.Godot.Ask("Play", GodotActions.Click);
        reader.Godot.Ask("Music", GodotActions.Click);
        reader.Godot.Ask("Volume", GodotActions.Increment);
        reader.Godot.Ask("Volume", GodotActions.Focus);
        reader.Frame();
        Assert.Equal(1, clicks);
        Assert.True(box.IsChecked);
        Assert.Equal(31, slider.Value);
        Assert.Equal("Slider \"Volume\"", reader.Godot.Focused);

        reader.Godot.Ask("Volume", GodotActions.SetValue, new GodotRequest(Number: 70));
        reader.Godot.Ask("Easy", GodotActions.Expand);
        reader.Frame();
        Assert.Equal(70, slider.Value);
        Assert.Contains("combo box open", reader.Read());
        reader.Godot.Ask("Easy", GodotActions.Collapse);
        reader.Frame();
        Assert.Contains("combo box closed", reader.Read());
    }

    [Fact]
    public void WhatIsDisabledOffersNothing()
    {
        var play = Button.New("Play");
        play.IsEnabled = false;
        using var reader = new Reader(Box.New().Children(play));
        var node = reader.Godot.Find("Play").Told.Node!;
        Assert.Equal((GodotActions.None, GodotStates.Disabled), (node.Actions, node.States));
    }

    [Fact]
    public void ItemsAreChosenAndScrolledTo()
    {
        string? chosen = null;
        var list = List(3000).OnActivateItem(item => chosen = item);
        using var reader = new Reader(Box.New().Children(list));
        reader.Godot.Ask("item 3", GodotActions.ScrollIntoView);
        reader.Frame();
        Assert.Equal(20, list.ScrollOffsetY);
        reader.Godot.Ask("item 3", GodotActions.Click);
        reader.Godot.Ask("item 3", GodotActions.Focus);
        reader.Frame();
        Assert.Equal("item 3", chosen);
        Assert.True(list.IsFocused);
    }

    [Fact]
    public void AnElementThatWentIsAskedForNothing()
    {
        int clicks = 0;
        var root = Box.New().Children(Button.New("Play").OnClick(_ => clicks++), Text.New("beside"));
        using var reader = new Reader(root);
        var play = reader.Godot.Find("Play").Told;
        root.RemoveChild(root.Children[0]);
        reader.Frame();
        // Godot hands an action on a frame after it was asked for.
        play.Asked!(GodotActions.Click, default);
        reader.Frame();
        Assert.Equal(0, clicks);
    }

    // ──── text ────

    [Fact]
    public void TheCaretAndTheSelectionAreInTheLines()
    {
        var field = TextArea.New("ab\n😀cd\nef");
        using var reader = new Reader(Box.New().Children(field));
        field.Focus();
        reader.Frame();

        // Godot counts code points: the face is one, and two of .NET's.
        reader.Session.Window.PressKey(KeyCode.Home, KeyModifiers.Ctrl);
        reader.Session.Window.PressKey(KeyCode.Down);
        reader.Session.Window.PressKey(KeyCode.Right);
        reader.Session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        reader.Frame();
        Assert.Equal(("😀cd", 1, "😀cd", 2), Selection(reader));

        // Back over the start: the caret is at the end of what is told.
        reader.Session.Window.PressKey(KeyCode.Home, KeyModifiers.Ctrl | KeyModifiers.Shift);
        reader.Frame();
        Assert.Equal(("😀cd", 1, "ab", 0), Selection(reader));
    }

    private static (string, int, string, int) Selection(Reader reader)
    {
        var (line, at, toLine, to) = reader.Godot.Tree[reader.Godot.Focus].Selection!.Value;
        return (reader.Godot.Tree[line].Line!.Value.Text, at, reader.Godot.Tree[toLine].Line!.Value.Text, to);
    }

    [Fact]
    public void AReaderSelectsAndWrites()
    {
        var field = TextArea.New("ab\n😀cd\nef");
        using var reader = new Reader(Box.New().Children(field));
        field.Focus();
        reader.Frame();
        var lines = reader.Godot.All().Where(e => e.Told.Line is not null).ToList();
        var told = reader.Godot.Tree[reader.Godot.Focus];
        told.Asked!(GodotActions.SelectText, new GodotRequest(Selection: (lines[0].Rid, 1, lines[1].Rid, 2)));
        reader.Frame();
        Assert.Equal("b\n😀c", field.SelectedText);

        told.Asked!(GodotActions.SetValue, new GodotRequest(Text: "new"));
        reader.Frame();
        Assert.Equal("new", field.Text);
        Assert.Contains("|new", reader.Read());
    }

    [Fact]
    public void AnEditTellsItsLineAlone()
    {
        var field = TextArea.New(string.Join('\n', Enumerable.Range(0, 50).Select(i => $"line {i}")));
        // All in view: how wide a line is that was never drawn is a guess, which an edit changes.
        using var reader = new Reader(Box.New().Children(field.Height(1500).FlexShrink(0)), height: 1500);
        field.Focus();
        reader.Session.Window.PressKey(KeyCode.Home, KeyModifiers.Ctrl);
        reader.Frame();
        var before = Lines(reader);

        reader.Session.Window.TypeText("x");
        reader.Frame();
        var after = Lines(reader);
        Assert.Equal("xline 0", after[0].Text);
        Assert.NotEqual(before[0].Rid, after[0].Rid);
        Assert.Equal(before.Skip(1), after.Skip(1));
        // The field and its line.
        Assert.Equal(2, reader.Godot.ToldLast);

        // A line more: those after it move, and stay the same.
        reader.Session.Window.PressKey(KeyCode.Enter);
        reader.Frame();
        Assert.Equal(before.Skip(1).Select(l => l.Rid), Lines(reader).Skip(2).Select(l => l.Rid));
    }

    [Fact]
    public void OfALongTextThePartWithTheCaretIsTold()
    {
        var field = TextArea.New(string.Join('\n', Enumerable.Range(0, 5000).Select(i => $"line {i}")));
        using var reader = new Reader(Box.New().Children(field.Height(100)));
        field.Focus();
        reader.Session.Window.PressKey(KeyCode.End, KeyModifiers.Ctrl);
        reader.Frame();
        Assert.Equal("line 4999", Lines(reader)[^1].Text);
        Assert.InRange(Lines(reader).Count, 100, 300);
        Assert.Equal(("line 4999", 9, "line 4999", 9), Selection(reader));

        reader.Session.Window.PressKey(KeyCode.Home, KeyModifiers.Ctrl);
        reader.Frame();
        Assert.Equal("line 0", Lines(reader)[0].Text);
        Assert.InRange(Lines(reader).Count, 100, 300);
        Assert.InRange(reader.Godot.Elements, 100, 310);
    }

    [Fact]
    public void LinesAreWhereTheyAreDrawn()
    {
        var field = TextArea.New("one two three four five six seven eight").Width(100).Height(200);
        using var reader = new Reader(Box.New().Children(field));
        var lines = reader.Godot.All().Where(e => e.Told.Line is not null).Select(e => e.Told.Line!.Value).ToList();
        Assert.True(lines.Count > 2);
        // Where it wraps there is no line break: a reader goes on as in one paragraph.
        Assert.All(lines, l => Assert.False(l.Breaks));
        Assert.Equal("one two three four five six seven eight", string.Concat(lines.Select(l => l.Text)));
        for (int i = 1; i < lines.Count; i++) Assert.Equal(lines[i - 1].Box.Bottom, lines[i].Box.Y, 1f);
        Assert.All(lines, l => Assert.True(l.Box is { X: >= 0, Width: > 10, Right: <= 101, Height: > 5 }, l.ToString()));
    }

    private static List<(global::Godot.Rid Rid, string Text)> Lines(Reader reader) =>
        reader.Godot.All().Where(e => e.Told.Line is not null).Select(e => (e.Rid, e.Told.Line!.Value.Text)).ToList();
}
