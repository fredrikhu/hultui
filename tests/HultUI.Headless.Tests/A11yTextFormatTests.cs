using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using HultUI.Platform.Accessibility.Windows;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// How the rich text editor's text looks, as a screen reader is told it (docs/plans/16-rich-text-editor.md,
/// stage 5): the runs of one format every platform's bridge reads, and UI Automation's text attributes of
/// them. AT-SPI's are in <c>AtSpiTextTests</c>; what UI Automation's objects answer is in
/// <see cref="A11yHeadingTests"/>.
/// </summary>
public class A11yTextFormatTests
{
    private static readonly Color Ink = new(20, 30, 40);

    private static readonly RichDocument Letter = new(
    [
        RichBlock.Paragraph("One bold word", new RichSpan(4, 4, new RichMarks(InlineStyle.Bold))),
        RichBlock.Paragraph("Bold", new RichSpan(0, 4, new RichMarks(InlineStyle.Bold))),
        RichBlock.Paragraph("plain"),
        RichBlock.Of(BlockKind.BulletItem, "item"),
    ]);

    private static RichTextEditorElement Editor(RichDocument doc, TextInputStyle? style = null) => RichTextEditor.New(doc)
        .Style(style ?? new TextInputStyle { Background = Color.White }).FontFamily("Inter, sans-serif").FontSize(16).TextColor(Ink).Width(400).Height(400);

    private static HeadlessSession Show(RichTextEditorElement editor)
    {
        var session = HeadlessSession.Create(width: 600, height: 500);
        session.Window.SetRoot(Flex.Column().Children(editor));
        session.PumpFrame();
        return session;
    }

    private static AccessibleText TextOf(RichTextEditorElement editor) => editor.AccessibleTextSource!.AccessibleText!;

    private static RichTextFormats FormatsOf(RichTextEditorElement editor) => TextOf(editor).Formats!;

    private static List<(string Text, RichTextFormat Format)> Runs(AccessibleText text)
    {
        var runs = new List<(string, RichTextFormat)>();
        for (int at = 0; at < text.Length;)
        {
            var run = text.Formats!.RunAt(at);
            Assert.Equal(at, run.Start);
            Assert.True(run.End > at);
            runs.Add((text.Text[at..run.End], run.Format));
            at = run.End;
        }
        return runs;
    }

    // ── The runs ──

    /// <summary>A run goes on over the line break where the next block's text looks the same, and has it
    /// where it does not: the breaks are never a run of their own.</summary>
    [Fact]
    public void ARun_IsTextOfOneFormat_AcrossBlocksThatLookTheSame()
    {
        var editor = Editor(Letter);
        using var session = Show(editor);
        var runs = Runs(TextOf(editor));
        Assert.Equal(["One ", "bold", " word\n", "Bold\n", "plain\n", "item"], runs.Select(r => r.Text));
        Assert.Equal([400, 700, 400, 700, 400, 400], runs.Select(r => r.Format.Weight));
        Assert.Equal(runs[1].Format, runs[3].Format);
        Assert.Equal(FormatsOf(editor).Default, runs[0].Format);

        var (style, level, family, points, weight, italic, underline, strike, foreground, background, align) = runs[0].Format;
        Assert.Equal((RichParagraphStyle.Normal, 0, "Inter", 12.0, 400), (style, level, family, points, weight));
        Assert.Equal((false, false, false), (italic, underline, strike));
        Assert.Equal((Ink, Color.White), (foreground, background));
        Assert.Equal(TextAlign.Left, align);

        // Where a text's own direction decides, which side it starts at is not one for the whole of it.
        editor.Inherited.TextDirection = TextDirection.Auto;
        editor.MarkStyleDirty();
        session.PumpFrame();
        Assert.Null(FormatsOf(editor).Default.Align);
    }

