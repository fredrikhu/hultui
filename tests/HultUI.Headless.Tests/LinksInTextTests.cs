using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// Links in a label (<see cref="TextElement.Links"/>), for who does not use a pointer. They opened by a
/// click alone: Tab went past them, a reader read one label with nothing in it to open, no hand showed
/// over them and nothing told them from the text around them (docs/plans/25, step 2.3).
/// </summary>
public class LinksInTextTests
{
    private const string Terms = "Read the terms and the privacy policy first";
    private static readonly TextLink ToTerms = Range(Terms, "terms", "terms");
    private static readonly TextLink ToPolicy = Range(Terms, "privacy policy", "policy");

    private static readonly Color Outer = Color.FromHex("#AA1122");

    private static TextLink Range(string text, string words, string target) =>
        new(text.IndexOf(words, StringComparison.Ordinal), words.Length, target);

    private static TextElement Label(List<string> opened, bool selectable = false) =>
        TextB.New(Terms).Selectable(selectable).Links([ToTerms, ToPolicy], opened.Add);

    /// <summary>Makes the label as wide as breaks "privacy policy" between its words, in whatever font the machine has.</summary>
    private static void WrapPolicy(TextElement label)
    {
        float Wide(string words) => TextMeasure.MeasureWidth(words, label.ResolvedInherited);
        label.Width((Wide("Read the terms and the privacy") + Wide("Read the terms and the privacy policy")) / 2);
        label.MarkLayoutDirty();
    }

    private static HeadlessSession Show(Element root, int width = 600, int height = 400, bool record = false)
    {
        var session = HeadlessSession.Create(width, height, options: new HeadlessOptions { RecordDrawCalls = record });
        session.Application.Theme = Theme.Light.With(new FocusVisualTheme
        {
            OuterColor = Outer, InnerColor = Color.FromHex("#22AA11"), OuterThickness = 2f, InnerThickness = 1f, Margin = 1f,
        });
        session.Window.SetRoot(root);
        session.PumpFrames(2);
        return session;
    }

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static void Tab(HeadlessSession session, bool back = false)
    {
        session.Window.PressKey(KeyCode.Tab, back ? KeyModifiers.Shift : KeyModifiers.None);
        session.PumpFrames(2);
    }

    /// <summary>The link the keyboard is on, by its words; null for none.</summary>
    private static string? On(TextElement label) =>
        LinkNodes.Of(label) is { Current: >= 0 } links ? links.AccessibleContent[links.Current].Name : null;

    /// <summary>The middle of the words of <paramref name="link"/> as drawn, in the window.</summary>
    private static Point Middle(TextElement label, TextLink link)
    {
        var boxes = new List<Rect>();
        label.DrawnParagraph!.SelectionBoxes(link.Start, link.End, boxes);
        var content = label.WindowContentBox;
        return new Point(content.X + boxes[0].X + boxes[0].Width / 2, content.Y + boxes[0].Y + boxes[0].Height / 2);
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) =>
        node.Children.SelectMany(Walk).Prepend(node);

    private static AccessibilityNode NodeOf(HeadlessSession session, Element element) =>
        Walk(session.Window.AccessibilityTree).Single(n => n.ElementId == element.Id);

    // ── The keyboard ──

    [Theory, InlineData(false), InlineData(true)]
    public void Tab_StopsAtEachLink_AndGoesOnAtTheEnds(bool selectable)
    {
        var opened = new List<string>();
        var (before, label, after) = (Button.New("Before"), Label(opened, selectable), Button.New("After"));
        using var session = Show(Flex.Column(gap: 8).Children(before, label, after));
        before.Focus();

        var met = new List<string?>();
        for (int i = 0; i < 3; i++) { Tab(session); met.Add(ReferenceEquals(Focused(session), label) ? On(label) : (Focused(session) as ButtonElement)?.AutomationId ?? "button"); }
        Assert.Equal(["terms", "privacy policy", "button"], met);
        Assert.Same(after, Focused(session));

        met.Clear();
        for (int i = 0; i < 2; i++) { Tab(session, back: true); met.Add(On(label)); }
        Assert.Equal(["privacy policy", "terms"], met);
        Tab(session, back: true);
        Assert.Same(before, Focused(session));
        Assert.Empty(opened);
    }

