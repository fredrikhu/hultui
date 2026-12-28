using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Button = HultUI.Core.Builders.Button;
using Color = HultUI.Core.Primitives.Color;
using Theme = HultUI.Core.Styling.Theme;

namespace HultUI.Godot.EngineTests;

using Text = HultUI.Core.Builders.Text;

/// <summary>When the tree is built, kept and let go of.</summary>
public partial class LifeTests : Stage
{
    [EngineTest]
    public async Task The_tree_is_built_when_the_control_enters_the_scene()
    {
        int built = 0, mounted = 0;
        var ui = new HultUIControl { RootFactory = () => { built++; return Button.New("One"); } };
        ui.Mounted += () => { mounted++; Check(ui.Window is not null); };
        Check(ui.Window is null);
        Layer.AddChild(ui);
        Equal((1, 1), (built, mounted));
        await Frames(3);
        Equal((1, 1), (built, mounted));
        Equal(1, ui.Picture!.Uploads);
    }

    [EngineTest]
    public async Task A_factory_set_later_builds_it_then()
    {
        var ui = new HultUIControl();
        Layer.AddChild(ui);
        await Frames(2);
        Check(ui.Window is null);
        ui.RootFactory = () => Button.New("Late");
        Check(ui.Window is not null);
        await Frames(2);
        Equal(1, ui.Picture!.Uploads);
    }

    [EngineTest]
    public async Task Taken_out_and_put_back_it_is_as_it_was()
    {
        TextInputElement field = null!;
        int built = 0;
        var ui = await Show(() => { built++; return field = TextInput.New("").Width(200).Height(34); });
        var window = ui.Window;
        await Click(Middle(ui, field));
        await Type("half a na");
        Check(ui.IsTyping);

        Layer.RemoveChild(ui);
        await Frames(3);
        Check(window!.IsHidden);
        Check(!ui.IsTyping);
        int uploads = ui.Picture!.Uploads;
        field.Text = "half a name";
        await Frames(10);
        Equal(uploads, ui.Picture.Uploads, "pictures of a control out of the scene");

        Layer.AddChild(ui);
        await Frames(5);
        Equal(1, built);
        Equal(window, ui.Window);
        Equal("half a name", field.Text);
        Check(ui.Picture.Uploads > uploads);
        await Click(Middle(ui, field));
        await Type("s");
        Check(field.Text.Contains('s'));
    }

    [EngineTest]
    public async Task Freed_it_lets_go_of_its_window()
    {
        var ui = await Show(() => Button.New("One"));
        bool closed = false;
        ui.Window!.Closed += () => closed = true;
        ui.QueueFree();
        await Frames(3);
        Check(closed);
        Equal(0, HultUIApplicationHost.Application!.Windows.Count);

        // As on a change of scene: some frames with nothing, then a new one.
        await Frames(20);
        int clicks = 0;
        ButtonElement button = null!;
        var next = await Show(() => button = Button.New("Two").OnClick(_ => clicks++));
        await Click(Middle(next, button));
        Equal(1, clicks);
    }

    [EngineTest]
    public async Task Freed_out_of_the_scene_too()
    {
        var ui = await Show(() => Button.New("One"));
        Layer.RemoveChild(ui);
        await Frames(2);
        ui.Free();
        await Frames(2);
        Equal(0, HultUIApplicationHost.Application!.Windows.Count);
    }

    [EngineTest]
    public async Task A_handler_may_free_its_own_control()
    {
        HultUIControl ui = null!;
        ButtonElement leave = null!, free = null!;
        ui = await Show(() => Flex.Row(gap: 8).Children(
            leave = Button.New("Leave").OnClick(_ => Layer.RemoveChild(ui)),
            free = Button.New("Free").OnClick(_ => ui.QueueFree())));
        await Click(Middle(ui, leave));
        Check(!ui.IsInsideTree());
        Layer.AddChild(ui);
        await Frames(2);
        await Click(Middle(ui, free));
        await Frames(2);
        Check(!IsInstanceValid(ui));
        Equal(0, HultUIApplicationHost.Application!.Windows.Count);
    }

    [EngineTest]
    public async Task A_factory_that_fails_leaves_nothing_behind()
    {
        var ui = new HultUIControl();
        Layer.AddChild(ui);
        string? said = null;
        try { ui.RootFactory = () => throw new InvalidOperationException("no tree today"); }
        catch (InvalidOperationException e) { said = e.Message; }
        Equal("no tree today", said);
        Check(ui.Window is null);
        await Frames(3);
        Equal(0, HultUIApplicationHost.Application!.Windows.Count);
        ui.RootFactory = () => Button.New("Now");
        await Frames(2);
        Equal(1, ui.Picture!.Uploads);
    }

    /// <summary>Overrides what a game overrides, and never calls the base.</summary>
    private sealed partial class Menu : HultUIControl
    {
        public int Clicks, Readied, Processed;
        public ButtonElement Button = null!;
        public TextInputElement Field = null!;

        public Menu() => RootFactory = () => Flex.Column(gap: 8).Children(
            Button = Core.Builders.Button.New("Go").OnClick(_ => Clicks++),
            Field = TextInput.New("").Width(200).Height(34));

