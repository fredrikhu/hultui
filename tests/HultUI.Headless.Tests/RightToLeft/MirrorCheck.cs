using System.Numerics;
using System.Text;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests.RightToLeft;

/// <summary>
/// Whether a page is its own mirror image from right to left: the same page is run twice, once each way,
/// with everything a hand does turned round for the second (the pointer's place, the arrow keys, the
/// wheel's tilt), and what comes of it is compared. Every element's box on screen, every node a reader
/// gets, and the pixels, all turned round again. Words and pictures that are not turned round in a
/// right-to-left app are drawn as plain boxes where they are, so the pixels say where they went. At a
/// scale of 2, where half a unit is a whole pixel: a line of half a unit is there from both sides.
/// </summary>
internal static class MirrorCheck
{
    /// <param name="build">The page, made anew for each way.</param>
    /// <param name="act">What is done to it. Each <see cref="MirrorHand.Look"/> is a place to compare; the
    /// end is one.</param>
    public static void Same(Func<Element> build, Action<MirrorHand>? act = null, int width = 400, int height = 300,
        Action<HeadlessSession>? setUp = null, HeadlessOptions? options = null)
    {
        var ltr = Run(rtl: false);
        var rtl = Run(rtl: true);
        Assert.Equal(ltr.Count, rtl.Count);
        for (int i = 0; i < ltr.Count; i++) ltr[i].CompareWith(rtl[i], width);

        List<MirrorLook> Run(bool rtl)
        {
            options ??= new HeadlessOptions();
            options.RecordDrawCalls = true;
            options.DrawThrough = static inner => new WordlessContext(inner);
            using var session = HeadlessSession.Create(width, height, scale: 2f, options: options);
            session.Application.LayoutDirection = rtl ? LayoutDirection.Rtl : LayoutDirection.Ltr;
            setUp?.Invoke(session);
            var hand = new MirrorHand(session, width, rtl);
            session.Window.SetRoot(build());
            session.PumpFrames(2);
            act?.Invoke(hand);
            hand.Look("at the end");
            return hand.Looks;
        }
    }
}

/// <summary>A hand on the page, which says everything as from left to right: see <see cref="MirrorCheck"/>.</summary>
internal sealed class MirrorHand(HeadlessSession session, int width, bool rtl)
{
    public List<MirrorLook> Looks { get; } = [];
    public HeadlessSession Session => session;
    public HeadlessWindow Window => session.Window;
    public Element Root => session.Window.Window.Root!;

    /// <summary>A place across the window, where it is this time.</summary>
    public float X(float x) => rtl ? width - x : x;
    public Point At(float x, float y) => new(X(x), y);

    /// <summary>The element's box on screen, as from left to right.</summary>
    public Rect BoxOf(Element element) => Turned(element.WindowBorderBox);
    private Rect Turned(Rect r) => rtl ? new Rect(width - r.Right, r.Y, r.Width, r.Height) : r;

    /// <summary>An arrow key, turned round.</summary>
    public KeyCode Key(KeyCode key) => !rtl ? key : key switch
    {
        KeyCode.Left => KeyCode.Right,
        KeyCode.Right => KeyCode.Left,
        _ => key,
    };

