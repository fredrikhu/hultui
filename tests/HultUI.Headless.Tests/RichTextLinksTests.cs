using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The links in a rich text document, for who does not use a pointer (docs/plans/25, step 2.3): the
/// viewer's opened by a click alone, and a reader found none in either the viewer or the editor. They go
/// the way of a label's (<see cref="LinksInTextTests"/>), but the document is a stop itself, which the
/// arrow keys scroll, and scrolls to its links itself.
/// </summary>
public class RichTextLinksTests
{
    private static readonly RichMarks To = new(Link: "docs");

    private static RichBlock P(string text, params RichSpan[] spans) => RichBlock.Paragraph(text, spans);

    /// <summary>A link in a paragraph, whose second word is bold, and one in the next.</summary>
    private static RichDocument Two() => new([
        P("Read the user guide first", new RichSpan(9, 5, To), new RichSpan(14, 5, new RichMarks(InlineStyle.Bold, Link: "docs"))),
        P("Then ask", new RichSpan(5, 3, new RichMarks(Link: "ask"))),
    ]);

    private sealed class Rig : IDisposable
    {
        public required HeadlessSession Session;
        public required RichTextEditorElement Editor;
        public required Element Before, After;
        public readonly List<string> Opened = [];
        public HeadlessWindow Window => Session.Window;
        public Element? Focused => Session.Window.Window.FocusedElement;

        /// <summary>The link the keyboard is on by its words, "document" for the editor itself, or the button.</summary>
        public string At() =>
            ReferenceEquals(Focused, Before) ? "before" : ReferenceEquals(Focused, After) ? "after"
            : LinkNodes.Of(Editor) is { Current: >= 0 } links ? links.AccessibleContent[links.Current].Name! : "document";

        public string Tab(bool back = false)
        {
            Window.PressKey(KeyCode.Tab, back ? KeyModifiers.Shift : KeyModifiers.None);
            Session.PumpFrames(2);
            return At();
        }

        public AccessibilityNode Node() => Walk(Window.AccessibilityTree).Single(n => n.ElementId == Editor.Id);
        public AccessibilityNode[] Links() => [.. Node().Children];

        public Point PointAt(int offset, int block = 0)
        {
            var caret = Editor.CaretBounds(new RichPosition(block, offset));
            return new Point(caret.X, caret.Y + caret.Height / 2);
        }

        public void Dispose() => Session.Dispose();
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) => node.Children.SelectMany(Walk).Prepend(node);

    private static Rig Show(RichDocument document, bool readOnly = true, float height = 240, bool reader = false)
    {
        var session = HeadlessSession.Create(600, 400, options: new HeadlessOptions { RecordDrawCalls = true });
        if (reader) session.Window.InstallAccessibilityBridge();
        var editor = RichTextEditor.New(document).Width(400).Height(height);
        editor.ReadOnly = readOnly;
        var rig = new Rig { Session = session, Editor = editor, Before = Button.New("Before"), After = Button.New("After") };
        editor.LinkActivated = rig.Opened.Add;
        session.Window.SetRoot(Box.New().Width(600).Height(400).Children(rig.Before, editor, rig.After));
        Settle(rig);
        return rig;
    }

