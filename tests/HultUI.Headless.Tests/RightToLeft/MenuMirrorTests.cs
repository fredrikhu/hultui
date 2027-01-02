using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests.RightToLeft;

using Text = HultUI.Core.Builders.Text;

/// <summary>What opens over a page, from right to left: a menu goes on from the pointer towards the left, its
/// submenus open on the left of it, and the arrow keys follow the screen.</summary>
public class MenuMirrorTests
{
    private static readonly Color Ink = new(40, 60, 120);

    private static ContextMenuItem Item(string label, Action? act = null, params ContextMenuItem[] children) =>
        new() { Label = label, Action = act, Children = children.Length > 0 ? children : null };

    private static List<ContextMenuItem> Menu(List<string> said) =>
    [
        new() { Label = "Cut", Chord = new KeyChord(KeyCode.X, KeyModifiers.Ctrl), Action = () => said.Add("cut") },
        new() { Label = "Show hidden files", IsChecked = true },
        ContextMenuItem.Separator(),
        Item("Sort by", null, Item("Name", () => said.Add("name")), Item("Size", null, Item("Smallest first", () => said.Add("smallest")), Item("Largest first"))),
        new() { Label = "Delete", IsDanger = true, IsDisabled = true },
    ];

    private static Element Page(List<string> said) => Box.New().Width(400).Height(300).ContextMenu(() => Menu(said));

    [Fact]
    public void AContextMenu_ItsSubmenus_AndTheKeys()
    {
        List<string> said = [];
        MirrorCheck.Same(() => Page(said), hand =>
        {
            said.Clear();
            hand.RightClick(60, 40);
            hand.Look("open");
            hand.Press(KeyCode.Down);
            hand.Press(KeyCode.Down);
            hand.Press(KeyCode.Down);
            hand.Press(KeyCode.Right);
            hand.Look("a submenu, by the key that points at it");
            hand.Press(KeyCode.Down);
            hand.Press(KeyCode.Right);
            hand.Look("and its own");
            hand.Press(KeyCode.Left);
            hand.Look("closed again");
            hand.Press(KeyCode.Right);
            hand.Press(KeyCode.Enter);
            hand.Look("chosen", [.. said]);
        });
    }

    /// <summary>"Sign out" and its arrow: an icon that says it points along the line is drawn mirrored here as in
    /// an image.</summary>
    [Fact]
    public void AnIconThatPointsAlongTheLine_IsTurnedInAMenu()
    {
        var bitmap = new SKBitmap(32, 32);
        using (var canvas = new SKCanvas(bitmap)) canvas.DrawRect(2, 5, 9, 20, new SKPaint { Color = SKColors.Orange });
        var arrow = new SkiaImageSource(bitmap) { MirroredWhenRightToLeft = true };
        using var svg = SkiaSvgImageSource.FromText("""<svg viewBox="0 0 16 16"><rect x="1" y="3" width="4" height="10"/></svg>""");
        svg.MirroredWhenRightToLeft = true;
        var clock = new SkiaImageSource(bitmap);
        MirrorCheck.Same(
            () => Box.New().Width(400).Height(300).ContextMenu(() =>
            [
                new() { Label = "Sign out", Icon = _ => arrow }, new() { Label = "Back", Icon = color => svg.WithColor(color) },
                new() { Label = "History", Icon = _ => clock },
            ]),
            hand =>
            {
                hand.RightClick(60, 40);
                hand.Look("open");
            });
    }

    /// <summary>Near the edge its rows go on towards, a menu is moved in, and a submenu opens on its other
    /// side.</summary>
    [Fact]
    public void NearTheEdge_ASubmenuOpensOnTheOtherSide()
    {
        List<string> said = [];
        MirrorCheck.Same(() => Page(said), hand =>
        {
            hand.RightClick(330, 200);
            hand.Look("open");
            foreach (var key in (KeyCode[])[KeyCode.Down, KeyCode.Down, KeyCode.Down, KeyCode.Right]) hand.Press(key);
            hand.Look("its submenu");
        });
    }