    [Fact]
    public void Tab_ComesRoundToTheFirstLink_WhenTheLabelIsTheOnlyStop()
    {
        var label = Label([]);
        using var session = Show(Flex.Column().Children(label));
        var met = new List<string?>();
        for (int i = 0; i < 3; i++) { Tab(session); met.Add(On(label)); }
        Assert.Equal(["terms", "privacy policy", "terms"], met);
        Tab(session, back: true);
        Assert.Equal("privacy policy", On(label));
    }

    /// <summary>A host that takes the focus on at the end of the tree is told so only past the last link.</summary>
    [Fact]
    public void MoveFocus_WithoutWrap_LeavesPastTheLastLink()
    {
        var label = Label([]);
        using var session = Show(Flex.Column().Children(label));
        var window = session.Window.Window;
        Assert.True(window.MoveFocus(forward: true, wrap: false));
        Assert.True(window.MoveFocus(forward: true, wrap: false));
        Assert.Equal("privacy policy", On(label));
        Assert.False(window.MoveFocus(forward: true, wrap: false));
        Assert.True(window.MoveFocus(forward: false, wrap: false));
        Assert.False(window.MoveFocus(forward: false, wrap: false));
    }

    [Theory, InlineData(KeyCode.Enter), InlineData(KeyCode.NumpadEnter)]
    public void Enter_OpensTheLinkTheKeyboardIsOn_AndIsUsed(KeyCode enter)
    {
        var opened = new List<string>();
        bool? handled = null;
        var root = Flex.Column().Children(Label(opened));
        root.On<KeyDownEvent>(e => { if (e.Key == enter) handled = e.Handled; });
        using var session = Show(root);
        session.Window.PressKey(enter);
        Assert.Empty(opened);
        Assert.False(handled);
        Tab(session);
        Tab(session);
        session.Window.PressKey(enter);
        Assert.Equal(["policy"], opened);
        Assert.True(handled);
        // Held down, it opens one page and not twenty.
        session.Window.KeyDown(enter);
        session.Window.KeyDown(enter, repeat: true);
        session.Window.KeyDown(enter, repeat: true);
        session.Window.KeyUp(enter);
        Assert.Equal(["policy", "policy"], opened);
        Assert.True(handled);
    }

    /// <summary>With Alt or Ctrl, Enter is the app's or the desktop's, and Space scrolls a page or types.</summary>
    [Theory, InlineData(KeyCode.Enter, KeyModifiers.Ctrl), InlineData(KeyCode.Enter, KeyModifiers.Alt), InlineData(KeyCode.Space, KeyModifiers.None)]
    public void OtherKeys_OpenNothing(KeyCode key, KeyModifiers modifiers)
    {
        var opened = new List<string>();
        using var session = Show(Flex.Column().Children(Label(opened)));
        Tab(session);
        session.Window.PressKey(key, modifiers);
        Assert.Empty(opened);
    }

    [Fact]
    public void ALinksDialog_GivesTheFocusBackToTheLink()
    {
        var label = Label([]);
        var button = Button.New("Elsewhere");
        using var session = Show(Flex.Column().Children(label, button));
        Tab(session);
        Tab(session);
        button.Focus();
        label.Focus();
        Assert.Equal("privacy policy", On(label));
    }

    /// <summary>In text that can be selected, Tab goes on from where the caret is.</summary>
    [Fact]
    public void Tab_AfterAPressInSelectableText_GoesToTheLinkAfterThePress()
    {
        var label = Label([], selectable: true);
        using var session = Show(Flex.Column().Children(label, Button.New("After")));
        var at = Middle(label, Range(Terms, "and", ""));
        session.Window.Click(at.X, at.Y);
        session.PumpFrame();
        Assert.Same(label, Focused(session));
        Assert.Null(On(label));
        Tab(session);
        Assert.Equal("privacy policy", On(label));

        session.Window.Click(at.X, at.Y);
        session.PumpFrame();
        Tab(session, back: true);
        Assert.Equal("terms", On(label));
    }

