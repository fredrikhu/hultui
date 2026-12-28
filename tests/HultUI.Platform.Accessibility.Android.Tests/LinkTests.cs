using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Rendering;
using Xunit;

namespace HultUI.Platform.Accessibility.Android.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>The links in a text (<see cref="TextElement.Links"/>) as TalkBack has them: stops of their
/// own after the text, that a double tap opens, a finger finds and the input focus is told on.</summary>
public class LinkTests
{
    private const string Words = "Read the terms and the privacy policy first";

    private static (TextElement Label, Harness H, AndroidNode[] Links) Page(bool wraps = false)
    {
        var label = Text.New(Words).Links([new TextLink(9, 5, "terms"), new TextLink(23, 14, "policy")], _ => { });
        var h = new Harness(Box.New().Width(400).Height(800).Children(label));
        if (wraps)   // "privacy policy" between its words, in whatever font the machine has
        {
            float Wide(string words) => TextMeasure.MeasureWidth(words, label.ResolvedInherited);
            label.Width((Wide("Read the terms and the privacy") + Wide("Read the terms and the privacy policy")) / 2);
            label.MarkLayoutDirty();
            h.Session.PumpFrames(2);
            h.Apply();
        }
        return (label, h, [.. h.Node(label).Children.Select(id => h.Bridge.Node(id)!)]);
    }

    [Fact]
    public void ALink_IsAStopWithItsWords_ThatADoubleTapOpens()
    {
        var (label, h, links) = Page();
        using var _ = h;
        Assert.Equal(Words, h.Node(label).Text);
        Assert.False(h.Node(label).Has(AndroidNodeFlags.Focusable));   // it would swallow its links
        Assert.Equal(["terms", "privacy policy"], links.Select(l => l.Text));
        Assert.All(links, l => Assert.Equal("Link", l.RoleDescription));
        Assert.All(links, l => Assert.True(l.Has(AndroidNodeFlags.Clickable | AndroidNodeFlags.Focusable | AndroidNodeFlags.VisibleToUser)));
        Assert.True(h.Bridge.Perform(links[1].Id, AndroidActions.Click));
        Assert.StartsWith("invoke ", Assert.Single(h.Host.Calls));
    }

    [Fact]
    public void AFinger_FindsALinkThatWraps_OnItsWords_AndTheTextBesideThem()
    {
        var (label, h, links) = Page(wraps: true);
        using var _ = h;
        var node = h.Tree.Children.SelectMany(Walk).Single(n => n.Name == "privacy policy");
        Assert.Equal(2, node.Parts!.Length);
        var first = node.Parts[0].Translate(node.BoundingRect.X, node.BoundingRect.Y);
        Assert.Equal(links[1].Id, h.Bridge.HitTest(first.X + 5, first.Y + 5));
        Assert.Equal(h.Id(label), h.Bridge.HitTest(first.X - 5, first.Y + 5));
    }

    [Fact]
    public void TheInputFocus_IsToldOnTheLink_AndEachStepIsAMove()
    {
        var (label, h, links) = Page();
        using var _ = h;
        void Step()
        {
            h.Session.Window.PressKey(KeyCode.Tab);
            h.Apply();
            h.Bridge.NotifyFocusChanged(h.Tree.Children.SelectMany(Walk).Single(n => n.ElementId == label.Id));
            h.Bridge.NotifyChangesApplied(h.Tree);
        }
        Step();
        Assert.Equal(links[0].Id, h.Bridge.InputFocusedId);
        Step();
        Assert.Equal(links[1].Id, h.Bridge.InputFocusedId);
        Assert.Equal(links.Select(l => l.Id), h.Sink.Events.Where(e => e.Type == AndroidEventType.ViewFocused).Select(e => e.Source));
    }

    /// <summary>The window tells the bridge of a move at once, before the frame that patches the tree: from
    /// the text first, TalkBack read all of it and then the link (heard, 2026-12-23).</summary>
    [Fact]
    public void Tab_TellsTheLinkItCameTo_AndNotTheTextBefore()
    {
        AccessibilityClients.Force = true;
        try
        {
            var label = Text.New(Words).Links([new TextLink(9, 5, "terms"), new TextLink(23, 14, "policy")], _ => { });
            var (before, after) = (Button.New("Before"), Button.New("After"));
            using var h = new Harness(Box.New().Width(400).Height(800).Children(before, label, after));
            h.Session.Window.InstallAccessibilityBridge(h.Bridge);
            before.Focus();
            h.Session.PumpFrames(2);
            int[] links = [.. h.Node(label).Children];
            int[] Told(KeyModifiers modifiers)
            {
                h.Sink.Clear();
                h.Session.Window.PressKey(KeyCode.Tab, modifiers);
                h.Session.PumpFrames(2);
                return [.. h.Sink.Events.Where(e => e.Type == AndroidEventType.ViewFocused).Select(e => e.Source)];
            }
            Assert.Equal([links[0]], Told(KeyModifiers.None));
            Assert.Equal([links[1]], Told(KeyModifiers.None));
            Assert.Equal([h.Id(after)], Told(KeyModifiers.None));
            Assert.Equal([links[1]], Told(KeyModifiers.Shift));
            Assert.Equal([links[0]], Told(KeyModifiers.Shift));
            Assert.Equal([h.Id(before)], Told(KeyModifiers.Shift));
            Assert.Equal([links[0]], Told(KeyModifiers.None));
        }
        finally { AccessibilityClients.Force = null; }
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) => node.Children.SelectMany(Walk).Prepend(node);
}
