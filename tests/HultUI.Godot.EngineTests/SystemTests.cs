using System.Runtime.InteropServices;
using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Platform;
using HultUI.Core.Styling;
using Button = HultUI.Core.Builders.Button;
using HColor = HultUI.Core.Primitives.Color;

namespace HultUI.Godot.EngineTests;

/// <summary>What Godot asks of Windows for HultUI: the clipboard, the pointer, the input method and the file dialogs.
/// Only on a desktop of its own (run.py --window).</summary>
public partial class SystemTests : Stage
{
    private static readonly Vector2 Empty = new(700, 500);
    private TextInputElement _field = null!;
    private TextInputElement _secret = null!;
    private ButtonElement _button = null!;

    private Task<HultUIControl> Form() => Show(() => Flex.Column(gap: 8).Children(
        _field = TextInput.New("").Width(300).Height(34),
        _secret = TextInput.New("").Password().Width(300).Height(34),
        _button = Button.New("Go")));

    private static bool InputMethodIsOn()
    {
        nint context = ImmGetContext(Hwnd);
        if (context != 0) ImmReleaseContext(Hwnd, context);
        return context != 0;
    }

    private static nint Hwnd => (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);

    [EngineTest(Alone = true)]
    public async Task Text_goes_through_the_clipboard()
    {
        var ui = await Form();
        await Click(Middle(ui, _field));
        await Type("Åse 東京 😀");
        await Press(Key.A, ctrl: true);
        await Press(Key.C, ctrl: true);
        Equal("Åse 東京 😀", DisplayServer.ClipboardGet());
        DisplayServer.ClipboardSet("from 😀 elsewhere");
        await Press(Key.V, ctrl: true);
        Equal("from 😀 elsewhere", _field.Text);
        var clipboard = ui.PlatformWindow!.Clipboard;
        Check(clipboard.HasFormat(ClipboardFormats.PlainText) && !clipboard.HasFormat(ClipboardFormats.Png));
        clipboard.Clear();
        Check(!clipboard.HasFormat(ClipboardFormats.PlainText));
        Equal(null, clipboard.GetText());
    }

    [EngineTest(Alone = true)]
    public async Task A_picture_comes_from_the_clipboard()
    {
        var ui = await Form();
        using var picture = global::Godot.Image.CreateEmpty(3, 2, false, global::Godot.Image.Format.Rgba8);
        picture.Fill(Colors.Orange);
        byte[] png = picture.SavePngToBuffer();
        nint memory = GlobalAlloc(2, png.Length);
        Marshal.Copy(png, 0, GlobalLock(memory), png.Length);
        GlobalUnlock(memory);
        Check(OpenClipboard(Hwnd) && EmptyClipboard() && SetClipboardData(RegisterClipboardFormatW("PNG"), memory) != 0);
        CloseClipboard();

        var clipboard = ui.PlatformWindow!.Clipboard;
        Check(clipboard.HasFormat(ClipboardFormats.Png) && !clipboard.HasFormat(ClipboardFormats.PlainText));
        using var back = new global::Godot.Image();
        Equal(Error.Ok, back.LoadPngFromBuffer(clipboard.GetData(ClipboardFormats.Png)));
        Equal((3, 2, Colors.Orange.ToHtml()), (back.GetWidth(), back.GetHeight(), back.GetPixel(1, 1).ToHtml()));
        clipboard.Clear();
    }

    [EngineTest(Alone = true)]
    public async Task A_pointer_that_is_hidden_comes_back()
    {
        BoxElement box = null!;
        var ui = await Show(() => box = Box.New().Width(200).Height(200).Background(HColor.White).Cursor(CursorType.None));
        var at = Middle(ui, box);
        async Task Hide()
        {
            await Move(at);
            await Frames(2);
            Equal(Input.MouseModeEnum.Hidden, Input.MouseMode);
        }
        await Hide();
        await Move(Empty);
        await Frames(2);
        Equal(Input.MouseModeEnum.Visible, Input.MouseMode);

        await Hide();
        ui.Visible = false;
        await Frames(3);
        Equal(Input.MouseModeEnum.Visible, Input.MouseMode, "after the control was hidden");
        ui.Visible = true;
        await Move(Empty);
        await Hide();
        Layer.RemoveChild(ui);
        await Frames(3);
        Equal(Input.MouseModeEnum.Visible, Input.MouseMode, "after the control was taken out");
        Layer.AddChild(ui);
        await Move(Empty);
        await Hide();
        ui.QueueFree();
        await Frames(3);
        Equal(Input.MouseModeEnum.Visible, Input.MouseMode, "after the control was freed");
    }