    /// <summary>A list whose rows hold linked labels is walked with the arrows: the app takes them out of
    /// Tab's way as it takes any other element.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public void AnAppTakesTheLinksOutOfTabsOrder(bool byTabIndex)
    {
        var opened = new List<string>();
        var label = Label(opened);
        if (byTabIndex) label.TabIndex = -1; else label.IsFocusable = false;
        var (before, after) = (Button.New("Before"), Button.New("After"));
        using var session = Show(Flex.Column().Children(before, label, after));
        before.Focus();
        Tab(session);
        Assert.Same(after, Focused(session));
        var at = Middle(label, ToTerms);
        session.Window.Click(at.X, at.Y);
        Assert.Equal(["terms"], opened);
    }

    [Fact]
    public void ALabelThatLosesItsLinks_IsNoStopAnyMore()
    {
        var label = Label([]);
        Assert.True(label.IsFocusable);
        label.Links = null;
        Assert.False(label.IsFocusable);
        var selectable = Label([], selectable: true);
        selectable.Links = [];
        Assert.True(selectable.IsFocusable);
        selectable.Selectable = false;
        Assert.False(selectable.IsFocusable);
    }

    private sealed class Rebuilt(Func<TextElement> label) : Component
    {
        public void Again() => MarkDirty();
        public override Element Build() => Flex.Column().Children(label());
    }

    [Fact]
    public void ARebuild_KeepsTheKeyboardOnTheLinkWithTheSameTarget_AndTheAppsOwnTabIndex()
    {
        string text = Terms;
        TextLink[] links = [ToTerms, ToPolicy];
        bool stop = true;
        var page = new Rebuilt(() =>
        {
            var made = TextB.New(text).Links(links, _ => { });
            if (!stop) made.IsFocusable = false;
            return made;
        });
        using var session = Show(page.Mount());
        TextElement Shown() => (TextElement)session.Window.FindByRole(AccessibilityRole.Label)!.Element;
        Tab(session);
        Tab(session);
        var label = Shown();
        Assert.Equal("privacy policy", On(label));

        text = "New: read the imprint, the terms and the privacy policy first";
        links = [Range(text, "imprint", "imprint"), Range(text, "terms", "terms"), Range(text, "privacy policy", "policy")];
        page.Again();
        session.PumpFrames(2);
        Assert.Same(label, Shown());
        Assert.Equal("privacy policy", On(label));

        links = [Range(text, "imprint", "imprint")];
        page.Again();
        session.PumpFrames(2);
        Assert.Equal("imprint", On(label));

        stop = false;
        page.Again();
        session.PumpFrames(2);
        Assert.False(label.IsFocusable);
    }

    // ── Disabled ──

