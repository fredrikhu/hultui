using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Core.Tests.Accessibility;

/// <summary>
/// A heading's level (plan 25, step 1.5a): what <see cref="ElementExtensions.Heading{T}"/> makes of an
/// element's node, what a change of it is told as, and the object that holds it, which an element that
/// sets nothing of it does not have.
/// </summary>
public class HeadingLevelTests
{
    private static AccessibilityNode NodeOf(Element element)
    {
        var root = Box.New().AccessibleRole(AccessibilityRole.Application).Children(element);
        return Assert.Single(AccessibilityTreeBuilder.Build(root).Children);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(9)]
    public void ATextGivenALevel_IsAHeadingOfIt(int level)
    {
        var title = TextB.New("Reports").Heading(level);
        var node = NodeOf(title);
        Assert.Equal((AccessibilityRole.Heading, "Reports", level), (node.Role, node.Name, node.HeadingLevel));
        Assert.Equal(AccessibilityRole.None, title.Role);   // worked out from the level, so it goes with it
        title.HeadingLevel = 0;
        node = NodeOf(title);
        Assert.Equal((AccessibilityRole.Label, 0), (node.Role, node.HeadingLevel));
    }

    [Fact]
    public void AHeadingThatSaysNoLevel_IsLevel2_AsABrowserTellsOne()
    {
        Assert.Equal(2, NodeOf(TextB.New("Reports").AccessibleRole(AccessibilityRole.Heading)).HeadingLevel);
        Assert.Equal(0, NodeOf(TextB.New("Reports")).HeadingLevel);
    }