    [EngineTest(Alone = true)]
    public async Task A_window_the_app_closes_gives_back_the_pointer_and_the_input_method()
    {
        BoxElement box = null!;
        TextInputElement field = null!;
        var ui = await Show(() => Flex.Column().Children(
            field = TextInput.New("").Width(200).Height(34),
            box = Box.New().Width(200).Height(200).Background(HColor.White).Cursor(CursorType.None)));
        await Click(Middle(ui, field));
        await Move(Middle(ui, box));
        await Frames(2);
        Equal(Input.MouseModeEnum.Hidden, Input.MouseMode);
        Check(InputMethodIsOn());
        ui.Window!.Close();
        Equal(Input.MouseModeEnum.Visible, Input.MouseMode);
        Check(!InputMethodIsOn());
    }

    [EngineTest(Alone = true)]
    public async Task A_pointer_the_game_hid_stays_hidden()
    {
        BoxElement box = null!;
        var ui = await Show(() => box = Box.New().Width(200).Height(200).Background(HColor.White).Cursor(CursorType.None));
        Input.MouseMode = Input.MouseModeEnum.Hidden;
        await Move(Middle(ui, box));
        await Frames(2);
        await Move(Empty);
        await Frames(2);
        Equal(Input.MouseModeEnum.Hidden, Input.MouseMode);
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    [EngineTest(Alone = true)]
    public async Task The_input_method_is_on_in_a_field_only()
    {
        var ui = await Form();
        var line = new LineEdit { Position = new Vector2(500, 60), Size = new Vector2(160, 32) };
        Layer.AddChild(line);
        await Frames(2);
        static bool On() => InputMethodIsOn();
        Check(!On());
        await Click(Middle(ui, _field));
        Check(On());
        await Click(Middle(ui, _secret));
        Check(!On(), "on in a password");
        await Click(Middle(ui, _field));
        Check(On());
        await Click(Middle(ui, _button));
        Check(!On(), "on with a button focused");
        // Godot's own field turns it on for itself, before or after HultUI's lets go.
        await Click(Middle(ui, _field));
        await Click(line.GetGlobalRect().GetCenter());
        Check(On(), "off in Godot's field");
        // One of HultUI's that is given the focus by code, and does not get to keep it, takes nothing from there.
        _field.Focus();
        await Frames(2);
        Check(line.HasFocus() && On(), "off in Godot's field after HultUI's asked for the focus");
        await Click(Middle(ui, _field));
        Check(On(), "off after Godot's field");
        await Click(Empty);
        Check(!On(), "on in the game");
        await Click(Middle(ui, _field));
        Layer.RemoveChild(ui);
        await Frames(1);
        Check(!On(), "on after the control was taken out");
        Layer.AddChild(ui);
    }

    // Windows does not say where they are without an input method to show them: this is what it was told.
    [EngineTest(Alone = true)]
    public async Task The_candidates_are_under_the_caret()
    {
        var ui = await Form();
        ui.Position = new Vector2(100, 150);
        foreach (float scale in new[] { 1f, 1.5f })
        {
            GetWindow().ContentScaleFactor = scale;
            await Frames(3);
            await Click(Middle(ui, _field));
            await Type("abc");
            await Frames(2);
            var box = _field.WindowBorderBox;
            var corner = GetViewport().GetScreenTransform() * new Vector2(100 + box.X, 150 + box.Y);
            var first = ui.InputMethodAt - corner;
            Check(first.X > 0 && first.X < 80 * scale && first.Y > 10 * scale && first.Y <= 36 * scale, $"{first} from the field's corner");
            await Type("defghi");
            await Frames(2);
            Check(ui.InputMethodAt.X - corner.X > first.X + 20 * scale);
            _field.Text = "";
        }
    }

    [EngineTest(Alone = true)]
    public async Task The_candidates_are_under_the_caret_of_a_panel()
    {
        TextInputElement field = null!;
        var panel = await ShowPanel(() => Flex.Column().Padding(100).Children(field = TextInput.New("").Width(300).Height(34)),
            new Vector3(0, 0, -1), new Vector3(0, 30, 0), p => p.UserScale = 1.5f);
        await Click(Middle(panel, field));
        await Type("abc");
        await Frames(2);
        Vector2 Corner(float x, float y) => GetViewport().GetScreenTransform() * On(panel, new Vector2(x, y) * 1.5f);
        var box = field.WindowBorderBox;
        Vector2 from = Corner(box.X, box.Y), to = Corner(box.X + 80, box.Bottom + 4), first = panel.Control.InputMethodAt;
        Check(first.X > from.X && first.X < to.X && first.Y > from.Y && first.Y < to.Y, $"{first} is not in {from}..{to}");
        await Type("defghi");
        await Frames(2);
        Check(panel.Control.InputMethodAt.X > first.X + 20, $"{panel.Control.InputMethodAt} after {first}");
    }

    [EngineTest]
    public async Task What_is_composed_shows_and_is_typed()
    {
        var ui = await Form();
        await Click(Middle(ui, _field));
        await Type("a");
        ui.Compose("にほん", new Vector2I(3, 0));
        await Frames(2);
        Equal("a", _field.Text);
        Equal(("にほん", 3, 0), Composed());
        // The part being converted, after a character of two units.
        ui.Compose("😀本語", new Vector2I(1, 2));
        Equal(("😀本語", 2, 2), Composed());
        ui.Compose("", Vector2I.Zero);
        await Type("日本");
        Equal("a日本", _field.Text);
        Equal(("", 0, 0), Composed());
        Equal(0, GameKeys.Count);

        // The field's own, which it tells nobody.
        (string, int, int) Composed()
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            object state = typeof(TextInputElement).GetField("_composition", any)!.GetValue(_field)!;
            object? Of(string name) => state.GetType().GetProperty(name, any)?.GetValue(state) ?? state.GetType().GetField(name, any)?.GetValue(state);
            return ((string?)Of("Text") ?? "", (int)Of("SegmentStart")!, (int)Of("SegmentLength")!);
        }
    }

