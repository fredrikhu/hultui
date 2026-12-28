using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The colour picker's field: what opens and closes its panel, where the keyboard goes, and which colour is
/// left afterwards. The panel's own parts are in <see cref="ColorPanelTests"/>.
/// </summary>
public class ColorPickerTests
{
    private static readonly Color Blue = Color.FromHex("#0080FF");

    private static (HeadlessSession Session, ColorPickerElement Picker, List<string> Told) Mount(Color? value = null, bool dpad = false)
    {
        var told = new List<string>();
        var picker = ColorPicker.New(value ?? Blue).AccessibleName("Accent").Changed(c => told.Add(c.ToHex()));
        var session = HeadlessSession.Create(500, 500);
        session.Window.Window.ArrowKeysMoveFocus = dpad;
        session.Window.SetRoot(Flex.Column(gap: 8).Padding(20).AlignItems(AlignItems.FlexStart).Children(picker, Button.New("Next")));
        session.PumpFrame();
        return (session, picker, told);
    }

    private static string? Focused(HeadlessSession session) => session.Window.Find(n => n.IsFocused)?.Node.Name;

    // ── Opening and closing ──────────────────────────────────────────────

    [Theory]
    [InlineData(KeyCode.Enter)]
    [InlineData(KeyCode.Space)]
    [InlineData(KeyCode.Down)]
    [InlineData(KeyCode.F4)]
    public void AKeyOpensIt_AndTheKeyboardGoesInAndComesBack(KeyCode key)
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        picker.Focus();
        session.Window.PressKey(key);
        session.PumpFrames(2);
        Assert.True(picker.IsOpen);
        Assert.NotNull(picker.Panel);
        Assert.Equal("Saturation", Focused(session));
        // A dialog with the field's name, under the field.
        var card = session.Window.FindByAutomationId("color-picker")!;
        Assert.Equal((AccessibilityRole.Dialog, "Accent"), (card.Node.Role, card.Node.Name));
        Assert.True(card.Element.WindowBorderBox.Y >= picker.WindowBorderBox.Bottom);
        Assert.True(session.Window.FindByRole(AccessibilityRole.ComboBox)!.Node.Expanded);

        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Null(picker.Panel);
        Assert.True(picker.IsFocused);
        Assert.False(session.Window.FindByRole(AccessibilityRole.ComboBox)!.Node.Expanded);
        Assert.Empty(told);
    }

    [Fact]
    public void AClickOpensIt_AndASecondOneClosesIt()
    {
        var (session, picker, _) = Mount();
        using var _s = session;
        session.Window.Click(picker);
        session.PumpFrames(2);
        Assert.True(picker.IsOpen);
        session.Window.Click(picker);
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
    }

    [Fact]
    public void TheColourIsLive_AndEnterKeepsIt()
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        picker.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.Window.PressKey(KeyCode.PageDown);
        Assert.Equal(["#0073E6"], told);
        Assert.Equal("#0073E6", picker.DisplayText);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame();
        Assert.False(picker.IsOpen);
        Assert.Equal("#0073E6", picker.Value.ToHex());
        Assert.Single(told);
    }

    [Fact]
    public void APressOutside_KeepsTheColour()
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        picker.OpenPopup();
        session.PumpFrames(2);
        session.Window.PressKey(KeyCode.PageDown);
        session.Window.Click(490, 490);
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Equal("#0073E6", picker.Value.ToHex());
        Assert.Single(told);
    }

    [Fact]
    public void Escape_PutsBackTheColourThereWas_AndTellsSo()
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        picker.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.Window.PressKey(KeyCode.PageDown);
        session.Window.PressKey(KeyCode.PageDown);
        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Equal(Blue, picker.Value);
        Assert.Equal(["#0073E6", "#0066CC", "#0080FF"], told);

        // With nothing changed there is nothing to tell.
        told.Clear();
        session.Window.PressKey(KeyCode.Enter);
        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Empty(told);
    }

    /// <summary>A short colour is taken as the focus leaves the text, and Escape takes the focus away.</summary>
    [Fact]
    public void Escape_WithAShortColourTyped_DoesNotTakeIt()
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        picker.OpenPopup();
        session.PumpFrames(2);
        Type(session, "#f00");
        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Equal(Blue, picker.Value);
        Assert.Empty(told);
    }

    [Fact]
    public void Enter_WithAShortColourTyped_TakesItAndCloses()
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        picker.OpenPopup();
        session.PumpFrames(2);
        Type(session, "#f00");
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Equal(["#FF0000"], told);
        Assert.Equal(Color.Red, picker.Value);
    }

    private static void Type(HeadlessSession session, string text)
    {
        session.Window.GetByText("Hex colour").Focus();
        session.Window.PressKey(KeyCode.A, KeyModifiers.Ctrl);
        session.Window.TypeText(text);
    }

    // ── The app's side ───────────────────────────────────────────────────

    private sealed class Page : Component
    {
        public readonly Ref<ColorPickerElement> Picker = new();
        public Color Color = Blue;
        public bool ReadOnly;
        public int Builds;
        public void Refresh() => MarkDirty();
        public override Element Build()
        {
            Builds++;
            return Flex.Column().AlignItems(AlignItems.FlexStart).Children(
                ColorPicker.New(Color).AccessibleName("Accent").ReadOnly(ReadOnly).Changed(c => { Color = c; MarkDirty(); }).WithRef(Picker));
        }
    }

    /// <summary>The usual app: it keeps the colour and builds again with each one, the panel open.</summary>
    [Fact]
    public void AnAppThatBuildsAgainWithEachColour_KeepsThePanelOpen()
    {
        var page = new Page();
        using var session = HeadlessSession.Create(500, 500);
        session.Window.SetRoot(page.Mount());
        session.PumpFrame();
        var picker = page.Picker.Current!;
        picker.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        var panel = picker.Panel;
        int builds = page.Builds;
        for (int i = 1; i <= 10; i++)
        {
            session.Window.PressKey(KeyCode.PageDown);
            session.PumpFrame();
            Assert.Equal(builds + i, page.Builds);
        }
        Assert.Same(picker, page.Picker.Current);
        Assert.Same(panel, picker.Panel);
        Assert.Equal(Color.Black, page.Color);
        Assert.True(session.Window.FindByRole(AccessibilityRole.ComboBox)!.Node.Expanded);

        // Black, by way of the app, and up again in the hue there was.
        for (int i = 0; i < 10; i++) { session.Window.PressKey(KeyCode.PageUp); session.PumpFrame(); }
        Assert.Equal(Blue, page.Color);

        session.Window.PressKey(KeyCode.PageDown);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Escape);
        session.PumpFrames(2);
        Assert.Equal(Blue, page.Color);
        Assert.False(picker.IsOpen);
    }

    [Fact]
    public void AnAppThatMakesItReadOnly_ClosesIt()
    {
        var page = new Page();
        using var session = HeadlessSession.Create(500, 500);
        session.Window.SetRoot(page.Mount());
        session.PumpFrame();
        page.Picker.Current!.OpenPopup();
        session.PumpFrames(2);
        page.ReadOnly = true;
        page.Refresh();
        session.PumpFrames(2);
        Assert.False(page.Picker.Current!.IsOpen);
        Assert.Empty(session.Window.OverlayContents);
    }

    [Fact]
    public void AColourSetFromCode_IsShownInTheOpenPanel_AndNotTold()
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        picker.OpenPopup();
        session.PumpFrames(2);
        picker.Value = Color.Red;
        session.PumpFrame();
        Assert.Equal(Color.Red, picker.Panel!.Value);
        Assert.Equal("#FF0000", session.Window.GetByText("Hex colour").Node.Value);
        Assert.Empty(told);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadOnlyOrDisabledOne_DoesNotOpen(bool disabled)
    {
        var (session, picker, told) = Mount();
        using var _ = session;
        if (disabled) picker.Enabled(false);
        else picker.ReadOnly = true;
        session.PumpFrame();
        picker.Focus();
        foreach (var key in (KeyCode[])[KeyCode.Enter, KeyCode.Space, KeyCode.Down, KeyCode.F4]) session.Window.PressKey(key);
        session.Window.Click(picker);
        picker.OpenPopup();
        session.PumpFrames(2);
        Assert.False(picker.IsOpen);
        Assert.Equal(!disabled, picker.IsFocused);
        Assert.Equal("#0080FF", session.Window.FindByRole(AccessibilityRole.ComboBox)!.Node.Value);
        Assert.Empty(told);
    }

    [Fact]
    public void TheAlpha_IsKept_AndShownOnlyWhenAllowed()
    {
        var (session, picker, _) = Mount(Color.FromHex("#0080FF40"));
        using var _s = session;
        Assert.Equal("#0080FF", picker.Value.ToHex());
        float narrow = picker.Layout.Width;
        picker.AllowAlpha = true;
        session.PumpFrame();
        Assert.Equal("#0080FF40", picker.Value.ToHex());
        Assert.True(picker.Layout.Width > narrow);
        picker.OpenPopup();
        session.PumpFrames(2);
        Assert.Equal("#0080FF40", picker.Panel!.Value.ToHex());
        Assert.NotNull(session.Window.FindByText("Opacity"));
    }

    // ── What it shows and says ───────────────────────────────────────────

    /// <summary>The name is what the colour is for, and stays; with none it reads as the colour.</summary>
    [Fact]
    public void TheName_StaysThroughANewColour_AndTheColourIsTheValue()
    {
        var (session, picker, _) = Mount();
        using var _s = session;
        (string?, string?) Read() => session.Window.FindByRole(AccessibilityRole.ComboBox)!.Node is var node ? (node.Name, node.Value) : default;
        Assert.Equal(("Accent", "#0080FF"), Read());
        picker.Value = Color.Red;
        session.PumpFrame();
        Assert.Equal(("Accent", "#FF0000"), Read());
        picker.AccessibleName = null;
        session.PumpFrame();
        Assert.Equal(("#FF0000", "#FF0000"), Read());
    }

    /// <summary>What stands beside it would move while a colour is dragged.</summary>
    [Fact]
    public void ItIsAsWide_ForEveryColour()
    {
        var (session, picker, _) = Mount();
        using var _s = session;
        float width = picker.Layout.Width;
        foreach (string hex in (string[])["#111111", "#DDDDDD", "#00C0C0"])
        {
            picker.Value = Color.FromHex(hex);
            picker.MarkLayoutDirty();
            session.PumpFrame();
            Assert.Equal(width, picker.Layout.Width);
        }
    }

    [Fact]
    public void OnADPad_DownPassesIt_AndEnterOpensIt()
    {
        var (session, picker, _) = Mount(dpad: true);
        using var _s = session;
        Assert.True(picker.IsFocused);
        session.Window.PressKey(KeyCode.Down);
        Assert.False(picker.IsOpen);
        session.PumpFrame();
        Assert.Equal("Next", Focused(session));
        session.Window.PressKey(KeyCode.Up);
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        Assert.True(picker.IsOpen);
        Assert.Equal("Saturation", Focused(session));
    }
}
