using System.Runtime.InteropServices;
using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Godot.Tests;
using Interop.UIAutomationClient;

namespace HultUI.Godot.EngineTests;

using Button = HultUI.Core.Builders.Button;
using Slider = HultUI.Core.Builders.Slider;
using Text = HultUI.Core.Builders.Text;

/// <summary>What a screen reader has of HultUI in a game, through Godot and UI Automation. What each element is to say is
/// tested without an engine, in tests/HultUI.Godot.Tests.</summary>
public partial class ReaderTests : Stage
{
    private const int Invoke = 10000, Value = 10002, RangeValue = 10003, ExpandCollapse = 10005, SelectionItem = 10010, TextPattern = 10014, Toggle = 10015;

    private static nint Window => (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);

    private static Reader Read() => new(Window);

    /// <summary>From a control's units to the screen as Windows counts it: Godot's own starts at the leftmost monitor.</summary>
    private Transform2D ToScreen(Control ui)
    {
        var corner = default(System.Drawing.Point);
        ClientToScreen(Window, ref corner);
        return (GetWindow().GetFinalTransform() * ui.GetGlobalTransformWithCanvas()).Translated(new Vector2(corner.X, corner.Y));
    }

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref System.Drawing.Point at);

    /// <summary>Until the reader finds it: the first question only wakes Godot.</summary>
    private async Task<string> TreeWith(Reader reader, string what)
    {
        string tree = "";
        for (int i = 0; i < 100; i++)
        {
            tree = await reader.Tree();
            if (tree.Contains(what)) return tree;
            await Frames(2);
        }
        throw new CheckFailed($"the reader finds no {what} in\n{tree}");
    }

    private async Task Heard(Reader reader, string what)
    {
        for (int i = 0; i < 200; i++)
        {
            if (reader.Heard.Contains(what)) return;
            await Frames(1);
        }
        throw new CheckFailed($"the reader did not hear {what}, but {string.Join(", ", reader.Heard)}");
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task AReaderFindsTheControlsWhereTheyAreDrawn()
    {
        Element play = null!, deep = null!;
        ScrollViewElement view = null!;
        var ui = await Show(() =>
        {
            var many = Flex.Column();
            for (int i = 0; i < 50; i++) many.AddChild(Button.New($"level {i}").Height(20).FlexShrink(0));
            deep = many.Children[12];
            return Box.New().Padding(20).Children(
                play = Button.New("Play").Width(120).Height(30),
                view = ScrollView.New().Height(100).Children(many));
        }, new Rect2(60, 40, 500, 400), c => c.UserScale = 1.25f);
        using var reader = Read();
        await TreeWith(reader, "button \"Play\"");
        await AtItsPlace(play, "Play");

        view.ScrollOffsetY = 200;
        await Frames(30);
        await AtItsPlace(deep, "level 12");
        (ui.Position, ui.Scale) = (new Vector2(100, 90), new Vector2(0.8f, 0.8f));
        await Frames(30);
        await AtItsPlace(play, "Play");

        async Task AtItsPlace(Element element, string name)
        {
            var box = element.WindowBorderBox;
            var toScreen = ToScreen(ui);
            var from = toScreen * (new Vector2(box.X, box.Y) * ui.UserScale);
            var to = toScreen * (new Vector2(box.Right, box.Bottom) * ui.UserScale);
            var read = await reader.Of(name, e => e.CurrentBoundingRectangle);
            bool near = Math.Abs(read.left - from.X) <= 2 && Math.Abs(read.top - from.Y) <= 2
                && Math.Abs(read.right - to.X) <= 2 && Math.Abs(read.bottom - to.Y) <= 2;
            Check(near, $"{name} is drawn at {from}..{to} and read at {read.left},{read.top}..{read.right},{read.bottom}");
        }
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task AReaderFindsAPanelWhereThePlayerSeesIt()
    {
        int clicks = 0;
        ButtonElement open = null!;
        var panel = await ShowPanel(() => Flex.Column().Padding(100).AlignItems(Core.Layout.AlignItems.FlexStart).Children(
            open = Button.New("Open").Width(200).Height(100).OnClick(_ => clicks++)), new Vector3(0.2f, 0.1f, -1.5f), with: p => p.UserScale = 1.25f);
        using var reader = Read();
        await TreeWith(reader, "button \"Open\"");
        await Frames(30);
        await AtItsPlace("at first");
        GetViewport().GetCamera3D().Position = new Vector3(0.3f, -0.2f, 0.8f);
        await Frames(60);
        await AtItsPlace("after some steps");
        await reader.Do<IUIAutomationInvokePattern>("Open", Invoke, p => p.Invoke());
        await Until(() => clicks == 1);

        async Task AtItsPlace(string when)
        {
            var corner = default(System.Drawing.Point);
            ClientToScreen(Window, ref corner);
            var box = open.WindowBorderBox;
            Vector2 At(float x, float y) => GetWindow().GetFinalTransform() * On(panel, new Vector2(x, y) * panel.UserScale) + new Vector2(corner.X, corner.Y);
            Vector2 from = At(box.X, box.Y), to = At(box.Right, box.Bottom);
            var read = await reader.Of("Open", e => e.CurrentBoundingRectangle);
            bool near = Math.Abs(read.left - from.X) <= 2 && Math.Abs(read.top - from.Y) <= 2
                && Math.Abs(read.right - to.X) <= 2 && Math.Abs(read.bottom - to.Y) <= 2;
            Check(near, $"{when} it is seen at {from}..{to} and read at {read.left},{read.top}..{read.right},{read.bottom}");
        }
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task AReaderDoesWhatAPlayerDoes()
    {
        int clicks = 0;
        var music = Checkbox.New(false, "Music");
        var volume = Slider.New(30);
        volume.AccessibleName = "Volume";
        var name = TextInput.New("Ada");
        name.AccessibleName = "Name";
        var level = Dropdown.New(["Easy", "Hard"], 0);
        await Show(() => Box.New().Children(Button.New("Play").OnClick(_ => clicks++), music, volume, name, level));
        using var reader = Read();
        await TreeWith(reader, "\"Play\"");

        await reader.Do<IUIAutomationInvokePattern>("Play", Invoke, p => p.Invoke());
        await Until(() => clicks == 1);
        await reader.Do<IUIAutomationTogglePattern>("Music", Toggle, p => p.Toggle());
        await Until(() => music.IsChecked);
        await reader.Do<IUIAutomationRangeValuePattern>("Volume", RangeValue, p => p.SetValue(70));
        await Until(() => volume.Value == 70);
        await reader.Do<IUIAutomationValuePattern>("Name", Value, p => p.SetValue("Grace"));
        await Until(() => name.Text == "Grace");
        await reader.Do<IUIAutomationExpandCollapsePattern>("Easy", ExpandCollapse, p => p.Expand());
        await TreeWith(reader, "\"Hard\"");
        await reader.Do<IUIAutomationExpandCollapsePattern>("Easy", ExpandCollapse, p => p.Collapse());
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task TheReaderFollowsTheFocus()
    {
        var play = Button.New("Play");
        var quit = Button.New("Quit");
        var ui = await Show(() => Box.New().Children(play, quit), new Rect2(0, 0, 400, 300));
        var godots = new global::Godot.Button { Text = "Godot's", Position = new(500, 100) };
        Layer.AddChild(godots);
        godots.GrabFocus();
        await Frames(2);
        using var reader = Read();
        await TreeWith(reader, "\"Quit\"");
        await reader.Listen();

        // From a control of Godot's into HultUI's. This wakes the window too: nobody sees its desktop.
        await reader.Of("Quit", e => { e.SetFocus(); return true; });
        await Until(() => quit.IsFocused && ui.HasFocus());
        await Heard(reader, "focus: button \"Quit\"");
        play.Focus();
        await Heard(reader, "focus: button \"Play\"");
        await Press(Key.Tab);
        await Until(() => quit.IsFocused);
        Check(await reader.Of("Quit", e => e.CurrentHasKeyboardFocus != 0));
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task TheReaderHearsWhatChanges()
    {
        var music = Checkbox.New(false, "Music");
        var words = Text.New("before");
        await Show(() => Box.New().Children(music, words));
        using var reader = Read();
        await TreeWith(reader, "\"Music\"");
        await reader.Listen();

        music.Announce("Saved");
        await Heard(reader, "live: text \"Saved\"");
        reader.Heard.Clear();
        music.Announce("Saved");
        await Heard(reader, "live: text \"Saved\"");
        music.IsChecked = true;
        await Heard(reader, "property 30086: checkbox \"Music\" = 1");
        words.Content = "after";
        await TreeWith(reader, "text \"after\"");
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task AReaderReadsAFieldByItsText()
    {
        var notes = TextArea.New("one two\nthree 😀 four\n\nlast").Width(300).Height(200);
        notes.AccessibleName = "Notes";
        var ui = await Show(() => Box.New().Children(notes));
        using var reader = Read();
        await TreeWith(reader, "\"Notes\"");
        notes.Focus();
        await Frames(5);

        await reader.Do<IUIAutomationTextPattern>("Notes", TextPattern, p =>
        {
            Equal("one two\nthree 😀 four\n\nlast", p.DocumentRange.GetText(-1).Replace("\r\n", "\n"));
            var line = p.DocumentRange.Clone();
            line.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, line, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
            line.Move(TextUnit.TextUnit_Line, 1);
            line.ExpandToEnclosingUnit(TextUnit.TextUnit_Line);
            Equal("three 😀 four\n", line.GetText(-1));
            // "three ", the face, " ".
            line.Move(TextUnit.TextUnit_Word, 3);
            Equal("four", line.GetText(-1).Trim());
            line.Select();
        });
        await Until(() => notes.SelectedText.Trim() == "four");
        await Frames(5);
        var at = ToScreen(ui) * (new Vector2(notes.WindowBorderBox.X, notes.WindowBorderBox.Y) * ui.UserScale);
        await reader.Do<IUIAutomationTextPattern>("Notes", TextPattern, p =>
        {
            var selected = p.GetSelection().GetElement(0);
            Equal("four", selected.GetText(-1).Trim());
            // Around the word on the second line, and not the line or a word beside it.
            var box = (double[])selected.GetBoundingRectangles();
            GD.Print($"TESTS the word is read at {box[0] - at.X:0},{box[1] - at.Y:0} {box[2]:0}x{box[3]:0} in the field");
            Check(box[0] - at.X > 50 && box[1] - at.Y is > 10 and < 40 && box[2] is > 15 and < 60, "the word's box");
        });
        await Press(Key.End, ctrl: true);
        await Down(Key.X, unicode: 'x');
        await Frames(5);
        await reader.Do<IUIAutomationTextPattern>("Notes", TextPattern, p => Check(p.DocumentRange.GetText(-1).EndsWith("lastx"), "the text after a key"));
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task AReaderGoesThroughALongList()
    {
        string? chosen = null;
        var list = VirtualListElement<string>.New().ItemHeight(20).Height(100)
            .RenderWith(t => Flex.Row().Children(Text.New(t)))
            .Items(Enumerable.Range(0, 5000).Select(i => $"level {i}").ToList()).OnActivateItem(t => chosen = t);
        await Show(() => Box.New().Children(list));
        using var reader = Read();
        await TreeWith(reader, "\"level 3\"");
        Equal((5000, 4), await reader.Of("level 3", e => ((int)e.GetCurrentPropertyValue(30153 /* SizeOfSet */), (int)e.GetCurrentPropertyValue(30152 /* PositionInSet */))));

        // The one after the last in view, as Narrator goes on: it is there, scrolls in, and brings the next.
        for (int i = 5; i < 40; i++)
        {
            await TreeWith(reader, $"\"level {i}\"");
            await reader.Do<IUIAutomationScrollItemPattern>($"level {i}", 10017, p => p.ScrollIntoView());
        }
        await Until(() => list.ScrollOffsetY >= 35 * 20);
        await reader.Do<IUIAutomationSelectionItemPattern>("level 39", SelectionItem, p => p.Select());
        await Until(() => chosen == "level 39");
    }

    [EngineTest(Alone = true, Window = true)]
    public async Task AControlThatLeavesAndComesBackIsReadAgain()
    {
        var ui = await Show(() => Box.New().Children(Button.New("Play")));
        using var reader = Read();
        await TreeWith(reader, "\"Play\"");
        for (int i = 0; i < 3; i++)
        {
            Layer.RemoveChild(ui);
            // Once in the same frame, too.
            if (i > 0) await Frames(i * 10);
            if (i > 0) Check(!(await reader.Tree()).Contains("\"Play\""), "it is read while it is away");
            Layer.AddChild(ui);
            await TreeWith(reader, "\"Play\"");
        }
        ui.Visible = false;
        await Frames(10);
        Check(!(await reader.Tree()).Contains("\"Play\""), "it is read while it is hidden");
        ui.Visible = true;
        await TreeWith(reader, "\"Play\"");
    }

    /// <summary>AccessKit ends the game on a tree that does not hold together.</summary>
    [EngineTest(Alone = true, Window = true)]
    public async Task WhateverChanges_TheGameGoesOn()
    {
        var random = new Random(1);
        var page = new RandomPage(random);
        await Show(() => page.Mount());
        using var reader = Read();
        await reader.Tree();
        for (int i = 0; i < 300; i++)
        {
            page.Change();
            if (random.Next(3) == 0) await Press(random.Next(2) == 0 ? Key.Tab : Key.Down);
            var tree = reader.Tree();
            await Frames(1 + random.Next(2));
            await tree;
        }
    }
}
