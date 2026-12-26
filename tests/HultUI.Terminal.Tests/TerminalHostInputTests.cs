using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;
using Input = HultUI.Core.Events.InputEvent;

namespace HultUI.Terminal.Tests;

/// <summary>A terminal in a window a game shows over its picture (docs/design/HOST-INPUT.md): with the
/// keyboard in it, the program gets the keys and the game none.</summary>
public class TerminalHostInputTests
{
    [Theory]
    [InlineData(KeyModifiers.None)]
    [InlineData(KeyModifiers.Shift)]
    [InlineData(KeyModifiers.Ctrl)]
    [InlineData(KeyModifiers.Alt)]
    public void EveryKey_IsUsed(KeyModifiers modifiers)
    {
        foreach (var key in Enum.GetValues<KeyCode>())
        {
            // The window's: the developer tools, and the terminal's own menu, which opens one.
            if (key is KeyCode.Unknown or KeyCode.F11 or KeyCode.F12) continue;
            using var term = Term.Shown();
            Assert.True(term.Window.Window.SendInput(new Input.KeyInput(key, modifiers, IsDown: true, IsRepeat: false)), $"{key}");
            Assert.True(term.Window.Window.SendInput(new Input.KeyInput(key, modifiers, IsDown: false, IsRepeat: false)), $"{key}");
        }
    }

    [Fact]
    public void WhatIsTyped_AndAPress_AreUsed_AndNothingOnceTheFocusHasLeft()
    {
        using var term = Term.Shown();
        var window = term.Window.Window;

        Assert.True(window.SendInput(new Input.TextInputInput("ls")));
        term.Expect("ls");
        Assert.True(window.HasUiAt(new Point(200, 150)));

        window.ClearFocus();
        Assert.False(window.SendInput(new Input.KeyInput(KeyCode.W, KeyModifiers.None, IsDown: true, IsRepeat: false)));
        Assert.False(window.SendInput(new Input.TextInputInput("w")));
    }
}