    public void Move(float x, float y) { Window.MoveMouse(X(x), y); session.PumpFrame(); }
    public void Down(float x, float y, MouseButton button = MouseButton.Left) { Window.MouseDown(X(x), y, button); session.PumpFrame(); }
    public void Up(float x, float y, MouseButton button = MouseButton.Left) { Window.MouseUp(X(x), y, button); session.PumpFrame(); }
    public void Click(float x, float y, KeyModifiers modifiers = KeyModifiers.None) { Window.Click(X(x), y, modifiers: modifiers); session.PumpFrame(); }
    public void RightClick(float x, float y) { Window.RightClick(X(x), y); session.PumpFrame(); }
    public void Drag(float x, float y, float toX, float toY) { Window.Drag(At(x, y), At(toX, toY)); session.PumpFrame(); }
    public void Wheel(float x, float y, float dx, float dy, KeyModifiers modifiers = KeyModifiers.None)
    {
        Window.Wheel(X(x), y, rtl ? -dx : dx, dy, modifiers);
        session.PumpFrame();
    }
    public void Swipe(float x, float y, float toX, float toY)
    {
        Window.Swipe(At(x, y), At(toX, toY), TimeSpan.FromMilliseconds(200));
        session.PumpFrame();
    }
    public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None) { Window.PressKey(Key(key), modifiers); session.PumpFrame(); }

    /// <summary>A place to compare the two: what is on screen, and what <paramref name="said"/> says, which is
    /// to be the same.</summary>
    public void Look(string what, params object?[] said)
    {
        // A hover's fade, a popup's entrance: over.
        session.AdvanceTime(TimeSpan.FromSeconds(1));
        session.PumpFrames(2);
        var boxes = new List<(string, Rect)>();
        Walk(Root, 0);
        foreach (var overlay in Window.OverlayContents) Walk(overlay, 0);
        Looks.Add(new MirrorLook(what, boxes, Nodes(), string.Join(" | ", said.Select(s => s is float or double ? $"{s:0.00}" : s)), Window.CapturePixels()));

        void Walk(Element e, int depth)
        {
            boxes.Add(($"{new string(' ', depth * 2)}{e.GetType().Name}{(e.Name is { } n ? $" '{n}'" : "")}", Turned(e.WindowBorderBox)));
            foreach (var child in e.Children) Walk(child, depth + 1);
        }
    }

    private List<(string, Rect)> Nodes()
    {
        var nodes = new List<(string, Rect)>();
        var tree = AccessibilityTreeBuilder.Build(Root, Root.FocusManager);
        Walk(tree, 0);
        return nodes;

        void Walk(AccessibilityNode node, int depth)
        {
            nodes.Add(($"{new string(' ', depth * 2)}{node.Role} '{Sides(node.Name)}' {node.Value}{(node.IsSelected == true ? " selected" : "")}"
                + $"{(node.IsOffscreen ? " offscreen" : "")}{(node.IsFocused ? " focused" : "")}", Turned(node.BoundingRect)));
            foreach (var child in node.Children) Walk(child, depth + 1);
        }

        // "Scroll tabs left", and the arrow on it: the other one from right to left.
        string? Sides(string? name) => !rtl || name is null ? name
            : string.Concat(name.Select(c => c switch { '‹' => '›', '›' => '‹', _ => c }))
                .Replace(" left", " >").Replace(" right", " left").Replace(" >", " right");
    }
}

/// <summary>What was on screen at one place of a run, as from left to right (the pixels as they are).</summary>
internal sealed record MirrorLook(string What, List<(string Name, Rect Box)> Boxes, List<(string Name, Rect Box)> Nodes, string Said, SKImage Pixels)
{
    /// <summary>How unlike two colours may be: the edge of a shape on half a pixel is not as light from the
    /// other side.</summary>
    private const int Shade = 40;

    public void CompareWith(MirrorLook rtl, int width)
    {
        Assert.Equal($"{What}: {Said}", $"{rtl.What}: {rtl.Said}");
        SameBoxes("element", Boxes, rtl.Boxes);
        SameBoxes("node", Nodes, rtl.Nodes);

        using var a = SKBitmap.FromImage(Pixels);
        using var b = SKBitmap.FromImage(rtl.Pixels);
        var (from, to) = (a.Pixels, b.Pixels);
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1, count = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
            {
                // Or a pixel beside it, across: an edge in the middle of one goes to the same side of it
                // both ways.
                if (Alike(x, x) || ((Alike(x, x - 1) || Alike(x, x + 1)) && (Alike(x - 1, x) || Alike(x + 1, x)))) continue;

                bool Alike(int ltr, int rtlAt)
                {
                    if (ltr < 0 || rtlAt < 0 || ltr >= a.Width || rtlAt >= a.Width) return false;
                    var p = from[y * a.Width + ltr];
                    var q = to[y * a.Width + a.Width - 1 - rtlAt];
                    return Math.Abs(p.Red - q.Red) <= Shade && Math.Abs(p.Green - q.Green) <= Shade && Math.Abs(p.Blue - q.Blue) <= Shade;
                }
                count++;
                (left, top) = (Math.Min(left, x), Math.Min(top, y));
                (right, bottom) = (Math.Max(right, x), Math.Max(bottom, y));
            }
        if (count == 0) return;
        string folder = Directory.CreateTempSubdirectory("mirror-").FullName;
        Save(Pixels, "ltr.png");
        Save(rtl.Pixels, "rtl.png");
        Assert.Fail($"{What}: {count} pixels are not the mirror image, in ({left / 2},{top / 2})-({right / 2},{bottom / 2}) as from left to right. See {folder}");

        void Save(SKImage image, string name)
        {
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(Path.Combine(folder, name));
            data.SaveTo(file);
        }
    }

