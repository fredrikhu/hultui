using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Godot.Accessibility;
using Role = Godot.AccessibilityServer.AccessibilityRole;

namespace HultUI.Godot.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>What a screen reader finds in a game that shows HultUI: the tree as Godot is told of it.</summary>
public class ReaderTreeTests
{
    private static VirtualListElement<string> List(int count, int height = 60) =>
        VirtualListElement<string>.New().ItemHeight(20).Height(height).FlexShrink(0)
            .RenderWith(t => Flex.Row().Children(Text.New(t)))
            .Items(Enumerable.Range(0, count).Select(i => $"item {i}").ToList());

    [Fact]
    public void ControlsAreToldAsWhatTheyAre()
    {
        var heading = Text.New("Settings");
        heading.HeadingLevel = 2;
        using var reader = new Reader(Box.New().Children(
            heading,
            Checkbox.New(true, "Music"),
            Slider.New(30),
            Dropdown.New(["Easy", "Hard"], 0),
            Button.New("Play")));

        Assert.Equal("""
            StaticText = "Settings" as heading level 2
            CheckBox "Music" checked
            Slider 30 of 0..100 by 1
            Button "Easy" as combo box closed [OpensList]
            Button "Play"
            """.ReplaceLineEndings("\n"), reader.Read());
    }

    [Fact]
    public void OnLinuxValuesAreInNamesAndWhatIsOpenIsDescribed()
    {
        // AccessKit hands no value and no expanded state on to AT-SPI, and Orca has no words for a role in words of its own.
        var size = Dropdown.New(["Easy", "Hard"], 0).AccessibleName("Level");
        var at = TimePicker.New(new TimeOnly(9, 30)).AccessibleName("At");
        var more = Expander.New("Details", Text.New("Inside"));
        using var reader = new Reader(Box.New().Children(size, at, more, Text.New("Settings").Heading(2)), onLinux: true);
        string read = reader.Read();
        Assert.StartsWith("Button \"Level: Easy\" closed [OpensList]\nTextField \"At\"\n  |09:30", read);
        Assert.Contains("Button \"Details\" (Collapsed) closed", read);
        Assert.EndsWith("StaticText = \"Settings\"", read);

        size.SelectedIndex = 1;
        more.IsExpanded = true;
        reader.Frame();
        reader.Frame();
        Assert.StartsWith("Button \"Level: Hard\"", reader.Read());
        Assert.Contains("Button \"Details\" (Expanded) open", reader.Read());
    }

    [Theory, InlineData(5, 5), InlineData(1000, 1000), InlineData(0, 0)]
    public void OnLinuxAListIsInAnElementWithItsNumber(int items, int number)
    {
        // Orca asks the list how many it is one of, and AccessKit answers with the number of the nearest around it: without
        // one of its own, the two radio buttons'.
        var list = List(items, height: 100);
        list.AccessibleName("Lines");
        using var reader = new Reader(Box.New().Children(
            RadioButton.New("a", true, "One"), RadioButton.New("a", false, "Two"), list), onLinux: true);
        Assert.Equal(1, reader.Godot.Find("Two").Told.Node!.SetIndex);
        Assert.Equal(number, Around());

        // As it grows and shrinks, over the size where its items have no nodes.
        foreach (int now in (int[])[300, 3, 0, 250])
        {
            list.Items([.. Enumerable.Range(0, now).Select(i => $"row {i}")]);
            reader.Frame();
            reader.Frame();
            Assert.Equal(now, Around());
        }

        int Around() => reader.Godot.All().Single(e => e.Told.Children.Contains(reader.Godot.Find("Lines").Rid)).Told.Node!.SetSize;
    }

    [Theory, InlineData(false), InlineData(true)]
    public void ANewTimeIsSaid(bool onLinux)
    {
        // NVDA says no new value of a field that has no caret, and Orca no more than the letters that are new.
        var at = TimePicker.New(new TimeOnly(9, 30)).AccessibleName("At");
        using var reader = new Reader(Box.New().Children(at), onLinux: onLinux);
        Reads("09:30");

        // Nobody hears of one that is not in it.
        at.Value = new TimeOnly(9, 31);
        reader.Frame();
        Reads("09:31");
        at.Focus();
        reader.Session.Window.PressKey(KeyCode.Up);
        reader.Frame();
        reader.Frame();
        Reads("10:31", said: onLinux);

        void Reads(string time, bool said = false) => Assert.Matches(
            (onLinux ? "^TextField \"At\"\n  \\|" : "^SpinButton \"At\" = \"") + time + "[^\n]*" + (said ? "\nStaticText = \"" + time + "[^\n]*$" : "$"),
            reader.Read());
    }