    [Fact]
    public void AMenuFromTheKeyboard_GoesUnderWhatItIsOf()
    {
        List<string> said = [];
        Element? button = null;
        MirrorCheck.Same(
            () => Flex.Column().Padding(30).AlignItems(AlignItems.FlexStart).Children(
                button = Button.New("Share").ContextMenu(() => Menu(said))),
            hand =>
            {
                hand.Window.Window.OpenContextMenu(button!);
                hand.Look("open");
                hand.Window.SetClientSize(400, 100);
                hand.Look("in a lower window");
            },
            // A whole width: both edges of the menu are then on a pixel, whichever one it is placed by.
            setUp: s => s.Application.Theme = new Theme { ContextMenu = new ContextMenuTheme { MinWidth = 240 } });
    }

    [Fact]
    public void AMenuBar_AndItsMenus()
    {
        List<string> said = [];
        MenuBar? bar = null;
        MirrorCheck.Same(
            () =>
            {
                bar = new MenuBar([new("&File", () => Menu(said)), new("&Edit", () => [Item("Undo"), Item("Redo")]), new("&View", () => [Item("Zoom in")])]);
                return Flex.Column().Children(bar.Mount());
            },
            hand =>
            {
                hand.Click(20, 10);
                hand.Look("open");
                hand.Press(KeyCode.Right);
                hand.Look("the next menu", bar!.OpenIndex);
                hand.Press(KeyCode.Left);
                hand.Press(KeyCode.Left);
                hand.Look("round to the last", bar.OpenIndex);
                hand.Press(KeyCode.Escape);
                hand.Press(KeyCode.Left);
                hand.Look("the keyboard on the title before", bar.HighlightIndex);
            });
    }

    [Theory]
    [InlineData(PopoverPlacement.Below, PopoverAlignment.Start, 40)] [InlineData(PopoverPlacement.Below, PopoverAlignment.End, 200)]
    [InlineData(PopoverPlacement.Right, PopoverAlignment.Center, 40)] [InlineData(PopoverPlacement.Left, PopoverAlignment.Start, 40)]
    [InlineData(PopoverPlacement.Above, PopoverAlignment.Start, 300)]
    public void APopover_AtEachSide(PopoverPlacement side, PopoverAlignment alignment, int x)
    {
        Element? anchor = null;
        Popover? popover = null;
        MirrorCheck.Same(
            () =>
            {
                popover = new Popover(() => Flex.Column(gap: 6).Width(120).Children(
                    Text.New("Only mine"), Box.New().Size(30, 12).Background(Ink))) { Placement = side, Alignment = alignment };
                anchor = Box.New().Size(40, 20).Background(Ink);
                anchor.Position.Type = PositionType.Absolute;
                anchor.Position.Left = Dimension.Px(x);
                anchor.Position.Top = Dimension.Px(140);
                return Box.New().Width(400).Height(300).Children(anchor);
            },
            hand =>
            {
                popover!.Open(anchor!);
                hand.Look("open", popover.ActualPlacement);
            });
    }

    [Theory]
    [InlineData(30)] [InlineData(340)]
    public void ATooltip_LinesUpWithWhatItIsOf(int x) => MirrorCheck.Same(
        () =>
        {
            var owner = Box.New().Size(40, 20).Background(Ink).Tooltip("Shown beside every file that changed");
            owner.Position.Type = PositionType.Absolute;
            owner.Position.Left = Dimension.Px(x);
            owner.Position.Top = Dimension.Px(50);
            return Box.New().Width(400).Height(300).Children(owner);
        },
        hand =>
        {
            hand.Move(x + 10, 60);
            hand.Session.PumpFrame(TimeSpan.FromSeconds(1));   // the delay
            hand.Look("open");
            Assert.NotEmpty(hand.Window.OverlayContents);
        });
}