    private void SameBoxes(string kind, List<(string Name, Rect Box)> ltr, List<(string Name, Rect Box)> rtl)
    {
        var wrong = new StringBuilder();
        for (int i = 0; i < Math.Max(ltr.Count, rtl.Count); i++)
        {
            var (name, a) = i < ltr.Count ? ltr[i] : ("none", default);
            var (other, b) = i < rtl.Count ? rtl[i] : ("none", default);
            if (name == other && Near(a.X, b.X) && Near(a.Y, b.Y) && Near(a.Width, b.Width) && Near(a.Height, b.Height)) continue;
            wrong.AppendLine($"{kind} {name} {a}, and from right to left {(other == name ? "" : other + " ")}{b}");
            if (wrong.Length > 2000) break;
        }
        if (wrong.Length > 0) Assert.Fail($"{What}, turned round:\n{wrong}");

        static bool Near(float a, float b) => MathF.Abs(a - b) < 0.05f;
    }
}

/// <summary>Draws text as a box for each of its lines, and a picture that is not turned round from right to
/// left as a box, and the rest as it is: what is left is its own mirror image, if the page is.</summary>
internal sealed class WordlessContext(IRenderContext inner) : IRenderContext
{
    public void DrawRect(Rect rect, Color fill) => inner.DrawRect(rect, fill);
    public void DrawRoundedRect(Rect rect, CornerRadius radius, Color fill, Color stroke, Thickness strokeWidth) =>
        inner.DrawRoundedRect(rect, radius, fill, stroke, strokeWidth);
    public void DrawBoxShadow(Rect box, CornerRadius radius, BoxShadow shadow) => inner.DrawBoxShadow(box, radius, shadow);
    public void DrawGradientRect(Rect rect, CornerRadius radius, Gradient gradient) => inner.DrawGradientRect(rect, radius, gradient);
    public void DrawBorder(Rect box, CornerRadius radius, Color color, Thickness widths, BorderStyle style) =>
        inner.DrawBorder(box, radius, color, widths, style);

    public void DrawText(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow, int? maxLines) =>
        DrawText(text, bounds, style, overflow, maxLines, null);
    public void DrawText(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow, int? maxLines,
        IReadOnlyList<TextSpan>? spans) =>
        DrawParagraph(inner.LayoutParagraph(text, style, bounds.Width, spans, maxLines, overflow), new Point(bounds.X, bounds.Y));
    public void DrawParagraph(TextParagraph paragraph, Point origin)
    {
        for (int i = 0; i < paragraph.Lines.Count; i++)
        {
            var line = paragraph.Lines[i];
            inner.DrawRect(new Rect(origin.X + paragraph.LineLeft(i), origin.Y + line.OffsetY + line.Height * 0.25f, line.Width, line.Height * 0.5f),
                paragraph.Style.TextColor);
        }
    }

    public void DrawImage(IImageSource source, Rect destRect, ImageFit fit)
    {
        if (source.MirroredWhenRightToLeft) inner.DrawImage(source, destRect, fit);
        else inner.DrawRect(destRect, new Color(90, 90, 200));
    }
    public void DrawImage(IImageSource source, Rect destRect, Rect sourceRect) => inner.DrawRect(destRect, new Color(90, 90, 200));
    public void DrawImage(IImageSource source, Rect destRect, Rect sourceRect, ImageSampling sampling) =>
        inner.DrawRect(destRect, new Color(90, 90, 200));