    /// <summary>What a reader is told is what is drawn, not what is marked: the theme's heading weight and
    /// size, a link's underline and colour, the code face.</summary>
    [Fact]
    public void TheTheme_IsPartOfTheFormat()
    {
        var link = new RichSpan(0, 4, new RichMarks(Link: "https://example.com"));
        var editor = Editor(new RichDocument(
        [
            RichBlock.Heading(1, "Top"), RichBlock.Paragraph("link", link), RichBlock.Paragraph("mono", new RichSpan(0, 4, new RichMarks(InlineStyle.Code))),
            RichBlock.Of(BlockKind.CodeBlock, "x = 1"), RichBlock.Of(BlockKind.TaskItem, "done") with { Checked = true },
            RichBlock.Of(BlockKind.Quote, "said"), RichBlock.Paragraph("mid") with { Align = BlockAlign.Center },
        ]));
        using var session = Show(editor);
        var theme = Theme.Light;
        var of = Runs(TextOf(editor)).ToDictionary(r => r.Text.TrimEnd('\n'), r => r.Format);

        Assert.Equal((RichParagraphStyle.Heading, 1), (of["Top"].Style, of["Top"].HeadingLevel));
        Assert.Equal((int)theme.RichText.HeadingWeight, of["Top"].Weight);
        Assert.Equal(Math.Round(12 * theme.RichText.HeadingScaleOf(1), 1), of["Top"].Points, 1);
        Assert.True(of["link"].Underline);
        Assert.NotEqual(Ink, of["link"].Foreground);
        Assert.False(of["mono"].Underline);
        Assert.Equal(theme.RichText.CodeFamily.Split(',')[0].Trim(' ', '"', '\''), of["mono"].Family);
        Assert.NotEqual(Color.White, of["mono"].Background);
        Assert.Equal((RichParagraphStyle.Normal, RichParagraphStyle.Code), (of["mono"].Style, of["x = 1"].Style));
        Assert.Equal(of["mono"].Background, of["x = 1"].Background);
        Assert.Equal((RichParagraphStyle.TaskList, theme.RichText.StrikeCheckedText), (of["done"].Style, of["done"].Strikethrough));
        Assert.Equal(RichParagraphStyle.Quote, of["said"].Style);
        Assert.Equal(TextAlign.Center, of["mid"].Align);
        Assert.All(of.Values, f => Assert.Equal((byte)255, f.Foreground.A));
    }

    /// <summary>A colour that lets the field through is told as the colour it comes to there. Where the field
    /// is not opaque either, what is behind the text is not known, so no background is told.</summary>
    [Fact]
    public void AColourWithTransparency_IsToldAsItIsSeen()
    {
        var doc = new RichDocument([RichBlock.Paragraph("ab", new RichSpan(1, 1, new RichMarks(Color: new Color(0, 0, 0, 128), Highlight: new Color(255, 0, 0, 51))))]);
        var editor = Editor(doc);
        using (var session = Show(editor))
        {
            var marked = FormatsOf(editor).RunAt(1).Format;
            Assert.Equal(new Color(255, 204, 204), marked.Background);
            Assert.Equal(new Color(127, 102, 102), marked.Foreground);
        }

        var clear = Editor(doc, new TextInputStyle { Background = new Color(255, 255, 255, 128) });
        using (var session = Show(clear))
        {
            Assert.Null(FormatsOf(clear).Default.Background);
            Assert.Null(FormatsOf(clear).RunAt(1).Format.Background);
            Assert.Equal(new Color(0, 0, 0), FormatsOf(clear).RunAt(1).Format.Foreground);
        }
    }