        public override void _EnterTree() { }
        public override void _ExitTree() { }
        public override void _Ready() => Readied++;
        public override void _Process(double delta) => Processed++;
        public override void _Input(InputEvent e) { }
        public override void _GuiInput(InputEvent e) { }
        public override void _Notification(int what) { }
        public override void _Draw() { }
    }

    [EngineTest]
    public async Task A_derived_class_need_not_call_the_base()
    {
        var menu = new Menu();
        menu.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        Layer.AddChild(menu);
        await Frames(3);
        await Click(Middle(menu, menu.Button));
        await Click(Middle(menu, menu.Field));
        await Type("abc");
        Equal((1, 1, "abc"), (menu.Clicks, menu.Readied, menu.Field.Text));
        Check(menu.Processed > 3);
        await Click(new Vector2(700, 500));
        Check(!menu.IsTyping);
        menu.QueueFree();
        await Frames(3);
        Equal(0, HultUIApplicationHost.Application!.Windows.Count);
    }

    [EngineTest]
    public async Task A_menu_moves_while_the_game_stands_still()
    {
        HultUIControl ui = null!;
        ButtonElement quit = null!;
        bool? answer = null;
        ui = await Show(() => quit = Button.New("Quit").OnClick(async _ => answer = await Dialog.Confirm(ui.Window!, "Quit?", "Really?", "Quit", "Stay")));
        GetTree().Paused = true;
        Engine.TimeScale = 0;
        await Click(Middle(ui, quit));
        await Still(ui);
        int before = ui.Picture!.Uploads;
        Check(before > 3);      // the dialog came in over several frames
        await Press(Key.Escape);
        await Until(() => answer == false);
    }

    [EngineTest]
    public async Task Nothing_is_drawn_when_nothing_changes()
    {
        TextElement text = null!;
        var ui = await Show(() => text = Text.New("0"));
        await Still(ui);
        int uploads = ui.Picture!.Uploads;
        await Frames(60);
        Equal(uploads, ui.Picture.Uploads);
        text.Content = "1";
        await Frames(2);
        Equal(uploads + 1, ui.Picture.Uploads);
        // One tile; on the card nothing is sent.
        if (ui.PlatformWindow!.Card is null) Check(ui.Picture.LastBytes is > 0 and <= 256 * 256 * 4);
        else Equal(0, ui.Picture.LastBytes);
    }

    [EngineTest]
    public async Task Hidden_it_draws_nothing_and_takes_nothing()
    {
        TextElement text = null!;
        int clicks = 0;
        ButtonElement button = null!;
        var ui = await Show(() => Flex.Column().Children(text = Text.New("0"), button = Button.New("Go").OnClick(_ => clicks++)));
        await Still(ui);
        var at = Middle(ui, button);
        // By what it is in, too.
        foreach (var hide in new Control[] { ui, Layer })
        {
            hide.Visible = false;
            await Frames(2);
            Check(ui.Window!.IsHidden);
            int uploads = ui.Picture!.Uploads, game = GameClicks;
            text.Content += "1";
            await Click(at);
            await Frames(3);
            Equal((uploads, 0, game + 1), (ui.Picture.Uploads, clicks, GameClicks));
            hide.Visible = true;
            await Frames(3);
            Check(!ui.Window.IsHidden);
            Check(ui.Picture.Uploads > uploads);
        }
        await Click(at);
        Equal(1, clicks);
    }

    [EngineTest]
    public async Task The_window_hides_the_control()
    {
        var ui = await Show(() => Button.New("One"));
        ui.Window!.Hide();
        Check(!ui.Visible);
        await Frames(2);
        ui.Window.Show();
        Check(ui.Visible);
        Check(!ui.Window.IsHidden);
        // Out of the scene it can be asked for and not seen.
        Layer.RemoveChild(ui);
        ui.Window.Show();
        Check(ui.Window.IsHidden);
        Layer.AddChild(ui);
        Check(!ui.Window.IsHidden);
    }

    [EngineTest]
    public async Task Its_size_is_the_controls()
    {
        BoxElement root = null!;
        var ui = await Show(() => root = Box.New().Width(Dimension.Percent(100)).Height(Dimension.Percent(100)), new Rect2(10, 20, 301, 199));
        Near(301, root.WindowBorderBox.Width, 0.6f);
        Near(199, root.WindowBorderBox.Height, 0.6f);
        ui.Size = new Vector2(150, 80);
        await Frames(2);
        Near(150, root.WindowBorderBox.Width, 0.6f);
        // No container has sized it yet.
        ui.Size = Vector2.Zero;
        await Frames(2);
        ui.Size = new Vector2(200, 100);
        await Frames(2);
        Near(200, root.WindowBorderBox.Width, 0.6f);
        // One that grows is never a frame behind.
        for (int i = 0; i < 20; i++)
        {
            ui.Size += new Vector2(5, 5);
            int uploads = ui.Picture!.Uploads;
            await Frames(1);
            Equal(uploads + 1, ui.Picture.Uploads);
            Near(ui.Size.X, root.WindowBorderBox.Width, 0.6f);
            Near(ui.Size.X * GetViewport().GetStretchTransform().Scale.X, ui.Picture.Size.X, 0.6f);
        }
    }