    public void DrawLine(Point from, Point to, Color color, float strokeWidth) => inner.DrawLine(from, to, color, strokeWidth);
    public void FillPolygon(ReadOnlySpan<Point> points, Color fill) => inner.FillPolygon(points, fill);
    public void DrawPolyline(ReadOnlySpan<Point> points, Color color, float strokeWidth) => inner.DrawPolyline(points, color, strokeWidth);

    public Size MeasureText(string text, ResolvedInheritedStyle style) => inner.MeasureText(text, style);
    public ITextPrefixWidths? MeasureTextPrefixes(string text, ResolvedInheritedStyle style) => inner.MeasureTextPrefixes(text, style);
    public ITextPrefixWidths? MeasureTextPrefixes(string text, int start, int length, ResolvedInheritedStyle style) =>
        inner.MeasureTextPrefixes(text, start, length, style);
    public float MonospaceAsciiAdvance(ResolvedInheritedStyle style) => inner.MonospaceAsciiAdvance(style);
    public float MeasureTextWidth(ReadOnlySpan<char> text, ResolvedInheritedStyle style) => inner.MeasureTextWidth(text, style);
    public IReadOnlyList<TextLineBox> LayoutTextLines(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines) =>
        inner.LayoutTextLines(text, style, maxWidth, maxLines);
    public FontMetrics MeasureFont(ResolvedInheritedStyle style) => inner.MeasureFont(style);
    public bool HasGlyph(ResolvedInheritedStyle style, int codePoint) => inner.HasGlyph(style, codePoint);
    public float TextCaretX(string lineText, ResolvedInheritedStyle style, int offset) => inner.TextCaretX(lineText, style, offset);
    public void TextCaretXs(string lineText, ResolvedInheritedStyle style, Span<float> xs) => inner.TextCaretXs(lineText, style, xs);
    public int TextOffsetAtX(string lineText, ResolvedInheritedStyle style, float x) => inner.TextOffsetAtX(lineText, style, x);
    public bool TryMoveCaretVisually(string lineText, ResolvedInheritedStyle style, int offset, bool right, out int result) =>
        inner.TryMoveCaretVisually(lineText, style, offset, right, out result);
    public IReadOnlyList<TextRangeBox> TextSelectionRanges(string lineText, ResolvedInheritedStyle style, int from, int to) =>
        inner.TextSelectionRanges(lineText, style, from, to);
    public TextParagraph LayoutParagraph(string text, ResolvedInheritedStyle style, float maxWidth, IReadOnlyList<TextSpan>? spans = null,
        int? maxLines = null, TextOverflow overflow = TextOverflow.Clip) =>
        inner.LayoutParagraph(text, style, maxWidth, spans, maxLines, overflow);

    public void PushClip(Rect clipRect) => inner.PushClip(clipRect);
    public void PushRoundedClip(Rect clipRect, CornerRadius radius) => inner.PushRoundedClip(clipRect, radius);
    public void PushTranslate(float x, float y) => inner.PushTranslate(x, y);
    public Rect? ClipBounds => inner.ClipBounds;
    public void PushOpacity(float opacity) => inner.PushOpacity(opacity);
    public void PushOpacity(float opacity, Rect bounds) => inner.PushOpacity(opacity, bounds);
    public Rect? TextPaintBounds(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow, int? maxLines,
        IReadOnlyList<TextSpan>? spans) => inner.TextPaintBounds(text, bounds, style, overflow, maxLines, spans);
    public void PushTransform(Matrix3x2 matrix) => inner.PushTransform(matrix);
    public void Pop() => inner.Pop();
    public ICanvasDrawingContext CreateCanvasContext(Rect bounds) => inner.CreateCanvasContext(bounds);
    public void BeginFrame(float width, float height, float scaleFactor, Color? clearColor = null) =>
        inner.BeginFrame(width, height, scaleFactor, clearColor);
    public void EndFrame() => inner.EndFrame();
}