    [Theory, InlineData(false), InlineData(true)]
    public void AComboBoxThatIsTypedInIsAField(bool onLinux)
    {
        using var reader = new Reader(Box.New().Children(ComboBox.New("Oslo").History(["Bergen", "Oslo"]).AccessibleName("City")), onLinux: onLinux);
        Assert.StartsWith($"TextField \"City\"{(onLinux ? " (Collapsed)" : " as combo box")} closed", reader.Read());
        Assert.Contains("|Oslo", reader.Read());
        reader.Godot.Ask("City", GodotActions.SetValue, new GodotRequest(Text: "Bergen"));
        reader.Frame();
        Assert.Contains("|Bergen", reader.Read());
    }

    [Fact]
    public void WhatIsDrawnInAControlIsSaidByItsName()
    {
        var inner = Button.New("Inner");
        var row = RandomPage.Named("Row", AccessibilityRole.Button).Children(Text.New("Row"), inner);
        using var reader = new Reader(Box.New().Children(row));

        // A control in a control is still one.
        Assert.Equal("Button \"Row\"\n  Button \"Inner\"", reader.Read());
    }

    [Fact]
    public void AFieldHasItsLines()
    {
        using var reader = new Reader(Box.New().Children(
            TextInput.New("Ada").AccessibleRequired(true).AccessibleError("Too short"),
            TextArea.New("one\ntwo three\n")));

        Assert.Equal("""
            TextField (Too short) [Required]
              |Ada
            MultilineTextField
              |one\n
              |two three\n
              |
            """.ReplaceLineEndings("\n"), reader.Read());
    }

    [Fact]
    public void AMaskedFieldKeepsItsText()
    {
        using var reader = new Reader(Box.New().Children(TextInput.New("hunter2").Password()));
        Assert.DoesNotContain("hunter2", reader.Read());
        Assert.All(reader.Godot.All(), e => Assert.Null(e.Told.Line));
    }

    [Fact]
    public void ItemsHaveTheirPlace()
    {
        using var reader = new Reader(Box.New().Children(List(3).SelectedIndex(1)));
        Assert.Equal("""
            ListBox has 3 [ClipsChildren]
              ListBoxOption "item 0" unselected #0
              ListBoxOption "item 1" selected #1
              ListBoxOption "item 2" unselected #2
            """.ReplaceLineEndings("\n"), reader.Read());
    }

    /// <summary>Its columns go on to the left where lines start on the right, and the ones in view are found from there.</summary>
    [Fact]
    public void ALongListInColumnsFromRightToLeftHasTheItemsInViewAndTheNextOnes()
    {
        var list = List(3000).Flow(ListFlow.Columns, 110);
        list.LayoutDirection(Core.Layout.LayoutDirection.Rtl);
        using var reader = new Reader(Box.New().Width(220).Children(list));
        Assert.Equal(Enumerable.Range(0, 5).Select(i => $"item {i}"), Items(reader));
        Assert.Equal(new Rect(110, 20, 110, 20), reader.BoxOf("item 1"));
        Assert.Equal(new Rect(0, 20, 110, 20), reader.BoxOf("item 3"));

        list.ScrollOffsetX = 110 * 500;
        reader.Frame();
        Assert.Equal(Enumerable.Range(999, 6).Select(i => $"item {i}"), Items(reader));
        Assert.Equal(new Rect(110, 0, 110, 20), reader.BoxOf("item 1000"));
    }

    [Fact]
    public void ALongListHasTheItemsInViewAndTheNextOnes()
    {
        var list = List(3000);
        using var reader = new Reader(Box.New().Children(list));
        Assert.Equal("""
            ListBox has 3000 [ClipsChildren]
              ListBoxOption "item 0" unselected #0
              ListBoxOption "item 1" unselected #1
              ListBoxOption "item 2" unselected #2
              ListBoxOption "item 3" unselected #3
            """.ReplaceLineEndings("\n"), reader.Read());

        list.ScrollOffsetY = 20 * 1500 + 10;
        reader.Frame();
        Assert.Equal(["item 1499", "item 1500", "item 1501", "item 1502", "item 1503", "item 1504"], Items(reader));
        Assert.Equal(new Rect(0, -10, 400, 20), reader.BoxOf("item 1500"));

        list.ScrollOffsetY = 0;
        reader.Frame();
        Assert.Equal(4, Items(reader).Count);
        // The ones that went were freed: Godot's own two, the top, the root, the list and its items.
        Assert.True(reader.Godot.Elements <= 8, $"{reader.Godot.Elements} elements are left");
    }

    [Fact]
    public void ALongListIsReadAgainWhenItsItemsChangeAndNothingElseDoes()
    {
        var list = List(0);
        using var reader = new Reader(Box.New().Children(list, Text.New("beside")));
        Assert.Empty(Items(reader));

        list.Items(Enumerable.Range(0, 500).Select(i => $"new {i}").ToList());
        reader.Frame();
        Assert.Equal(["new 0", "new 1", "new 2", "new 3"], Items(reader));

        list.Items(Enumerable.Range(0, 500).Select(i => $"newer {i}").ToList());
        reader.Frame();
        Assert.Equal(["newer 0", "newer 1", "newer 2", "newer 3"], Items(reader));

        list.Items([]);
        reader.Frame();
        Assert.Empty(Items(reader));
    }