    [Fact]
    public void ARoleTheAppGave_StaysWithALevel()
    {
        var node = NodeOf(Button.New("Reports").AccessibleRole(AccessibilityRole.Button).Heading(3));
        Assert.Equal((AccessibilityRole.Button, 3), (node.Role, node.HeadingLevel));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10)]
    public void ALevelNoPlatformHas_IsRefused(int level)
    {
        var title = TextB.New("Reports").Heading(3);
        Assert.Throws<ArgumentOutOfRangeException>(() => title.Heading(level));
        Assert.Equal(3, title.HeadingLevel);
    }

    /// <summary>A heading made of an icon and a text says the text once, as a button does.</summary>
    [Fact]
    public void ABoxGivenALevel_IsNamedByItsTexts_AndHoldsThem()
    {
        var node = NodeOf(Box.New().Heading(2).Children(TextB.New("Sales"), TextB.New("2026")));
        Assert.Equal((AccessibilityRole.Heading, "Sales 2026", 2), (node.Role, node.Name, node.HeadingLevel));
        Assert.Empty(node.Children);

        // A control inside it stays one.
        node = NodeOf(Box.New().Heading(2).Children(TextB.New("Sales"), Button.New("See all")));
        Assert.Contains(node.Children, c => c.Role == AccessibilityRole.Button);
    }

    // ── The object that holds it ──

    [Fact]
    public void AnElementThatSetsNothingOfIt_HasNoSemanticsObject_AndANodeHoldsTheElements()
    {
        var plain = TextB.New("Reports").AccessibleName("Name").AccessibleRole(AccessibilityRole.Label).AutomationId("id");
        Assert.Null(plain.Semantics);
        plain.AccessibleDescription = null;
        plain.HeadingLevel = 0;
        Assert.Null(plain.Semantics);
        Assert.Null(NodeOf(plain).Semantics);

        var title = TextB.New("Reports").Heading(1).AccessibleDescription("This month");
        Assert.Equal((1, "This month"), (title.HeadingLevel, title.AccessibleDescription));
        var node = NodeOf(title);
        Assert.Same(title.Semantics, node.Semantics);

        // A change makes another: a tree a reader has keeps what it was built with.
        title.HeadingLevel = 2;
        Assert.Equal((1, "This month"), (node.HeadingLevel, node.Description));
        Assert.Equal((2, "This month"), (title.HeadingLevel, title.AccessibleDescription));
    }

    private sealed class Observer : IElementPropertyObserver
    {
        public readonly List<string> Told = [];
        public void OnElementPropertyChanged(Element element, string propertyName) => Told.Add(propertyName);
    }

    [Fact]
    public void ARebuiltElement_GivesItsLevelAndDescription_AndTellsWhatChanged()
    {
        var observer = new Observer();
        var live = TextB.New("Reports").Heading(1).AccessibleDescription("A");
        live.AccessibilityObserver = observer;

        live.PatchFrom(TextB.New("Reports").Heading(1).AccessibleDescription("A"));
        Assert.Empty(observer.Told);

        live.PatchFrom(TextB.New("Reports").Heading(2).AccessibleDescription("A"));
        Assert.Equal([AccessibilityProperties.HeadingLevel], observer.Told);
        Assert.Equal((2, "A"), (live.HeadingLevel, live.AccessibleDescription));

        observer.Told.Clear();
        live.PatchFrom(TextB.New("Reports").Heading(2));
        Assert.Equal([AccessibilityProperties.Description], observer.Told);

        observer.Told.Clear();
        live.PatchFrom(TextB.New("Reports"));
        Assert.Equal([AccessibilityProperties.HeadingLevel], observer.Told);
        Assert.Null(live.Semantics);
    }

    // ── What a change is told as ──

    private static List<string> Told(Element root, AccessibilityNode before) =>
        AccessibilityTreeDiffer.Diff(before, AccessibilityTreeBuilder.Build(root)).PropertyChanged.Select(c => c.PropertyName).ToList();

    [Fact]
    public void ADiff_TellsALevel_AndTheRoleWhereThatCameWithIt()
    {
        var title = TextB.New("Reports").Heading(1);
        var root = Box.New().AccessibleRole(AccessibilityRole.Application).Children(title);
        var before = AccessibilityTreeBuilder.Build(root);
        Assert.Empty(Told(root, before));

        title.HeadingLevel = 2;
        Assert.Equal([AccessibilityProperties.HeadingLevel], Told(root, before));

        title.HeadingLevel = 0;
        Assert.Equal([AccessibilityProperties.Role, AccessibilityProperties.HeadingLevel], Told(root, before));

        // The level a heading has from its role alone comes and goes with the role.
        before = AccessibilityTreeBuilder.Build(root);
        title.Role = AccessibilityRole.Heading;
        Assert.Equal([AccessibilityProperties.Role, AccessibilityProperties.HeadingLevel], Told(root, before));
    }

    [Fact]
    public void DescribedContent_GivesItsHeadingsLevels()
    {
        var web = new AccessibleContentTests.Described
        {
            AccessibleName = "Web view",
            Content =
            [
                new(1, AccessibilityRole.Heading, "Settings", new Rect(0, 0, 10, 10)) { HeadingLevel = 3 },
                new(2, AccessibilityRole.Heading, "Unknown", new Rect(0, 0, 10, 10)),
                new(3, AccessibilityRole.Label, "Text", new Rect(0, 0, 10, 10)),
            ],
        };
        Assert.Equal([3, 2, 0], NodeOf(web).Children.Select(c => c.HeadingLevel));
    }

    /// <summary>The refresh that writes a layout's moves into the applied tree sees a level that changed,
    /// an element's and that of described content: it makes the node anew and tells the level.</summary>
    [Fact]
    public void ARefreshInPlace_SeesALevelThatChanged()
    {
        var title = TextB.New("Reports").Heading(1);
        var web = new AccessibleContentTests.Described
        {
            AccessibleName = "Web view",
            Content = [new(1, AccessibilityRole.Heading, "Settings", new Rect(0, 0, 10, 10)) { HeadingLevel = 3 }],
        };
        var root = Box.New().AccessibleRole(AccessibilityRole.Application).Children(title, web);
        var tree = AccessibilityTreeBuilder.Build(root);
        List<string> Refreshed()
        {
            var refresh = new AccessibilityTreeBuilder.LayoutRefresh();
            Assert.True(AccessibilityTreeBuilder.TryRefreshInPlace(tree, root, [], null, refresh), refresh.Mismatch);
            var told = refresh.Changes.Select(c => $"{c.Node.Name} {c.PropertyName}").ToList();
            refresh.Apply();
            return told;
        }
        Assert.Empty(Refreshed());

        web.Content = [web.Content[0] with { HeadingLevel = 1 }];
        Assert.Equal(["Settings HeadingLevel"], Refreshed());
        Assert.Equal(1, Assert.Single(tree.Children[1].Children).HeadingLevel);

        title.HeadingLevel = 2;
        Assert.Equal(["Reports HeadingLevel"], Refreshed());
        Assert.Equal(2, tree.Children[0].HeadingLevel);
    }

    // ── Rich text ──

    private static (string Text, int Level) Part(RichDocument doc, RichTextHeadings headings, int offset)
    {
        var (start, end, level) = headings.PartAt(offset);
        return (doc.ToPlainText()[start..end], level);
    }

    [Fact]
    public void ARichText_IsHeadings_AndTheTextBetweenThem()
    {
        var doc = new RichDocument(
        [
            RichBlock.Paragraph("Before"),
            RichBlock.Heading(1, "Meeting"),
            RichBlock.Paragraph("One"),
            RichBlock.Of(BlockKind.BulletItem, "Two"),
            RichBlock.Heading(2, "Decisions"),
            RichBlock.Heading(2, "To do"),
            RichBlock.Paragraph(""),
            RichBlock.Heading(3, ""),
        ]);
        var headings = new RichTextHeadings(doc, doc.ToPlainText());
        var found = new List<(string, int)>();
        for (int at = 0; ; at = headings.PartAt(at).End)
        {
            found.Add(Part(doc, headings, at));
            if (at == doc.Length) break;
        }
        // Each heading is one of its own, two in a row too, with the line break that ends it.
        Assert.Equal(
            [("Before\n", 0), ("Meeting\n", 1), ("One\nTwo\n", 0), ("Decisions\n", 2), ("To do\n", 2), ("\n", 0), ("", 3)], found);
        // Every offset is of the part that covers it.
        for (int at = 0; at <= doc.Length; at++)
        {
            var (start, end, _) = headings.PartAt(at);
            Assert.True(start <= at && (at < end || end == doc.Length), $"{at}: [{start}, {end})");
        }
    }

    /// <summary>Found in the text the editor gives a reader, where a picture has words the document has
    /// not.</summary>
    [Fact]
    public void APicturesWords_CountInTheParts()
    {
        var doc = new RichDocument([RichBlock.Picture(new RichImage("a.png", "A cat")), RichBlock.Heading(2, "After"),
            RichBlock.Picture(new RichImage("b.png", "A dog"))]);
        var text = NodeOf(RichTextEditorElement.New(doc)).CurrentText!;
        Assert.Equal("A cat\nAfter\nA dog", text.Text);
        Assert.Equal((0, 6, 0), text.Headings!.PartAt(3));
        Assert.Equal((6, 12, 2), text.Headings.PartAt(6));
        Assert.Equal((12, 17, 0), text.Headings.PartAt(17));
        Assert.Same(text.Headings, text.Headings);
    }
}
