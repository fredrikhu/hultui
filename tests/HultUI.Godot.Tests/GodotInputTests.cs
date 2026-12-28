using HultUI.Core.Events;
using HultUI.Core.Styling;
using CursorShape = global::Godot.Control.CursorShape;
using GKey = global::Godot.Key;
using GMask = global::Godot.KeyModifierMask;
using GJoyButton = global::Godot.JoyButton;
using GMouseButton = global::Godot.MouseButton;

namespace HultUI.Godot.Tests;

public class GodotInputTests
{
    private static KeyCode Code(GKey physical, bool right = false) => GodotInput.ToKeyCode(physical, GKey.None, right);

    [Fact]
    public void Letters_and_digits_go_by_their_place()
    {
        for (int i = 0; i < 26; i++) Assert.Equal(((char)('A' + i)).ToString(), Code(GKey.A + i).ToString());
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal($"Digit{i}", Code(GKey.Key0 + i).ToString());
            Assert.Equal($"Numpad{i}", Code(GKey.Kp0 + i).ToString());
        }
        for (int i = 1; i <= 24; i++) Assert.Equal($"F{i}", Code(GKey.F1 + (i - 1)).ToString());
    }

    [Fact]
    public void Every_key_of_HultUI_has_one_in_Godot_but_these()
    {
        var reached = new HashSet<KeyCode>();
        foreach (var key in Enum.GetValues<GKey>())
        {
            reached.Add(Code(key));
            reached.Add(Code(key, right: true));
        }
        // Godot has no name for them: a keypad's =, and a remote's keys apart from play.
        KeyCode[] missing =
        [
            KeyCode.NumpadEquals, KeyCode.MediaPlay, KeyCode.MediaPause, KeyCode.MediaFastForward, KeyCode.MediaRewind,
        ];
        Assert.Equal(missing.Order(), Enum.GetValues<KeyCode>().Except(reached).Order());
    }

    [Fact]
    public void No_two_keys_of_Godot_are_one_of_HultUI_but_Tab()
    {
        var twice = Enum.GetValues<GKey>().Distinct()
            .GroupBy(k => Code(k)).Where(g => g.Key != KeyCode.Unknown && g.Count() > 1).Select(g => g.Key);
        // Shift+Tab is a key of its own in Godot, Backtab.
        Assert.Equal([KeyCode.Tab], twice);
    }

    [Theory]
    [InlineData(GKey.Shift, KeyCode.ShiftLeft, KeyCode.ShiftRight)]
    [InlineData(GKey.Ctrl, KeyCode.CtrlLeft, KeyCode.CtrlRight)]
    [InlineData(GKey.Alt, KeyCode.AltLeft, KeyCode.AltRight)]
    [InlineData(GKey.Meta, KeyCode.SuperLeft, KeyCode.SuperRight)]
    public void A_modifier_knows_its_side(GKey key, KeyCode left, KeyCode right)
    {
        Assert.Equal(left, Code(key));
        Assert.Equal(right, Code(key, right: true));
    }

    [Fact]
    public void A_key_without_a_place_goes_by_the_layout()
    {
        Assert.Equal(KeyCode.Enter, GodotInput.ToKeyCode(GKey.None, GKey.Enter, right: false));
        Assert.Equal(KeyCode.Unknown, GodotInput.ToKeyCode(GKey.None, GKey.None, right: false));
        // With both, the place: the key a French keyboard types A with is Q's.
        Assert.Equal(KeyCode.Q, GodotInput.ToKeyCode(GKey.Q, GKey.A, right: false));
    }

    [Theory]
    [InlineData(GKey.A, GKey.A, 'a')]
    [InlineData(GKey.Key1, GKey.Key1, '1')]
    [InlineData(GKey.Plus, GKey.Plus, '+')]          // a key of its own on a Swedish keyboard
    [InlineData(GKey.C, (GKey)'С', 'c')]             // Russian: Ctrl+C stays Ctrl+C
    [InlineData(GKey.Semicolon, (GKey)'Ö', 'ö')]     // Swedish
    [InlineData((GKey)'Ö', (GKey)'Ö', 'ö')]
    [InlineData(GKey.Enter, GKey.Enter, 0)]
    [InlineData(GKey.F1, GKey.F1, 0)]
    [InlineData(GKey.Kp1, GKey.Kp1, 0)]
    [InlineData(GKey.None, GKey.None, 0)]
    public void A_shortcut_goes_by_what_the_key_types(GKey keycode, GKey label, int expected) =>
        Assert.Equal(expected, GodotInput.ToLayoutKey(keycode, label));

    [Theory]
    [InlineData('a', KeyModifiers.None, "a")]
    [InlineData('A', KeyModifiers.Shift, "A")]
    [InlineData(' ', KeyModifiers.None, " ")]
    [InlineData(0x1F600, KeyModifiers.None, "😀")]
    [InlineData('c', KeyModifiers.Ctrl, null)]
    [InlineData('c', KeyModifiers.Ctrl | KeyModifiers.Shift, null)]
    [InlineData('f', KeyModifiers.Alt, null)]
    [InlineData('v', KeyModifiers.Super, null)]
    [InlineData('@', KeyModifiers.Ctrl | KeyModifiers.Alt, "@")]     // AltGr
    [InlineData(0, KeyModifiers.None, null)]
    [InlineData('\r', KeyModifiers.None, null)]
    [InlineData('\t', KeyModifiers.None, null)]
    [InlineData('\b', KeyModifiers.None, null)]
    [InlineData(127, KeyModifiers.None, null)]
    [InlineData(0xD800, KeyModifiers.None, null)]
    [InlineData(0x110000, KeyModifiers.None, null)]
    public void Text_is_what_was_typed_and_not_a_shortcut(long unicode, KeyModifiers held, string? expected) =>
        Assert.Equal(expected, GodotInput.ToText(unicode, held));

    [Fact]
    public void Option_types_on_macOS()
    {
        Assert.Equal("ß", GodotInput.ToText('ß', KeyModifiers.Alt, altTypes: true));
        Assert.Null(GodotInput.ToText('ß', KeyModifiers.Ctrl, altTypes: true));
        Assert.Null(GodotInput.ToText('ß', KeyModifiers.Super | KeyModifiers.Alt, altTypes: true));
    }

    [Fact]
    public void Modifiers_are_told_apart()
    {
        Assert.Equal(KeyModifiers.None, GodotInput.ToModifiers(0));
        Assert.Equal(KeyModifiers.Shift, GodotInput.ToModifiers(GMask.MaskShift));
        Assert.Equal(KeyModifiers.Ctrl, GodotInput.ToModifiers(GMask.MaskCtrl));
        Assert.Equal(KeyModifiers.Alt, GodotInput.ToModifiers(GMask.MaskAlt));
        Assert.Equal(KeyModifiers.Super, GodotInput.ToModifiers(GMask.MaskMeta));
        Assert.Equal(KeyModifiers.Ctrl | KeyModifiers.Shift, GodotInput.ToModifiers(GMask.MaskCtrl | GMask.MaskShift));
    }

    [Fact]
    public void Buttons_are_told_apart()
    {
        Assert.Equal(PointerEvent.LeftButton, GodotInput.ToButton(GMouseButton.Left));
        Assert.Equal(PointerEvent.RightButton, GodotInput.ToButton(GMouseButton.Right));
        Assert.Equal(PointerEvent.MiddleButton, GodotInput.ToButton(GMouseButton.Middle));
        Assert.Equal(PointerEvent.BackButton, GodotInput.ToButton(GMouseButton.Xbutton1));
        Assert.Equal(PointerEvent.ForwardButton, GodotInput.ToButton(GMouseButton.Xbutton2));
        Assert.Equal(-1, GodotInput.ToButton(GMouseButton.WheelUp));
        Assert.Equal(-1, GodotInput.ToButton(GMouseButton.None));
    }

    [Theory]
    [InlineData(GMouseButton.WheelUp, 1f, 0f, 1f)]
    [InlineData(GMouseButton.WheelDown, 0.25f, 0f, -0.25f)]
    [InlineData(GMouseButton.WheelLeft, 1f, -1f, 0f)]
    [InlineData(GMouseButton.WheelRight, 2f, 2f, 0f)]
    [InlineData(GMouseButton.WheelUp, 0f, 0f, 1f)]       // one notch where the platform does not say
    public void The_wheel_turns_as_far_as_it_was_turned(GMouseButton button, float factor, float x, float y) =>
        Assert.Equal((x, y), GodotInput.ToWheel(button, factor));

    [Fact]
    public void A_button_is_no_wheel() => Assert.Null(GodotInput.ToWheel(GMouseButton.Left, 1f));

    [Theory]
    [InlineData("abc", 0, 0)]
    [InlineData("abc", 2, 2)]
    [InlineData("abc", 9, 3)]
    [InlineData("a😀b", 1, 1)]
    [InlineData("a😀b", 2, 3)]
    [InlineData("a😀b", 3, 4)]
    [InlineData("", 1, 0)]
    public void A_caret_counted_in_code_points_is_found(string text, int codePoints, int expected) =>
        Assert.Equal(expected, GodotInput.ToUtf16(text, codePoints));

    [Fact]
    public void Every_pointer_shape_has_one_of_Godot()
    {
        CursorType[] arrows = [CursorType.Default, CursorType.None, CursorType.Image];
        foreach (var cursor in Enum.GetValues<CursorType>())
            Assert.Equal(arrows.Contains(cursor), GodotInput.ToShape(cursor) == CursorShape.Arrow);
        Assert.Equal(CursorShape.Vsize, GodotInput.ToShape(CursorType.ResizeNS));
        Assert.Equal(CursorShape.Hsize, GodotInput.ToShape(CursorType.ResizeEW));
        // From the bottom left to the top right is NE-SW, and Godot's "B" is the one that starts at the bottom.
        Assert.Equal(CursorShape.Bdiagsize, GodotInput.ToShape(CursorType.ResizeNESW));
        Assert.Equal(CursorShape.Fdiagsize, GodotInput.ToShape(CursorType.ResizeNWSE));
        Assert.Equal(CursorShape.Hsplit, GodotInput.ToShape(CursorType.ColResize));
        Assert.Equal(CursorShape.Vsplit, GodotInput.ToShape(CursorType.RowResize));
    }

    [Fact]
    public void A_confirms_and_B_goes_back_and_the_rest_is_the_games()
    {
        var named = Enum.GetValues<GJoyButton>().Distinct().Where(b => GodotInput.ToKeyCode(b) != KeyCode.Unknown);
        Assert.Equal([GJoyButton.A, GJoyButton.B], named);
        Assert.Equal(KeyCode.Enter, GodotInput.ToKeyCode(GJoyButton.A));
        Assert.Equal(KeyCode.Escape, GodotInput.ToKeyCode(GJoyButton.B));
    }
}