    private static void Settle(Rig rig)
    {
        for (int i = 0; i < 8; i++) rig.Session.PumpFrame(TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void InTheViewer_TabGoesToTheDocument_ThenFromLinkToLink_AndBackTheSameWay()
    {
        using var rig = Show(Two());
        rig.Before.Focus();
        Assert.Equal(["document", "user guide", "ask", "after"], new[] { rig.Tab(), rig.Tab(), rig.Tab(), rig.Tab() });
        Assert.Equal(["ask", "user guide", "document", "before"],
            new[] { rig.Tab(back: true), rig.Tab(back: true), rig.Tab(back: true), rig.Tab(back: true) });
        rig.Tab();
        rig.Window.PressKey(KeyCode.Enter);
        Assert.Empty(rig.Opened);
        rig.Tab();
        rig.Window.PressKey(KeyCode.Enter);
        Assert.Equal(["docs"], rig.Opened);
    }

    [Fact]
    public void Tab_AfterAPressInTheText_GoesOnFromThere_AndTheWayBackEnds()
    {
        using var rig = Show(Two());
        var between = rig.PointAt(2, block: 1);
        rig.Window.Click(between.X, between.Y);
        rig.Session.PumpFrame();
        Assert.Equal("document", rig.At());
        Assert.Equal("ask", rig.Tab());
        rig.Window.Click(between.X, between.Y);
        Assert.Equal(["user guide", "document", "before"],
            new[] { rig.Tab(back: true), rig.Tab(back: true), rig.Tab(back: true) });
    }

    [Fact]
    public void AClickOnALink_PutsTheKeyboardOnIt()
    {
        using var rig = Show(Two());
        var on = rig.PointAt(11);
        rig.Window.Click(on.X + 1, on.Y);
        rig.Session.PumpFrame();
        Assert.Equal(["docs"], rig.Opened);
        Assert.Equal("user guide", rig.At());
        Assert.Equal("ask", rig.Tab());
    }

    [Fact]
    public void InAnEditor_TabAndEnterAreTheTexts()
    {
        using var rig = Show(Two(), readOnly: false);
        rig.Before.Focus();
        Assert.Equal("document", rig.Tab());
        rig.Window.PressKey(KeyCode.Enter);
        rig.Session.PumpFrame();
        Assert.Equal(3, rig.Editor.Document.BlockCount);
        Assert.Equal("after", rig.Tab());
        Assert.Empty(rig.Opened);
    }

    [Theory, InlineData(true, KeyModifiers.None, true), InlineData(false, KeyModifiers.None, false), InlineData(false, KeyModifiers.Ctrl, true)]
    public void TheHand_ShowsWhereAClickFollowsTheLink(bool readOnly, KeyModifiers modifiers, bool hand)
    {
        using var rig = Show(Two(), readOnly);
        CursorType Over(int offset)
        {
            var at = rig.PointAt(offset);
            rig.Window.MoveMouse(at.X + 1, at.Y, modifiers);
            rig.Session.PumpFrame();
            return rig.Window.LastCursor;
        }
        Assert.Equal(hand ? CursorType.Pointer : CursorType.Text, Over(16));
        Assert.Equal(CursorType.Text, Over(2));
    }

    [Fact]
    public void Tab_ScrollsTheDocumentToTheLink_AndTheRingGoesRoundIt()
    {
        var blocks = Enumerable.Range(0, 60).Select(i => i is 1 or 50 ? P($"to {i}", new RichSpan(0, $"to {i}".Length, new RichMarks(Link: $"{i}"))) : P($"line {i}"));
        using var rig = Show(new RichDocument([.. blocks]), height: 120);
        rig.Before.Focus();
        rig.Tab();
        Assert.Equal("to 1", rig.Tab());
        Assert.Equal(0f, rig.Editor.ScrollOffsetY);
        Assert.Equal("to 50", rig.Tab());
        Assert.True(rig.Editor.ScrollOffsetY > 0);
        var box = LinkNodes.Of(rig.Editor)!.BoxOf(1)!.Value;
        var shown = rig.Editor.Layout.AbsoluteContentBox;
        Assert.InRange(box.Bottom, shown.Y + box.Height - 0.1f, shown.Bottom + 0.1f);
        var rings = new List<Rect>();
        LinkNodes.Of(rig.Editor)!.AddFocusBoxes(rings);
        Assert.Equal([box], rings);
        // Scrolled away it is not drawn, and has no ring: the field shows the focus itself.
        rig.Editor.ScrollOffsetY = 0;
        rig.Session.PumpFrame();
        rings.Clear();
        LinkNodes.Of(rig.Editor)!.AddFocusBoxes(rings);
        Assert.Empty(rings);
        Assert.Equal("to 1", rig.Tab(back: true));
    }

    /// <summary>What is drawn as a link is one: a cell's, a picture's by its words, not a code block's.</summary>
    [Fact]
    public void ACellsAndAPicturesLinks_AreLinks_AndCodeHasNone()
    {
        var cell = P("in a cell", new RichSpan(5, 4, new RichMarks(Link: "cell"))) with { Kind = BlockKind.TableCell };
        var picture = new RichBlock { Kind = BlockKind.Image, Image = new RichImage("a.png", "A map", Link: "map") };
        var code = P("https", new RichSpan(0, 5, new RichMarks(Link: "code"))) with { Kind = BlockKind.CodeBlock };
        using var rig = Show(new RichDocument([cell, picture, code]));
        Assert.Equal(["cell", "A map"], rig.Links().Select(l => l.Name));
        Assert.All(rig.Links(), l => Assert.True(l is { Role: AccessibilityRole.Link, IsFocusable: true, IsOffscreen: false }));
        rig.Before.Focus();
        rig.Tab();
        rig.Tab();
        Assert.Equal("A map", rig.Tab());
        rig.Window.PressKey(KeyCode.Enter);
        Assert.Equal(["map"], rig.Opened);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void AReader_OpensALink_AndReadsIt(bool readOnly)
    {
        using var rig = Show(Two(), readOnly, reader: true);
        var links = rig.Links();
        Assert.Equal(["user guide", "ask"], links.Select(l => l.Name));
        Assert.All(links, l => Assert.Equal((AccessibilityRole.Link, readOnly), (l.Role, l.IsFocusable)));
        Assert.True(links[0].BoundingRect.Contains(rig.PointAt(12)));
        var host = rig.Window.InstallActionRouter();
        host.InvokeElement(links[1].ElementId);
        rig.Session.PumpFrame();
        Assert.Equal(["ask"], rig.Opened);
        host.FocusElement(links[1].ElementId);
        rig.Session.PumpFrame();
        if (readOnly) Assert.Equal((rig.Editor, "ask", 1), (rig.Focused, rig.At(), rig.Node().CurrentItem));
        else Assert.NotSame(rig.Editor, rig.Focused);
    }

    /// <summary>The nodes follow the typing before them, a link made and taken out, and the scroll.</summary>
    [Fact]
    public void TheNodes_FollowTheDocument_AndItsScroll()
    {
        using var rig = Show(Two(), readOnly: false, height: 60, reader: true);
        rig.Editor.State.MoveTo(new RichPosition(0, 0), extend: false);
        rig.Editor.Focus();
        var was = rig.Links()[0].BoundingRect;
        rig.Window.TypeText("Now: ");
        Settle(rig);
        Assert.Equal("user guide", rig.Links()[0].Name);
        Assert.True(rig.Links()[0].BoundingRect.X > was.X + 10);

        rig.Editor.State.InsertText("\n\n\n\n");
        Settle(rig);
        rig.Editor.ScrollOffsetY = 0;
        Settle(rig);
        Assert.True(rig.Links()[1].IsOffscreen);
        var host = rig.Window.InstallActionRouter();
        host.ScrollElementIntoView(rig.Links()[1].ElementId);
        Settle(rig);
        Assert.False(rig.Links()[1].IsOffscreen);
        Assert.True(rig.Editor.ScrollOffsetY > 0);

        rig.Editor.State.SelectAll();
        rig.Editor.State.SetLink(null);
        Settle(rig);
        Assert.Empty(rig.Links());
        rig.Editor.State.SetLink("all");
        Settle(rig);
        Assert.NotEmpty(rig.Links());
    }

    /// <summary>An edit looks through the blocks it changed, and the links after them move along.</summary>
    [Fact]
    public void Links_KeepTheirBlock_AsBlocksComeAndGo()
    {
        using var rig = Show(new RichDocument([P("one"), .. Two().Blocks, P("last")]), readOnly: false);
        string[] Open()
        {
            rig.Opened.Clear();
            var links = LinkNodes.Of(rig.Editor)!;
            var names = links.AccessibleContent.Select(l => l.Name!).ToArray();
            for (int i = 0; i < names.Length; i++) links.Follow(i);
            return [.. names.Zip(rig.Opened, (n, t) => $"{n}:{t}")];
        }
        Assert.Equal(["user guide:docs", "ask:ask"], Open());
        rig.Editor.State.MoveTo(new RichPosition(0, 3), extend: false);
        rig.Editor.State.SplitBlock();
        Assert.Equal(["user guide:docs", "ask:ask"], Open());
        rig.Editor.State.Select(new RichPosition(0, 0), new RichPosition(3, 0));   // to before "Then ask"
        rig.Editor.State.DeleteSelection();
        Assert.Equal(["ask:ask"], Open());
        rig.Editor.State.Undo();
        Assert.Equal(["user guide:docs", "ask:ask"], Open());
    }

    /// <summary>After any edit the links are those a new search of the whole document finds, though an edit
    /// looks through its own blocks alone and leaves the others' where they are.</summary>
    [Fact]
    public void Links_AfterAnyEdit_AreThoseOfANewSearch()
    {
        using var rig = Show(new RichDocument([.. Enumerable.Range(0, 6).SelectMany(_ => Two().Blocks)]), readOnly: false);
        var state = rig.Editor.State;
        var random = new Random(23);
        RichPosition Any() { int block = random.Next(state.Document.Blocks.Length); return new(block, random.Next(state.Document[block].Text.Length + 1)); }
        static string[] LinksOf(RichTextEditorElement editor)
        {
            var opened = new List<string>();
            editor.LinkActivated = opened.Add;
            if (LinkNodes.Of(editor) is not { } links) return [];
            var names = links.AccessibleContent.Select(l => l.Name!).ToArray();
            for (int i = 0; i < names.Length; i++) links.Follow(i);
            return [.. names.Zip(opened, (name, target) => $"{name}:{target}")];
        }
        int most = 0;
        for (int step = 0; step < 300; step++)
        {
            state.MoveTo(Any(), extend: false);
            switch (random.Next(6))
            {
                case 0 or 1: state.InsertText("x"); break;
                case 2: state.SplitBlock(); break;
                case 3:
                    var (a, b) = (Any(), Any());
                    if (Math.Abs(a.Block - b.Block) > 2) break;
                    state.Select(a, b);
                    state.DeleteSelection();
                    break;
                default: state.Undo(); break;
            }
            var found = LinksOf(RichTextEditor.New(state.Document));
            Assert.Equal(found, LinksOf(rig.Editor));
            most = Math.Max(most, found.Length);
        }
        Assert.True(most >= 10);
    }

    private sealed class Page(RichDocument document) : Component
    {
        public bool Locked { get; set { field = value; MarkDirty(); } }
        public override Element Build() => Flex.Column().Children(RichTextEditor.New(document).Width(400).Height(200).ReadOnly(Locked));
    }

    [Fact]
    public void AnEditorThatARebuildMakesReadOnly_HasItsLinksAsStops_AndNotOnceItIsEditableAgain()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.InstallAccessibilityBridge();
        var page = new Page(Two());
        session.Window.SetRoot(page.Mount());
        session.PumpFrames(2);
        var editor = (RichTextEditorElement)session.Window.FindByRole(AccessibilityRole.TextInput)!.Element;
        bool[] Stops() => [.. Walk(session.Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.Link).Select(n => n.IsFocusable)];
        Assert.Equal([false, false], Stops());

        page.Locked = true;
        session.PumpFrames(2);
        Assert.Equal([true, true], Stops());
        editor.Focus();
        session.Window.PressKey(KeyCode.Tab);
        Assert.Equal(0, LinkNodes.Of(editor)!.Current);

        page.Locked = false;
        session.PumpFrames(2);
        Assert.Equal([false, false], Stops());
        Assert.Equal(-1, LinkNodes.Of(editor)!.Current);
    }

    [Fact]
    public void AnotherDocument_KeepsTheKeyboardOnTheLinkThatGoesToTheSamePlace()
    {
        using var rig = Show(Two());
        rig.Before.Focus();
        rig.Tab();
        rig.Tab();
        Assert.Equal("ask", rig.Tab());
        rig.Editor.Document = new RichDocument([P("New: ask", new RichSpan(5, 3, new RichMarks(Link: "ask"))), .. Two().Blocks[..1]]);
        rig.Session.PumpFrames(2);
        Assert.Equal("ask", rig.At());
        rig.Editor.Document = new RichDocument([P("None")]);
        rig.Session.PumpFrames(2);
        Assert.Equal("document", rig.At());
        Assert.Equal("after", rig.Tab());
    }
}