    [EngineTest(Alone = true)]
    public async Task The_systems_dialogs_answer()
    {
        var ui = await Form();
        var dialogs = ui.PlatformWindow!.FileDialogs;
        Check(dialogs.IsAvailable);
        string folder = Directory.CreateTempSubdirectory("hultui-dialog-").FullName;
        try
        {
            FileDialogFilter[] saves = [new("Saves", "sav;bak"), new("All files", "*")];
            var save = dialogs.SaveFileAsync("slot 1.sav", folder, saves);
            await Answer(1);
            await Until(() => save.IsCompleted, 15);
            Equal(Path.Combine(folder, "slot 1.sav"), save.Result);

            var open = dialogs.OpenFilesAsync(folder, saves);
            await Answer(2);
            await Until(() => open.IsCompleted, 15);
            Equal(0, open.Result.Count);

            using var enough = new CancellationTokenSource();
            var folders = dialogs.OpenFolderAsync(folder, enough.Token);
            enough.Cancel();
            await Until(() => folders.IsCompleted, 15);
            Check(folders.IsCanceled);
            await Answer(2);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Presses OK (1) or Cancel (2) in the dialog that is open, once it is. Nothing is "visible" to Windows here,
    /// on a desktop nobody sees.</summary>
    private async Task Answer(int button)
    {
        nint dialog = 0;
        await Until(() =>
        {
            EnumWindows((window, _) =>
            {
                var name = new char[16];
                int length = GetClassNameW(window, name, name.Length);
                GetWindowThreadProcessId(window, out int process);
                if (process == System.Environment.ProcessId && new string(name, 0, length) == "#32770") dialog = window;
                return true;
            }, 0);
            return dialog != 0;
        }, 15);
        // It takes no answer before it has filled itself.
        for (int i = 0; i < 60 && IsWindow(dialog); i++)
        {
            await Frames(10);
            PostMessageW(dialog, 0x0111, button, 0);
        }
        await Until(() => !IsWindow(dialog), 15);
    }

    // The way in from Windows itself: its messages, not events made here.
    [EngineTest(Alone = true)]
    public async Task Windows_own_messages_arrive()
    {
        var ui = await Form();
        var at = (Vector2I)(ui.GetViewport().GetScreenTransform() * Middle(ui, _field));
        nint point = (at.Y << 16) | at.X;
        PostMessageW(Hwnd, 0x0200, 0, point);
        await Frames(3);
        PostMessageW(Hwnd, 0x0201, 1, point);
        await Frames(3);
        PostMessageW(Hwnd, 0x0202, 0, point);
        await Frames(3);
        Equal(_field, ui.Window!.FocusedElement);
        foreach (var (key, scan) in new[] { ('H', 0x23), ('I', 0x17) })
        {
            PostMessageW(Hwnd, 0x0100, key, 1 | (scan << 16));
            await Frames(3);
            PostMessageW(Hwnd, 0x0101, key, unchecked((int)0xC0000001) | (scan << 16));
            await Frames(3);
        }
        Equal("hi", _field.Text);
        Equal(0, GameKeys.Count);
    }

    private delegate bool WindowCallback(nint window, nint data);

    [DllImport("user32")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32")] private static extern bool EmptyClipboard();
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32")] private static extern nint GlobalAlloc(uint flags, nint size);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("imm32")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32")] private static extern bool ImmReleaseContext(nint window, nint context);
    [DllImport("user32")] private static extern bool EnumWindows(WindowCallback callback, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, [Out] char[] name, int length);
    [DllImport("user32")] private static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32")] private static extern bool IsWindow(nint window);
    [DllImport("user32")] private static extern bool PostMessageW(nint window, uint message, nint w, nint l);
}
