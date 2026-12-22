using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Elements;

public class TabsTests
{
    private static TabsElement TwoTabs()
    {
        var tabs = Tabs.New()
            .Tab("A", () => Text.New("panelA"))
            .Tab("B", () => Text.New("panelB"));
        tabs.ApplyTheme(Theme.Light); // builds the subtree, as style resolution would
        return tabs;
    }

    private static string ContentText(TabsElement tabs)
    {
        // Top placement: children are [strip, contentHost]; the panel is the host's child.
        var host = tabs.Children[^1];
        return ((TextElement)host.Children[0]).Content;
    }

    [Fact]
    public void Build_ProducesStripAndContent_ShowingFirstTab()
    {
        var tabs = TwoTabs();
        Assert.Equal(2, tabs.Children.Count);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal("panelA", ContentText(tabs));
    }

    [Fact]
    public void SetSelected_SwapsContent()
    {
        var tabs = TwoTabs();
        tabs.SetSelected(1);
        Assert.Equal(1, tabs.SelectedIndex);
        Assert.Equal("panelB", ContentText(tabs));
    }

    [Fact]
    public void SetSelected_InvokesCallback()
    {
        int? changed = null;
        var tabs = Tabs.New()
            .Tab("A", () => Text.New("a"))
            .Tab("B", () => Text.New("b"))
            .OnTabChanged(i => changed = i);
        tabs.ApplyTheme(Theme.Light);

        tabs.SetSelected(1);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void PatchFrom_Uncontrolled_KeepsLiveSelection()
    {
        var live = TwoTabs();
        live.SetSelected(1);

        // A rebuild with no explicit index must not reset the user's selection.
        var incoming = Tabs.New().Tab("A", () => Text.New("panelA")).Tab("B", () => Text.New("panelB"));
        Assert.True(TreeDiffer.TryPatch(live, incoming));

        Assert.Equal(1, live.SelectedIndex);
        Assert.Equal("panelB", ContentText(live));
    }

    [Fact]
    public void PatchFrom_Controlled_AdoptsIncomingSelection()
    {
        var live = TwoTabs(); // index 0

        var incoming = Tabs.New()
            .Tab("A", () => Text.New("panelA"))
            .Tab("B", () => Text.New("panelB"))
            .Selected(1); // explicitly controlled
        Assert.True(TreeDiffer.TryPatch(live, incoming));

        Assert.Equal(1, live.SelectedIndex);
        Assert.Equal("panelB", ContentText(live));
    }

    /// <summary>A kept panel goes with its tab through a rename while it is hidden, and is the
    /// one shown when the tab opens again: not built a second time.</summary>
    [Fact]
    public void AKeptPanel_FollowsItsTabThroughARename()
    {
        int built = 0;
        TabsElement Build(string label) => Tabs.New()
            .Tab(label, () => { built++; return Text.New("a"); }, keepAlive: true)
            .Tab("B", () => Text.New("b"));

        var live = Build("A");
        live.ApplyTheme(Theme.Light);
        var kept = live.Children[^1].Children[0];
        live.SetSelected(1);

        Assert.True(TreeDiffer.TryPatch(live, Build("A •")));
        live.SetSelected(0);

        Assert.Same(kept, live.Children[^1].Children[0]);
        Assert.Equal(1, built);
    }

    /// <summary>A theme swap restyles the tabs it has; it does not build new ones.</summary>
    [Fact]
    public void ATheme_RestylesTheTabsInPlace()
    {
        var tabs = TwoTabs();
        var strip = tabs.Children[0];
        var headers = strip.Children.ToArray();
        var open = (BoxElement)headers[0];
        var label = (TextElement)open.Children[0];
        Assert.Equal(Theme.Light.LinkColor, label.Inherited.TextColor);

        tabs.ApplyTheme(Theme.Dark);

        Assert.Same(strip, tabs.Children[0]);
        Assert.Equal(headers, strip.Children);
        Assert.Same(label, open.Children[0]);
        Assert.Equal(Theme.Dark.LinkColor, label.Inherited.TextColor);
        Assert.Equal(Theme.Dark.LinkColor, open.BorderColor);
    }

    /// <summary>A strip that asks for none of the new options has the tree it always had.</summary>
    [Fact]
    public void WithNoNewOption_TheTreeIsAsBefore()
    {
        var tabs = Tabs.New()
            .Tab("A", () => Text.New("a"))
            .Tab("B", () => Text.New("b"))
            .Tab("C", () => Text.New("c"));
        tabs.ApplyTheme(Theme.Light);

        Assert.Equal(2, tabs.Children.Count);
        Assert.Equal(AccessibilityRole.TabList, tabs.Children[0].Role);
        Assert.Equal(AccessibilityRole.TabPanel, tabs.Children[1].Role);
        Assert.Equal(3, tabs.Children[0].Children.Count);
        Assert.All(tabs.Children[0].Children, h => Assert.Equal(AccessibilityRole.Tab, h.Role));
    }

    /// <summary>A keyed tab is itself through a rename in the same build in which another tab
    /// closes. Known by label, the new label is not taken for a rename when the count changed,
    /// and the kept panel would be lost.</summary>
    [Fact]
    public void AKeyedTab_KeepsItsPanelThroughARenameWhileAnotherCloses()
    {
        TabItem Keyed(string key, string label) =>
            new() { Key = key, Label = label, Content = () => Text.New(key), KeepAlive = true };

        var live = Tabs.New().Tab(Keyed("a", "a")).Tab(Keyed("b", "b")).Tab(Keyed("c", "c"));
        live.ApplyTheme(Theme.Light);
        var panel = live.Children[^1].Children[0];

        Assert.True(TreeDiffer.TryPatch(live, Tabs.New().Tab(Keyed("a", "a2")).Tab(Keyed("c", "c"))));

        Assert.Equal(0, live.SelectedIndex);
        Assert.Same(panel, live.Children[^1].Children[0]);
    }

    /// <summary>When a keyed tab closes and another opens in its place in one build, the new
    /// one is not the old one renamed: it gets no panel of the old one's.</summary>
    [Fact]
    public void AKey_IsNeverAnotherKeyRenamed()
    {
        TabItem Keyed(string key) =>
            new() { Key = key, Label = key, Content = () => Text.New(key), KeepAlive = true };

        var live = Tabs.New().Tab(Keyed("k1")).Tab(Keyed("k2"));
        live.ApplyTheme(Theme.Light);
        var k1Panel = live.Children[^1].Children[0];

        Assert.True(TreeDiffer.TryPatch(live, Tabs.New().Tab(Keyed("k3")).Tab(Keyed("k2"))));

        var shown = live.Children[^1].Children[0];
        Assert.NotSame(k1Panel, shown);
        Assert.Equal("k3", ((TextElement)shown).Content);
    }

    [Fact]
    public void TwoTabsWithOneKey_AreRefused()
    {
        var tabs = Tabs.New().Tab(new TabItem { Key = "x", Label = "one", Content = () => Text.New("1") });

        Assert.Throws<ArgumentException>(() =>
            tabs.Tab(new TabItem { Key = "x", Label = "two", Content = () => Text.New("2") }));
    }

    /// <summary>One tab: no strip, only the panel. A second tab brings the strip back, and the
    /// panel host and the open panel are the ones that were there.</summary>
    [Fact]
    public void HideStripWhenSingle_LeavesThePanel_AndBringsTheStripBack()
    {
        var live = Tabs.New().HideStripWhenSingle().Tab("A", () => Text.New("a"));
        live.ApplyTheme(Theme.Light);
        var host = Assert.Single(live.Children);
        Assert.Equal(AccessibilityRole.TabPanel, host.Role);
        var panel = host.Children[0];

        Assert.True(TreeDiffer.TryPatch(live,
            Tabs.New().HideStripWhenSingle().Tab("A", () => Text.New("a")).Tab("B", () => Text.New("b"))));

        Assert.Equal(2, live.Children.Count);
        Assert.Equal(AccessibilityRole.TabList, live.Children[0].Role);
        Assert.Same(host, live.Children[1]);
        Assert.Same(panel, host.Children[0]);
    }
}