    /// <summary>A picture's words are a run of plain text, and two pictures and an empty paragraph keep the
    /// offsets of what comes after them right.</summary>
    [Fact]
    public void Pictures_AndEmptyBlocks_KeepTheOffsetsRight()
    {
        var editor = Editor(new RichDocument(
        [
            RichBlock.Picture(new RichImage("a.png", "A cat")), RichBlock.Paragraph(), RichBlock.Picture(new RichImage("b.png")),
            RichBlock.Heading(2, "Next"), RichBlock.Heading(2, "After"), RichBlock.Of(BlockKind.Rule), RichBlock.Paragraph("end"),
        ]));
        using var session = Show(editor);
        Assert.Equal(["A cat\n\nPicture\n", "Next\n", "After\n", "\nend"], Runs(TextOf(editor)).Select(r => r.Text));
        Assert.Equal([false, true, true, false], new[] { 0, 15, 20, 26 }.Select(at => FormatsOf(editor).RunAt(at).Apart));

        var empty = Editor(RichDocument.Empty);
        using var other = Show(empty);
        Assert.Equal((0, 0, FormatsOf(empty).Default, false), FormatsOf(empty).RunAt(0));
    }

    /// <summary>A text's formats are its own: an edit's, another theme's and another font's text has new
    /// ones, a caret move's shares those of the text before it, and an older text keeps what it said.</summary>
    [Fact]
    public void AnEdit_AndAnotherLook_AreAnotherTextsFormats()
    {
        var editor = Editor(Letter);
        using var session = Show(editor);
        editor.Focus();
        editor.State.Select(RichSelection.Caret(0, 0));
        var before = TextOf(editor);
        var formats = before.Formats;
        editor.State.Select(RichSelection.Caret(0, 2));
        session.PumpFrame();
        Assert.NotSame(before, TextOf(editor));
        Assert.Same(formats, TextOf(editor).Formats);

        editor.State.Select(new RichPosition(2, 0), new RichPosition(2, 5));
        session.Window.PressKey(KeyCode.I, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.True(FormatsOf(editor).RunAt(20).Format.Italic);
        Assert.False(formats!.RunAt(20).Format.Italic);

        editor.FontSize(20).MarkStyleDirty();
        session.PumpFrame();
        Assert.Equal(15, FormatsOf(editor).RunAt(0).Format.Points);
        Assert.Equal(12, formats.RunAt(0).Format.Points);
    }

    /// <summary>A field that is filled anew while it has the focus is told as it is then, and does not lay out
    /// its text again for it.</summary>
    [Fact]
    public void TheFocusedFieldsOwnFill_IsTheTextsBackground()
    {
        var editor = Editor(Letter, new TextInputStyle { Background = Color.White, FocusBackground = new Color(255, 255, 200) });
        using var session = Show(editor);
        Assert.Equal(Color.White, FormatsOf(editor).Default.Background);
        int layouts = editor.LayoutPasses;
        editor.Focus();
        session.PumpFrames(2);
        Assert.Equal(new Color(255, 255, 200), FormatsOf(editor).Default.Background);
        Assert.Equal(layouts, editor.LayoutPasses);
    }

    // ── UI Automation's attributes: the answers, on any system ──

    [Fact]
    public void UIA_AnAttribute_HasUIAutomationsTypeAndNumber()
    {
        var format = new RichTextFormat(RichParagraphStyle.Quote, 0, "Inter", 10.5, 600, true, true, false,
            new Color(1, 2, 3), new Color(255, 240, 0), TextAlign.Center);
        object? Of(int id) => UiaTextFormat.ValueOf(format, id);
        Assert.Equal("Inter", Of(UiaInterop.UIA_FontNameAttributeId));
        Assert.Equal(10.5, Of(UiaInterop.UIA_FontSizeAttributeId));
        Assert.Equal(600, Of(UiaInterop.UIA_FontWeightAttributeId));
        Assert.Equal(true, Of(UiaInterop.UIA_IsItalicAttributeId));
        Assert.Equal(1, Of(UiaInterop.UIA_UnderlineStyleAttributeId));
        Assert.Equal(0, Of(UiaInterop.UIA_StrikethroughStyleAttributeId));
        Assert.Equal(0x030201, Of(UiaInterop.UIA_ForegroundColorAttributeId));   // a COLORREF: red is the low byte
        Assert.Equal(0x00F0FF, Of(UiaInterop.UIA_BackgroundColorAttributeId));
        Assert.Equal(1, Of(UiaInterop.UIA_HorizontalTextAlignmentAttributeId));
        Assert.Equal(70014, Of(UiaInterop.UIA_StyleIdAttributeId));
        Assert.Equal("Quote", Of(UiaInterop.UIA_StyleNameAttributeId));

        Assert.Null(UiaTextFormat.ValueOf(format with { Background = null }, UiaInterop.UIA_BackgroundColorAttributeId));
        Assert.Null(UiaTextFormat.ValueOf(format with { Align = null }, UiaInterop.UIA_HorizontalTextAlignmentAttributeId));
        Assert.Null(Of(UiaInterop.UIA_CultureAttributeId));
    }

    [Fact]
    public void UIA_ARange_HasAValueWhereItsRunsAgree_AndIsMixedWhereTheyDoNot()
    {
        var editor = Editor(Letter);
        using var session = Show(editor);
        var formats = FormatsOf(editor);
        (object? Value, bool Mixed) Over(int start, int end, int id) => UiaTextFormat.ValueOver(formats, start, end, id);

        Assert.Equal((400, false), Over(0, 4, UiaInterop.UIA_FontWeightAttributeId));
        Assert.Equal((null, true), Over(0, 5, UiaInterop.UIA_FontWeightAttributeId));
        Assert.Equal((700, false), Over(5, 5, UiaInterop.UIA_FontWeightAttributeId));    // the caret's
        Assert.Equal(("Inter", false), Over(0, TextOf(editor).Length, UiaInterop.UIA_FontNameAttributeId));
        Assert.Equal((null, true), Over(0, TextOf(editor).Length, UiaInterop.UIA_StyleIdAttributeId));
        Assert.Equal((null, false), Over(0, 5, UiaInterop.UIA_CultureAttributeId));   // not told of any text
    }

    [Fact]
    public void UIA_Finding_GivesTheWholeStretch_WhateverElseDiffersInIt()
    {
        // "ab" is bold, "b" italic too; then a bold word further on, and two headings of one level.
        var editor = Editor(new RichDocument(
        [
            RichBlock.Paragraph("ab c de",
                new RichSpan(0, 1, new RichMarks(InlineStyle.Bold)), new RichSpan(1, 1, new RichMarks(InlineStyle.Bold | InlineStyle.Italic)),
                new RichSpan(5, 2, new RichMarks(InlineStyle.Bold))),
            RichBlock.Paragraph("x"), RichBlock.Heading(2, "One"), RichBlock.Heading(2, "Two"),
        ]));
        using var session = Show(editor);
        var text = TextOf(editor);
        string? Find(int id, object value, bool backward = false, int start = 0, int? end = null) =>
            UiaTextFormat.Find(text.Formats!, start, end ?? text.Length, id, value, backward) is { } f ? text.Text[f.Start..f.End] : null;

        Assert.Equal("ab", Find(UiaInterop.UIA_FontWeightAttributeId, 700));
        Assert.Equal("de\n", Find(UiaInterop.UIA_FontWeightAttributeId, 700, start: 2));
        Assert.Equal("de\n", Find(UiaInterop.UIA_FontWeightAttributeId, 700, backward: true));
        Assert.Equal("b", Find(UiaInterop.UIA_IsItalicAttributeId, true));
        Assert.Equal("d", Find(UiaInterop.UIA_FontWeightAttributeId, 700, start: 3, end: 6));
        Assert.Null(Find(UiaInterop.UIA_FontWeightAttributeId, 700, start: 2, end: 5));
        Assert.Null(Find(UiaInterop.UIA_FontWeightAttributeId, 700.0));   // another type is another value
        // Two headings are two, however alike.
        Assert.Equal("One\n", Find(UiaInterop.UIA_StyleIdAttributeId, 70002));
        Assert.Equal("Two", Find(UiaInterop.UIA_StyleIdAttributeId, 70002, backward: true));
    }
}