    [Fact]
    public void ADisabledTextsLinks_AreNoStops_ShowNoHand_AndAReaderCannotOpenThem()
    {
        List<string> opened = [];
        var label = Label(opened);
        var after = Button.New("After");
        var group = Box.New().Children(label);
        using var session = Show(Flex.Column(gap: 8).Children(group, after));
        var router = (AccessibilityActionRouter)session.Window.InstallActionRouter();
        var at = Middle(label, ToTerms);
        session.Window.MoveMouse(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal(CursorType.Pointer, session.Window.LastCursor);

        group.Enabled(false);
        session.PumpFrames(2);
        Assert.Equal(CursorType.Default, session.Window.LastCursor);
        session.Window.MoveMouse(at.X + 1, at.Y);
        session.PumpFrame();
        Assert.Equal(CursorType.Default, session.Window.LastCursor);
        session.Window.Click(at.X, at.Y);
        var link = NodeOf(session, label).Children[0];
        Assert.Equal((false, false), (link.IsEnabled, link.IsFocusable));
        router.InvokeElement(link.ElementId);
        session.PumpFrame();
        Assert.Empty(opened);
        Tab(session);
        Assert.Same(after, Focused(session));

        group.Enabled();
        session.PumpFrames(2);
        router.InvokeElement(link.ElementId);
        session.PumpFrame();
        Assert.Equal(["terms"], opened);
    }

    [Fact]
    public void ATextDisabledWithTheKeyboardOnALink_KeepsIt_AndTabLeavesTheText()
    {
        List<string> opened = [];
        var label = Label(opened);
        var after = Button.New("After");
        using var session = Show(Flex.Column(gap: 8).Children(label, after));
        Tab(session);
        Assert.Equal("terms", On(label));

        label.Enabled(false);
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        Assert.Empty(opened);
        Assert.Equal((label, "terms"), (Focused(session), On(label)));
        Tab(session);
        Assert.Same(after, Focused(session));
    }

    [Fact]
    public void ATextRebuiltWhileDisabled_IsAStopOnceItIsEnabledInPlace()
    {
        var page = new Rebuilt(() => Label([]).Enabled(false));
        using var session = Show(page.Mount());
        page.Again();
        session.PumpFrames(2);
        var label = (TextElement)session.Window.FindByRole(AccessibilityRole.Label)!.Element;
        Assert.False(label.IsFocusable);
        label.Enabled();
        Assert.True(label.IsFocusable);
    }

    // ── A D-pad ──

    [Fact]
    public void ADPad_GoesThroughTheLinks_ThenOn()
    {
        var opened = new List<string>();
        var (before, label, after) = (Button.New("Before"), Label(opened), Button.New("After"));
        using var session = Show(Flex.Column(gap: 8).Children(before, label, after));
        session.Window.Window.ArrowKeysMoveFocus = true;
        before.Focus();
        session.PumpFrame();
        void Press(KeyCode key) { session.Window.PressKey(key); session.PumpFrame(); }

        Press(KeyCode.Down);
        Assert.Equal("terms", On(label));
        Press(KeyCode.Right);
        Assert.Equal("privacy policy", On(label));
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal(["policy"], opened);
        Press(KeyCode.Down);
        Assert.Same(after, Focused(session));
        Press(KeyCode.Up);
        Assert.Equal("privacy policy", On(label));
        Press(KeyCode.Left);
        Assert.Equal("terms", On(label));
        Press(KeyCode.Up);
        Assert.Same(before, Focused(session));
    }

    // ── What shows ──

    /// <summary>The outer ring's rectangles in the next frame, each brought in to the box it goes round.</summary>
    private static List<Rect> Rings(HeadlessSession session)
    {
        session.Window.RenderLog.Clear();
        session.PumpFrame(session.DefaultFrameDelta, forceRender: true);
        var rings = new List<Rect>();
        foreach (var op in session.Window.RenderLog.Named("DrawRoundedRect"))
        {
            var line = op.ToString();
            if (!line.Contains($"stroke=#{Outer.R:X2}{Outer.G:X2}{Outer.B:X2}", StringComparison.Ordinal)) continue;
            var n = System.Text.RegularExpressions.Regex.Matches(line, @"-?\d+(\.\d+)?").Take(4)
                .Select(m => float.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            // Margin 1, the inner ring 1, half the outer one's 2.
            rings.Add(new Rect(n[0] + 3, n[1] + 3, n[2] - 6, n[3] - 6));
        }
        return rings;
    }

    private static List<Rect> Boxes(TextElement label, TextLink link)
    {
        var boxes = new List<Rect>();
        label.DrawnParagraph!.SelectionBoxes(link.Start, link.End, boxes);
        var content = label.WindowContentBox;
        return [.. boxes.Select(b => b.Translate(content.X, content.Y))];
    }

    private static void Same(List<Rect> expected, List<Rect> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].X, actual[i].X, 0.1f);
            Assert.Equal(expected[i].Y, actual[i].Y, 0.1f);
            Assert.Equal(expected[i].Width, actual[i].Width, 0.1f);
            Assert.Equal(expected[i].Height, actual[i].Height, 0.1f);
        }
    }

    [Fact]
    public void TheRing_GoesRoundTheLinkTheKeyboardIsOn_AndNotAfterAPress()
    {
        var label = Label([]);
        using var session = Show(Box.New().Padding(20).Children(label), record: true);
        Assert.Empty(Rings(session));
        Tab(session);
        Same(Boxes(label, ToTerms), Rings(session));
        Tab(session);
        Same(Boxes(label, ToPolicy), Rings(session));
        var at = Middle(label, ToTerms);
        session.Window.Click(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal("terms", On(label));
        Assert.Empty(Rings(session));
    }

    /// <summary>Tab from link to link moves nothing in the tree, so it asks for the frame that moves the ring.</summary>
    [Fact]
    public void AStepInsideTheLabel_DrawsAFrame()
    {
        using var session = Show(Box.New().Padding(20).Children(Label([])), record: true);
        Tab(session);
        session.PumpFrames(3);
        session.Window.RenderLog.Clear();
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.True(session.Window.RenderLog.Count > 0);
    }

    [Fact]
    public void AWrappedLink_HasARingALine()
    {
        var label = TextB.New(Terms).Links([ToPolicy], _ => { });
        using var session = Show(Box.New().Padding(20).Children(label), record: true);
        WrapPolicy(label);
        session.PumpFrames(2);
        Tab(session);
        var boxes = Boxes(label, ToPolicy);
        Assert.Equal(2, boxes.Count);
        Same(boxes, Rings(session));
    }

    /// <summary>A link past the end of a label cut short is still a stop: the ring goes round the label.</summary>
    [Fact]
    public void ALinkThatIsCutOff_HasTheRingRoundTheLabel()
    {
        var label = TextB.New(Terms).MaxLines(1).TextOverflow(TextOverflow.Ellipsis).Links([ToPolicy], _ => { });
        using var session = Show(Box.New().Padding(20).Width(120).Children(label), record: true);
        Tab(session);
        Same([label.WindowBorderBox], Rings(session));
        Assert.True(Assert.Single(NodeOf(session, label).Children).IsOffscreen);
    }

    /// <summary>A link scrolled half away has the ring round the half that shows, and none out of view.</summary>
    [Fact]
    public void ALinkScrolledHalfAway_HasTheRingRoundWhatShowsOfIt()
    {
        var label = TextB.New(Terms).Links([ToTerms], _ => { });
        var view = ScrollView.Vertical().Width(500).Height(200).Children(Box.New().Height(20), label, Box.New().Height(900));
        using var session = Show(Box.New().Padding(40).Children(view), record: true);
        Tab(session);
        var box = Assert.Single(Boxes(label, ToTerms));
        Same([box], Rings(session));
        view.ScrollOffsetY = 20 + box.Height / 2;
        session.PumpFrame();
        float top = view.WindowBorderBox.Y;
        Same([new Rect(box.X, top, box.Width, box.Height / 2)], Rings(session));
        view.ScrollOffsetY = 300;
        session.PumpFrame();
        Assert.Empty(Rings(session));
    }

    /// <summary>In a read-only document the ring goes round the document when the link the keyboard is on
    /// is scrolled out of it.</summary>
    [Fact]
    public void ADocumentsLinkOutOfView_HasTheRingRoundTheDocument()
    {
        var blocks = Enumerable.Range(0, 60).Select(i => i == 1
            ? Core.RichText.RichBlock.Paragraph("to it", new Core.RichText.RichSpan(0, 5, new Core.RichText.RichMarks(Link: "it")))
            : Core.RichText.RichBlock.Paragraph($"line {i}"));
        var editor = RichTextEditor.New(new Core.RichText.RichDocument([.. blocks])).Width(400).Height(120);
        editor.ReadOnly = true;
        using var session = Show(Box.New().Padding(40).Children(editor), record: true);
        Tab(session);
        Same([editor.WindowBorderBox], Rings(session));
        Tab(session);
        var ring = Assert.Single(Rings(session));
        Assert.True(ring.Height < 60);
        editor.ScrollOffsetY = 600;
        session.PumpFrame();
        Same([editor.WindowBorderBox], Rings(session));
    }

    [Fact]
    public void TheRing_IsWhereTheLinkIsDrawn_InAScrolledAndScaledView()
    {
        var label = Label([]);
        var view = ScrollView.Vertical().Width(500).Height(200)
            .Children(Box.New().Height(300), label, Box.New().Height(600));
        using var session = Show(Flex.Column().Children(Box.New().Transform(Transform2D.Scale(0.5f)).Children(view)), record: true);
        Tab(session);
        if (On(label) is null) Tab(session);
        Assert.Equal("terms", On(label));
        Assert.True(view.ScrollOffsetY > 0);
        var ring = Assert.Single(Rings(session));
        var content = label.WindowContentBox;
        var line = new List<Rect>();
        label.DrawnParagraph!.SelectionBoxes(ToTerms.Start, ToTerms.End, line);
        Same([new Rect(content.X + line[0].X * 0.5f, content.Y + line[0].Y * 0.5f, line[0].Width * 0.5f, line[0].Height * 0.5f)], [ring]);
    }

    /// <summary>The link is brought into view, not the top of the long text it is in.</summary>
    [Fact]
    public void Tab_ScrollsToTheLink_InATextTallerThanItsView()
    {
        var text = string.Join('\n', Enumerable.Range(1, 60).Select(i => i is 3 or 50 ? $"line {i} link{i}" : $"line {i}"));
        var label = TextB.New(text).Links([Range(text, "link3", "3"), Range(text, "link50", "50")], _ => { });
        var view = ScrollView.Vertical().Width(300).Height(200).Children(label);
        using var session = Show(Flex.Column().Children(view));
        Tab(session);
        if (On(label) is null) Tab(session);
        Assert.Equal("link3", On(label));
        Assert.Equal(0f, view.ScrollOffsetY);
        Tab(session);
        Assert.Equal("link50", On(label));
        var link = LinkNodes.Of(label)!.BoxOf(1)!.Value;
        var shown = view.Layout.AbsoluteContentBox;
        Assert.InRange(link.Y - view.ScrollOffsetY, shown.Y, shown.Bottom - link.Height);
        Tab(session, back: true);
        Assert.InRange(LinkNodes.Of(label)!.BoxOf(0)!.Value.Y - view.ScrollOffsetY, shown.Y, shown.Bottom);
    }

    // ── The pointer ──

    [Theory, InlineData(false, CursorType.Default), InlineData(true, CursorType.Text)]
    public void TheHand_ShowsOverALink_AndTheTextsOwnCursorBesideIt(bool selectable, CursorType beside)
    {
        var label = Label([], selectable);
        using var session = Show(Box.New().Padding(20).Children(label));
        CursorType Over(string words)
        {
            var at = Middle(label, Range(Terms, words, ""));
            session.Window.MoveMouse(at.X, at.Y);
            session.PumpFrame();
            return session.Window.LastCursor;
        }
        Assert.Equal(CursorType.Pointer, Over("terms"));
        Assert.Equal(beside, Over("and"));
        Assert.Equal(CursorType.Pointer, Over("privacy policy"));
        // A style pass under a pointer at rest leaves the hand where it is.
        label.TextColor(Color.Red);
        session.PumpFrames(2);
        Assert.Equal(CursorType.Pointer, session.Window.LastCursor);
        Assert.Equal(beside, Over("first"));
    }

    /// <summary>The label takes the focus for its links alone: a press beside them is on the row it is in.</summary>
    [Fact]
    public void APressBesideALink_IsThePageBehindIts_AndOneOnALinkTheLinks()
    {
        var opened = new List<string>();
        var label = Label(opened);
        var row = Box.New().Padding(20).Children(label);
        row.IsFocusable = true;
        using var session = Show(Flex.Column().Children(row));
        var beside = Middle(label, Range(Terms, "and", ""));
        session.Window.Click(beside.X, beside.Y);
        session.PumpFrame();
        Assert.Same(row, Focused(session));
        Assert.Empty(opened);
        var on = Middle(label, ToPolicy);
        session.Window.Click(on.X, on.Y);
        session.PumpFrame();
        Assert.Same(label, Focused(session));
        Assert.Equal("privacy policy", On(label));
        Assert.Equal(["policy"], opened);
        session.Window.Click(beside.X, beside.Y);
        session.PumpFrame();
        Assert.Same(row, Focused(session));
    }

    [Fact]
    public void AFingersTap_OpensALink_AndPutsTheFocusOnIt()
    {
        var opened = new List<string>();
        var label = Label(opened);
        using var session = Show(Box.New().Padding(20).Children(label));
        var on = Middle(label, ToPolicy);
        session.Window.Tap(on.X, on.Y);
        session.PumpFrame();
        Assert.Equal(["policy"], opened);
        Assert.Equal("privacy policy", On(label));
    }

    // ── The look ──

    private static string Drawn(HeadlessSession session)
    {
        session.Window.RenderLog.Clear();
        session.PumpFrame(session.DefaultFrameDelta, forceRender: true);
        return session.Window.RenderLog.Named("DrawParagraph").Single().ToString();
    }

    [Fact]
    public void ALinkWithNoLookOfItsOwn_IsUnderlined()
    {
        using var session = Show(Flex.Column().Children(Label([])), record: true);
        var line = Drawn(session);
        Assert.Contains($"{ToTerms.Start}+{ToTerms.Length}:", line, StringComparison.Ordinal);
        Assert.Contains($"{ToPolicy.Start}+{ToPolicy.Length}:", line, StringComparison.Ordinal);
        Assert.Equal(2, line.Split("/Underline").Length - 1);
    }

    [Theory]
    [InlineData("colour", 0)]
    [InlineData("underline", 1)]
    [InlineData("bold word in it", 3)]
    [InlineData("bold round it", 1)]
    public void ALinksOwnLook_StandsAsTheAppGaveIt(string look, int underlined)
    {
        int s = ToPolicy.Start, n = ToPolicy.Length;
        IReadOnlyList<TextSpan> spans = look switch
        {
            "colour" => [new(s, n, Color.Red)],
            "underline" => [new(s, n, default, Decoration: TextDecoration.Underline)],
            "bold word in it" => [new(s + 3, 4, default, Weight: FontWeight.Bold)],
            _ => [new(s - 4, n + 10, default, Weight: FontWeight.Bold)],
        };
        var label = TextB.New(Terms).Spans(spans).Links([ToPolicy], _ => { });
        using var session = Show(Flex.Row().Children(label), record: true);
        Assert.Equal(underlined, Drawn(session).Split("/Underline").Length - 1);
        Assert.Same(spans, label.Spans);
        // Bold where it was, and wrapped and measured as it is drawn.
        Assert.Equal(look.StartsWith("bold", StringComparison.Ordinal), Drawn(session).Contains("/Bold", StringComparison.Ordinal));
        Assert.Equal(label.DrawnParagraph!.Size.Width, label.Layout.AbsoluteContentBox.Width, 0.6f);
    }

    // ── The tree ──

    [Fact]
    public void AReadersTree_HasANodeForEachLink_WithItsWordsAndItsBox_BeforeTheFirstDraw()
    {
        var session = HeadlessSession.Create(600, 400);
        using var _ = session;
        session.Window.InstallAccessibilityBridge();
        var label = Label([]);
        session.Window.SetRoot(Box.New().Padding(20).Children(label));
        session.PumpFrame();
        var node = NodeOf(session, label);
        Assert.Equal((AccessibilityRole.Label, Terms), (node.Role, node.Name));
        Assert.Equal(["terms", "privacy policy"], node.Children.Select(c => c.Name));
        Assert.All(node.Children, c => Assert.True(c is { Role: AccessibilityRole.Link, IsFocusable: true, IsEnabled: true, IsOffscreen: false }));
        foreach (var (child, link) in node.Children.Zip([ToTerms, ToPolicy]))
        {
            Assert.Equal(Assert.Single(Boxes(label, link)), child.BoundingRect);
            Assert.Null(child.Parts);
        }
    }

    /// <summary>A link over two lines is one node with a box round both, and what is beside it on them, a
    /// reader's finger or pointer there, is the text.</summary>
    [Fact]
    public void AWrappedLink_IsOneNode_WithABoxForEachLine()
    {
        var label = TextB.New(Terms).Links([ToPolicy], _ => { });
        using var session = Show(Box.New().Padding(20).Children(label));
        WrapPolicy(label);
        session.PumpFrames(2);
        var node = Assert.Single(NodeOf(session, label).Children);
        var boxes = Boxes(label, ToPolicy);
        Assert.Equal(2, boxes.Count);
        Assert.Equal(boxes[0].Union(boxes[1]), node.BoundingRect);
        Same(boxes, [.. node.Parts!.Select(p => p.Translate(node.BoundingRect.X, node.BoundingRect.Y))]);
        foreach (var box in boxes)
            Assert.True(node.Covers(new Point(box.X + box.Width / 2, box.Y + box.Height / 2)));
        // Before the link on its first line.
        Assert.False(node.Covers(new Point(boxes[0].X - 5, boxes[0].Y + 5)));
        Assert.True(node.BoundingRect.Contains(new Point(boxes[0].X - 5, boxes[0].Y + 5)));
    }

    [Fact]
    public void AReader_OpensALink_AndPutsTheKeyboardOnIt()
    {
        var opened = new List<string>();
        var label = Label(opened);
        using var session = Show(Flex.Column().Children(Button.New("Before"), label));
        var host = session.Window.InstallActionRouter();
        var policy = NodeOf(session, label).Children[1].ElementId;
        host.InvokeElement(policy);
        session.PumpFrame();
        Assert.Equal(["policy"], opened);
        host.FocusElement(policy);
        session.PumpFrame();
        Assert.Same(label, Focused(session));
        Assert.Equal("privacy policy", On(label));

        label.AccessibleEnabled = false;
        session.PumpFrames(2);
        Assert.All(NodeOf(session, label).Children, c => Assert.False(c.IsEnabled));
        host.InvokeElement(policy);
        session.PumpFrame();
        Assert.Single(opened);
    }

    [Fact]
    public void AReader_ScrollsToTheLink_NotToTheTopOfItsText()
    {
        var text = string.Join('\n', Enumerable.Range(1, 60).Select(i => $"line {i}")) + "\nthe end";
        var label = TextB.New(text).Links([Range(text, "the end", "end")], _ => { });
        var view = ScrollView.Vertical().Width(300).Height(200).Children(label);
        using var session = Show(Flex.Column().Children(view));
        var host = session.Window.InstallActionRouter();
        var link = NodeOf(session, label).Children[0];
        Assert.True(link.IsOffscreen);
        host.ScrollElementIntoView(link.ElementId);
        session.PumpFrames(2);
        Assert.False(NodeOf(session, label).Children[0].IsOffscreen);
    }

    /// <summary>The nodes follow the text, its links and where they are laid out.</summary>
    [Fact]
    public void AChangeOfTheText_ItsLinksOrItsWidth_IsInTheTree()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.InstallAccessibilityBridge();
        var label = Label([]);
        var frame = Box.New().Width(500).Children(label);
        session.Window.SetRoot(frame);
        void Settle() { for (int i = 0; i < 12; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100)); }
        string[] Names() => [.. NodeOf(session, label).Children.Select(c => c.Name!)];
        Settle();
        Assert.Equal(["terms", "privacy policy"], Names());

        label.Links = [Range(Terms, "Read", "read"), ToPolicy];
        Settle();
        Assert.Equal(["Read", "privacy policy"], Names());

        label.Content = Terms.Replace("Read", "Skim");
        Settle();
        Assert.Equal(["Skim", "privacy policy"], Names());
        Assert.Equal(label.Content, NodeOf(session, label).Name);

        WrapPolicy(label);
        Settle();
        var boxes = Boxes(label, ToPolicy);
        Assert.Equal(2, boxes.Count);
        var policy = NodeOf(session, label).Children[1];
        Assert.Equal(boxes[0].Union(boxes[1]), policy.BoundingRect);
        Assert.Equal(2, policy.Parts!.Length);

        // Cut off by a shorter text: gone.
        label.Content = "Read";
        Settle();
        Assert.Equal(["Read"], Names());
        label.Links = null;
        Settle();
        Assert.Empty(Names());
        label.Links = [Range("Read", "Read", "read")];
        Settle();
        Assert.Equal(["Read"], Names());
    }

    [Fact]
    public void AStepFromLinkToLink_BuildsNoTree()
    {
        using var session = HeadlessSession.Create(600, 400);
        session.Window.InstallAccessibilityBridge();
        var label = Label([]);
        session.Window.SetRoot(Flex.Column().Children(label));
        for (int i = 0; i < 5; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
        Tab(session);
        Assert.Equal(0, NodeOf(session, label).CurrentItem);
        int built = session.Window.AccessibilityTreesBuilt;
        Tab(session);
        Assert.Equal(1, NodeOf(session, label).CurrentItem);
        Assert.Equal(built, session.Window.AccessibilityTreesBuilt);
    }

    /// <summary>A button's name stands for a plain label inside it, not for a label with something to open.</summary>
    [Fact]
    public void ALinkInsideAButton_IsNotLostInItsName()
    {
        var button = Button.New(ButtonVariant.Secondary);
        button.AddChild(Label([]));
        using var session = Show(Flex.Column().Children(button));
        Assert.Equal(2, Walk(NodeOf(session, button)).Count(n => n.Role == AccessibilityRole.Link));
    }
}
