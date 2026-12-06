using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Headless;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Seam A2: <see cref="Element.Announce"/> reaches the window's bridge once the frame's tree
/// holds the element, from the element's node; nothing is kept for a reader that is not there;
/// a toast says its message as it appears.
/// </summary>
public class AnnouncementTests
{
    [Fact]
    public void AnAnnouncement_ReachesTheBridge_FromTheElementsNode()
    {
        using var session = HeadlessSession.Create(400, 300);
        var status = Box.New().Width(100).Height(20).AccessibleName("Status");
        session.Window.SetRoot(Box.New().FlexGrow(1).Children(status));
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();

        status.Announce("Saved");
        session.Window.FindByText("Status")!.Element.Announce("Deleted", AnnouncementPoliteness.Assertive);
        Assert.Empty(bridge.Announcements); // at the frame, once the tree holds the element
        session.PumpFrame();

        Assert.Equal([("Saved", AnnouncementPoliteness.Polite), ("Deleted", AnnouncementPoliteness.Assertive)],
            bridge.Announcements.Select(a => (a.Text, a.Politeness)));
        Assert.All(bridge.Announcements, a => Assert.Equal("Status", a.Source!.Name));
    }

    /// <summary>An announcement builds no tree (plan 17 round 21 step 5): the frame it asks for tells it from
    /// the element's node in the applied tree, and walks nothing when the node is there. Each built and
    /// diffed the whole window's tree: a toast beside 500 labels 434 KB, 395 now; a tab moved 42 KB, 28.</summary>
    [Fact]
    public void AnAnnouncement_BuildsNoTree_AndIsToldFromTheAppliedNode()
    {
        using var session = HeadlessSession.Create(400, 300);
        var status = Box.New().Width(100).Height(20).AccessibleName("Status");
        session.Window.SetRoot(Box.New().FlexGrow(1).Children([status, .. Labels(100)]));
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        var window = session.Window.Window;
        int trees = window.AccessibilityTreesBuilt, refreshes = window.AccessibilityLayoutRefreshesInPlace;

        status.Announce("Saved");
        session.PumpFrame();

        Assert.Equal(trees, window.AccessibilityTreesBuilt);
        Assert.Equal(refreshes, window.AccessibilityLayoutRefreshesInPlace);
        var said = Assert.Single(bridge.Announcements);
        Assert.Equal("Saved", said.Text);
        Assert.Same(NodeOf(bridge.CurrentTree!, status), said.Source);
    }

    /// <summary>An element with no node in the applied tree yet, one that announces as it mounts, has the
    /// elements walked in place first, not a tree built, and is told from its new node; one that never has
    /// a node of its own (a plain box) is told from the window's root, as before, after a walk that finds
    /// nothing to change.</summary>
    [Fact]
    public void AnElementWithNoNodeYet_IsStillToldAfterAWalk_WithoutATree()
    {
        using var session = HeadlessSession.Create(400, 300);
        var host = Box.New().FlexGrow(1).Children(Labels(100));
        session.Window.SetRoot(host);
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        var window = session.Window.Window;
        int trees = window.AccessibilityTreesBuilt, walks = window.AccessibilityLayoutRefreshesInPlace;

        var status = Box.New().Width(100).Height(20).AccessibleName("Status");
        host.AddChild(status);
        status.Announce("Ready");
        session.PumpFrame();

        Assert.Equal(trees, window.AccessibilityTreesBuilt);
        Assert.Equal(1, window.AccessibilityLayoutRefreshesInPlace - walks);
        var ready = Assert.Single(bridge.Announcements);
        Assert.NotNull(ready.Source);
        Assert.Same(NodeOf(bridge.CurrentTree!, status), ready.Source);

        bridge.ClearAnnouncements();
        var plain = Box.New().Width(10).Height(10);
        host.AddChild(plain);
        session.PumpFrame();
        walks = window.AccessibilityLayoutRefreshesInPlace;
        plain.Announce("Done");
        session.PumpFrame();

        Assert.Equal(trees, window.AccessibilityTreesBuilt);
        Assert.Equal(1, window.AccessibilityLayoutRefreshesInPlace - walks);
        var done = Assert.Single(bridge.Announcements);
        Assert.Equal("Done", done.Text);
        Assert.Null(done.Source);
    }

    private static Element[] Labels(int count) =>
        [.. Enumerable.Range(0, count).Select(i => (Element)Core.Builders.Text.New($"label {i}"))];

    private static AccessibilityNode? NodeOf(AccessibilityNode node, Element element)
    {
        if (node.ElementId == element.Id) return node;
        foreach (var child in node.Children)
            if (NodeOf(child, element) is { } found) return found;
        return null;
    }

    [Fact]
    public void WithNobodyListening_NothingIsKept()
    {
        using var session = HeadlessSession.Create(400, 300);
        var status = Box.New().Width(100).Height(20).AccessibleName("Status");
        session.Window.SetRoot(Box.New().FlexGrow(1).Children(status));
        session.PumpFrame();

        status.Announce("Nobody hears this");
        session.PumpFrame();
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrames(2);
        Assert.Empty(bridge.Announcements);
    }

    [Fact]
    public void AnElementNotInAWindow_AnnouncesNothing()
    {
        // No window, no host: nothing to tell, and nothing thrown.
        Box.New().AccessibleName("Loose").Announce("Hello");
    }

    [Fact]
    public void AToast_SaysItsMessage_AnErrorAtOnce()
    {
        using var session = HeadlessSession.Create(400, 300);
        var host = Box.New().FlexGrow(1);
        session.Window.SetRoot(host);
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();

        host.AddChild(ToastElement.New("Copied"));
        session.PumpFrames(2);
        var copied = Assert.Single(bridge.Announcements);
        Assert.Equal(("Copied", AnnouncementPoliteness.Polite), (copied.Text, copied.Politeness));

        bridge.ClearAnnouncements();
        host.AddChild(ToastElement.New("Could not save", ToastSeverity.Error));
        session.PumpFrames(2);
        var error = Assert.Single(bridge.Announcements);
        Assert.Equal(("Could not save", AnnouncementPoliteness.Assertive), (error.Text, error.Politeness));
    }

    [Fact]
    public void AToastReplacedByARebuild_SaysTheNewMessage()
    {
        using var session = HeadlessSession.Create(400, 300);
        var message = new Core.Reactivity.Signal<string>("First");
        session.Window.SetRoot(new Toasty(message).Mount());
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrames(2);
        bridge.ClearAnnouncements();

        message.Value = "Second";
        session.PumpFrames(2);
        Assert.Equal("Second", Assert.Single(bridge.Announcements).Text);

        bridge.ClearAnnouncements();
        message.Value = "Second"; // no change, no word
        session.PumpFrames(2);
        Assert.Empty(bridge.Announcements);
    }

    private sealed class Toasty(Core.Reactivity.Signal<string> message) : Core.Components.Component
    {
        public override Element Build() => Box.New().FlexGrow(1).Children(ToastElement.New(message.Value));
    }
}