    [EngineTest]
    public async Task The_players_zoom_makes_it_larger()
    {
        BoxElement root = null!;
        ButtonElement button = null!;
        int clicks = 0;
        var ui = await Show(() => root = Box.New().Width(Dimension.Percent(100)).Height(Dimension.Percent(100)).Padding(100).Children(
            button = Button.New("Go").OnClick(_ => clicks++)), new Rect2(0, 0, 600, 400), c => c.UserScale = 2);
        Near(300, root.WindowBorderBox.Width);
        await Click(Middle(ui, button));
        Equal(1, clicks);
        ui.UserScale = 0.5f;
        await Frames(2);
        Near(1200, root.WindowBorderBox.Width);
        await Click(Middle(ui, button));
        Equal(2, clicks);
        ui.UserScale = 99;
        Equal(3f, ui.UserScale);
        ui.UserScale = 0;
        Equal(0.5f, ui.UserScale);
        ui.UserScale = float.NaN;
        Equal(1f, ui.UserScale);
    }

    [EngineTest]
    public async Task The_theme_is_everybodys()
    {
        var before = HultUIApplicationHost.Theme;
        var ui = await Show(() => Button.New("One"));
        HultUIApplicationHost.Theme = Theme.Light;
        Equal(Theme.Light, HultUIApplicationHost.Application!.Theme);
        await Frames(2);
        HultUIApplicationHost.Theme = before;
        Equal(before, HultUIApplicationHost.Theme);
    }

    [EngineTest]
    public async Task Another_window_of_HultUI_is_refused_with_a_reason()
    {
        await Show(() => Button.New("One"));
        string said = "";
        try { HultUIApplicationHost.Application!.CreateWindow("Second", 100, 100); }
        catch (InvalidOperationException e) { said = e.Message; }
        Check(said.Contains(nameof(HultUIControl)));
        await Frames(2);
    }

    [EngineTest]
    public async Task It_hears_when_the_games_window_is_left()
    {
        var ui = await Show(() => Button.New("One"));
        var heard = new List<string>();
        ui.Window!.Activated += () => heard.Add("in");
        ui.Window.Deactivated += () => heard.Add("out");
        GetWindow().PropagateNotification((int)NotificationWMWindowFocusOut);
        await Frames(2);
        GetWindow().PropagateNotification((int)NotificationWMWindowFocusIn);
        await Frames(2);
        Equal("out,in", string.Join(",", heard));
    }

    [EngineTest]
    public async Task Closed_by_the_app_it_is_empty()
    {
        int built = 0, closed = 0;
        var ui = await Show(() => { built++; return Button.New("One"); });
        var window = ui.Window!;
        window.Closed += () => closed++;
        window.Close();
        await Frames(3);
        Equal(1, closed);
        Check(ui.Window is null && ui.Picture is null && !ui.IsTyping);
        await Click(new Vector2(200, 200));
        Equal(1, GameClicks);
        Layer.RemoveChild(ui);
        Layer.AddChild(ui);
        await Frames(2);
        Equal(2, built);
        var next = ui.Window;
        Check(next is not null && next != window);
        // The one before, closed once more.
        window.Close();
        await Frames(2);
        Check(ui.Window == next && ui.Picture is not null);
    }

    [EngineTest]
    public async Task A_handler_that_fails_ends_nothing()
    {
        ButtonElement bad = null!, good = null!;
        int clicks = 0;
        var ui = await Show(() => Flex.Row(gap: 8).Children(
            bad = Button.New("Bad").OnClick(_ => throw new InvalidOperationException("the test's own")),
            good = Button.New("Good").OnClick(_ => clicks++)));
        await Click(Middle(ui, bad));
        await Click(Middle(ui, good));
        Equal(1, clicks);
        // One that comes back in a later frame.
        Application.InvokeOnMainThread(() => throw new InvalidOperationException("the test's own"));
        await Frames(3);
        await Click(Middle(ui, good));
        Equal(2, clicks);
    }

    [EngineTest]
    public async Task Work_from_another_thread_comes_back()
    {
        TextElement text = null!;
        int here = System.Environment.CurrentManagedThreadId, there = 0, back = 0;
        await Show(() => text = Text.New(""));
        _ = Task.Run(() =>
        {
            there = System.Environment.CurrentManagedThreadId;
            Application.InvokeOnMainThread(() => { back = System.Environment.CurrentManagedThreadId; text.Content = "done"; });
        });
        await Until(() => text.Content == "done");
        Check(there != here && back == here);
    }

    [EngineTest]
    public async Task Developer_keys_are_the_games()
    {
        var ui = await Show(() => Button.New("One"));
        ui.GrabFocus();
        await Frames(1);
        await Press(Key.F11);
        await Press(Key.F12);
        Check(GameKeys.Contains(Key.F11) && GameKeys.Contains(Key.F12));
    }
}