    private static List<string> Items(Reader reader) =>
        reader.Godot.All().Where(e => e.Told.Node?.Role == Role.ListBoxOption).Select(e => e.Told.Node!.Name).ToList();

    [Fact]
    public void AScrollTellsTheViewAlone()
    {
        var content = Flex.Column();
        for (int i = 0; i < 100; i++) content.AddChild(Button.New($"button {i}").Height(20).FlexShrink(0));
        var view = ScrollView.New().Height(100).Children(content);
        using var reader = new Reader(Box.New().Children(view));
        var before = reader.BoxOf("button 3");

        view.ScrollOffsetY = 50;
        reader.Frame();
        Assert.Equal(before.Translate(0, -50), reader.BoxOf("button 3"));
        Assert.Equal(1, reader.Godot.ToldLast);
    }

    [Fact]
    public void ARowThatGrewOutOfViewHasItsBoxWhenItIsScrolledTo()
    {
        var content = Flex.Column();
        for (int i = 0; i < 100; i++) content.AddChild(Button.New($"button {i}").Height(20).FlexShrink(0));
        var view = ScrollView.New().Height(100).Children(content);
        using var reader = new Reader(Box.New().Children(view));

        content.Children[80].Height(60).MarkLayoutDirty();
        reader.Frame();
        view.ScrollOffsetY = 1600;
        reader.Frame();
        Assert.Equal((60f, 60f, 1600f), (content.Children[80].Layout.AbsoluteBorderBox.Height, reader.Session.Window.GetByText("button 80").Bounds.Height, view.ScrollOffsetY));
        Assert.Equal(60, reader.BoxOf("button 80").Height);
        Assert.Equal(content.Children[81].WindowBorderBox.Y - 1600 + view.ScrollOffsetY, reader.BoxOf("button 81").Y);
    }

    [Fact]
    public void TheControlsScaleIsTheTops()
    {
        using var reader = new Reader(Box.New().Children(Button.New("Play").Width(80).Height(20)));
        reader.Scale = 1.5f;
        reader.Frame();
        Assert.Equal(new Rect(0, 0, 120, 30), reader.BoxOf("Play"));
        Assert.Equal(1, reader.Godot.ToldLast);
    }

    [Fact]
    public void OnlyWhatChangedIsToldAgain()
    {
        var box = Checkbox.New(false, "Music");
        using var reader = new Reader(Box.New().Children(box, Button.New("Play"), Text.New("Words")));
        reader.Frame();
        int told = reader.Godot.ToldLast;

        reader.Session.Window.GetByText("Music").Click();
        reader.Frame();
        Assert.Contains("CheckBox \"Music\" checked", reader.Read());
        Assert.True(reader.Godot.ToldLast < told, $"{reader.Godot.ToldLast} of {told}");
    }

    [Fact]
    public void AMenuAndWhatItOpensAreToldAndGo()
    {
        var dropdown = Dropdown.New(["Easy", "Hard"], 0);
        using var reader = new Reader(Box.New().Children(dropdown));
        int elements = reader.Godot.Elements;

        reader.Godot.Ask("Easy", GodotActions.Click);
        reader.Frame();
        Assert.Contains("Button \"Easy\" as combo box open", reader.Read());
        Assert.Contains("\"Hard\"", reader.Read());

        reader.Godot.Ask("Easy", GodotActions.Click);
        reader.Frame();
        reader.Frame();
        Assert.DoesNotContain("\"Hard\"", reader.Read());
        Assert.Equal(elements, reader.Godot.Elements);
    }

    /// <summary>A page that is made anew at random, under the rules AccessKit ends a game for (<see cref="FakeGodot"/>).</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void WhateverChanges_TheTreeHoldsTogether(int seed)
    {
        var random = new Random(seed);
        var page = new RandomPage(random);
        using var reader = new Reader(page.Mount());
        for (int frame = 0; frame < 400; frame++)
        {
            page.Change();
            if (random.Next(4) == 0) reader.Session.Window.PressKey(random.Next(3) switch
            {
                0 => KeyCode.Tab, 1 => KeyCode.Down, _ => KeyCode.Enter,
            });
            if (random.Next(6) == 0)
                reader.Bridge.Announce(null, "said", AnnouncementPoliteness.Polite);
            if (random.Next(40) == 0) reader.Bridge.Stop();
            if (random.Next(5) == 0) reader.Godot.QueueUpdate();
            reader.Frame(random.Next(3) == 0 ? 200 : 16);
        }
        // Told whole, it is what a reader has that came just now.
        page.Settle();
        reader.Godot.QueueUpdate();
        for (int i = 0; i < 40; i++) reader.Frame();
        string kept = reader.Read();
        int elements = reader.Godot.Elements;
        reader.Bridge.Stop();
        Assert.Equal(0, reader.Godot.Elements);
        reader.Godot.QueueUpdate();
        for (int i = 0; i < 3; i++) reader.Frame();
        Assert.Equal(reader.Read(), kept);
        Assert.Equal(elements, reader.Godot.Elements);
    }
}
