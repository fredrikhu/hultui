using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// What a tab carries besides its label, and the ways it closes. A tab was a label, a badge and
/// a close button: it had no icon, no tooltip, no menu of its own and no name but its label, and
/// only the "×" or Delete closed it. Now it has each of these, a middle click closes a closable
/// tab, the "×" can be left off, the strip can end in a "+" and can hide while there is one tab.
/// </summary>
public class TabsHeaderTests
{
    private sealed class Art : IImageSource
    {
        public Size IntrinsicSize => new(14, 14);
        public bool IsLoaded => true;
        public string? AlternateText => null;
    }

    private static Element Strip(TabsElement tabs) =>
        LayoutProbe.Descendants<Element>(tabs).First(e => e.Role == AccessibilityRole.TabList);

    private static IReadOnlyList<Element> Headers(TabsElement tabs) => Strip(tabs).Children;

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode? node)
    {
        if (node is null) yield break;
        yield return node;
        foreach (var child in node.Children)
            foreach (var d in Walk(child))
                yield return d;
    }

    private static HeadlessSession Show(Element tabs, int width = 480)
    {
        var session = HeadlessSession.Create(width, 240);
        session.Application.SetRoot(Box.New().Children(tabs));
        session.PumpFrames(2);
        return session;
    }

    [Fact]
    public void ATabShowsItsIcon_Tooltip_ItalicAndBoldLabel()
    {
        var asked = new List<Color>();
        Func<Color, IImageSource?> icon = c => { asked.Add(c); return new Art(); };
        var tabs = Tabs.New()
            .Tab(new TabItem { Label = "Open", Content = () => TextElement.New("o"), Icon = icon, Tooltip = "/home/open", IsBold = true })
            .Tab(new TabItem { Label = "Other", Content = () => TextElement.New("x"), Icon = icon, IsItalic = true });
        using var session = Show(tabs);

        Assert.Contains(Theme.Light.Primary, asked);
        Assert.Contains(Theme.Light.Secondary, asked);
        var open = Headers(tabs)[0];
        var other = Headers(tabs)[1];
        Assert.IsType<ImageElement>(open.Children[0]);
        Assert.Equal("/home/open", open.TooltipText);
        Assert.Null(other.TooltipText);

        var openLabel = (TextElement)open.Children[1];
        var otherLabel = (TextElement)other.Children[1];
        Assert.Equal(FontWeight.Bold, openLabel.Inherited.FontWeight);
        Assert.Equal(FontWeight.SemiBold, otherLabel.Inherited.FontWeight);
        Assert.Equal(FontSlant.Italic, otherLabel.Inherited.FontSlant);
        Assert.Null(openLabel.Inherited.FontSlant);
    }

    [Fact]
    public void ARightClickOpensThatTabsMenu()
    {
        var tabs = Tabs.New()
            .Tab(new TabItem { Label = "A", Content = () => TextElement.New("a"), ContextMenu = () => [new ContextMenuItem { Label = "Zero" }] })
            .Tab(new TabItem { Label = "B", Content = () => TextElement.New("b"), ContextMenu = () => [new ContextMenuItem { Label = "One" }] });
        using var session = Show(tabs);

        session.Window.RightClick(Headers(tabs)[1]);
        session.PumpFrames(2);

        var items = Walk(session.Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.MenuItem).Select(n => n.Name).ToList();
        Assert.Equal(["One"], items);
    }

    [Fact]
    public void AMiddleClickClosesAClosableTab_AndNothingElse()
    {
        int closed = 0;
        var tabs = Tabs.New()
            .Tab("Plain", () => TextElement.New("p"))
            .Tab("Closable", () => TextElement.New("c"), onClose: () => closed++);
        using var session = Show(tabs);

        session.Window.Click(Headers(tabs)[1], MouseButton.Middle);
        Assert.Equal(1, closed);

        session.Window.Click(Headers(tabs)[0], MouseButton.Middle);
        Assert.Equal(1, closed);

        // Pressed, then released 20 units to the side: a drag, not a click.
        var box = Headers(tabs)[1].WindowBorderBox;
        float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
        session.Window.MouseDown(x, y, MouseButton.Middle);
        session.Window.MouseUp(x + 20, y, MouseButton.Middle);
        Assert.Equal(1, closed);
    }

    [Fact]
    public void WithoutCloseButtons_DeleteAndTheMiddleClickStillClose()
    {
        int closed = 0;
        var tabs = Tabs.New().ShowCloseButtons(false)
            .Tab("General", () => TextElement.New("g"))
            .Tab("Logs", () => TextElement.New("l"), onClose: () => closed++);
        using var session = Show(tabs);

        Assert.Null(session.Window.FindByText("Close Logs"));
        Assert.Single(Headers(tabs)[1].Children);

        Headers(tabs)[1].Focus();
        session.Window.PressKey(KeyCode.Delete);
        Assert.Equal(1, closed);

        session.Window.Click(Headers(tabs)[1], MouseButton.Middle);
        Assert.Equal(2, closed);
    }

    [Fact]
    public void TheNewTabButton_IsAButtonThatRuns()
    {
        int made = 0;
        var tabs = Tabs.New().OnNewTab(() => made++)
            .Tab("A", () => TextElement.New("a"))
            .Tab("B", () => TextElement.New("b"));
        using var session = Show(tabs);

        var add = session.Window.FindByRole(AccessibilityRole.Button, "New tab");
        Assert.NotNull(add);
        session.Window.Click(add.Element);
        Assert.Equal(1, made);

        add.Element.Focus();
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal(2, made);

        // The tab list still holds only the tabs.
        Assert.Equal(2, Headers(tabs).Count);
        Assert.All(Headers(tabs), h => Assert.Equal(AccessibilityRole.Tab, h.Role));
    }

    /// <summary>An automation id given to the element is the tab list's, so a test finds the
    /// strip by it; the element itself is no node of its own.</summary>
    [Fact]
    public void AnAutomationId_IsTheTabLists()
    {
        var tabs = Tabs.New().Tab("A", () => TextElement.New("a")).Tab("B", () => TextElement.New("b"));
        tabs.AutomationId = "tabs-left";
        using var session = Show(tabs);

        var strip = session.Window.FindByAutomationId("tabs-left");
        Assert.NotNull(strip);
        Assert.Equal(AccessibilityRole.TabList, strip.Role);
    }

    /// <summary>A side strip's tabs are as wide with the "+" beside them as without it.</summary>
    [Fact]
    public void ASideStripWithANewTabButton_KeepsItsTabsWidth()
    {
        float Width(bool add)
        {
            var tabs = Tabs.New().Placement(TabPlacement.Left)
                .Tab("General", () => TextElement.New("g"))
                .Tab("A much longer label", () => TextElement.New("l"));
            if (add) tabs.OnNewTab(() => { });
            using var session = Show(tabs);
            return Headers(tabs)[0].Layout.Width;
        }

        Assert.Equal(Width(add: false), Width(add: true), 0.5f);
    }

    [Fact]
    public void AnAccessibleName_ReplacesLabelAndBadge()
    {
        var tabs = Tabs.New()
            .Tab(new TabItem { Label = "etc", Badge = "3", AccessibleName = "etc, locked", Content = () => TextElement.New("e") })
            .Tab("Other", () => TextElement.New("o"));
        using var session = Show(tabs);

        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Tab, "etc, locked"));
    }

    /// <summary>The app holds two closable tabs, and the strip hides with one.</summary>
    private sealed class TwoClosable(bool focusablePanel) : Component
    {
        public readonly List<string> Names = ["one", "two"];

        public override Element Build()
        {
            var tabs = Tabs.New().HideStripWhenSingle().Selected(Names.Count - 1);
            foreach (var name in Names)
            {
                string n = name;
                tabs.Tab(n, () => focusablePanel ? TextInput.New(n) : TextElement.New(n),
                    onClose: () => { Names.Remove(n); MarkDirty(); });
            }
            return tabs;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeletingTheSecondLastTab_WhenTheStripHides_PutsTheKeyboardInThePanel(bool focusablePanel)
    {
        using var session = HeadlessSession.Create(480, 240);
        var app = new TwoClosable(focusablePanel);
        var root = app.Mount();
        session.Application.SetRoot(root);
        session.PumpFrames(2);
        var tabs = LayoutProbe.Descendants<TabsElement>(root).Single();

        Headers(tabs)[1].Focus();
        session.Window.PressKey(KeyCode.Delete);
        session.PumpFrames(2);

        Assert.Single(app.Names);
        Assert.Single(tabs.Children);
        if (focusablePanel)
        {
            var field = Assert.IsType<TextInputElement>(Focused(session));
            Assert.True(session.Window.Window.IsInTree(field));
        }
        else
        {
            Assert.Null(Focused(session));
        }
    }
}
