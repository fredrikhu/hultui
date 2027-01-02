using System.Numerics;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace HultUI;

/// <summary>A PDF, and how many pages it has. Null with no pages, where none of them was wanted.</summary>
internal readonly record struct MadePages(SKData? Pdf, int Count);

/// <summary>What the options of <see cref="Window.SavePdf"/> and <see cref="Window.Print"/> say about the document, the same for
/// both.</summary>
internal sealed record PageLook
{
    public string? Title { get; init; }
    public string? Author { get; init; }
    public float? Width { get; init; }
    public Theme? Theme { get; init; }
    public Color? Background { get; init; }
    /// <summary>Whether the pages go to a printer: the paper is left white, and content made for it is light.</summary>
    public bool OnPaper { get; init; }
}

/// <summary>
/// The content of a PDF or of a printout, which makes the pages each time they are asked for: a print dialog asks again
/// when the user picks another paper. Content made for the pages is mounted from the first time to
/// <see cref="Dispose"/>. UI thread only, in a frame whose layout is done.
/// </summary>
internal sealed class PageSource(Element? content, bool shown, PageLook look) : IDisposable
{
    // 2.6 km of paper.
    private const float TallestContent = 1e7f;

    // Content made for the pages is in a box of their width, which mounts it and, in Dispose, unmounts it: what its
    // components listen to is let go.
    private BoxElement? _sheet;

    /// <summary>The content is in a window, drawn as it is laid out there.</summary>
    public bool Shown => shown;
    /// <summary>Null is all the window shows.</summary>
    public Element? Content => content;

    /// <param name="windowRoot">What the window shows.</param>
    /// <param name="setup">The sheets to split it over; null for one page as large as the content.</param>
    /// <param name="wanted">Which of the pages to draw, and how large the content is on them.</param>
    /// <param name="appTheme">The window's theme.</param>
    /// <param name="direction">The application's direction: of content made for the pages, and of the headers and footers.</param>
    /// <param name="text">The window's text services.</param>
    public MadePages Make(Element windowRoot, PageSetup? setup, PagesWanted wanted, Theme appTheme, LayoutDirection direction, IMeasureContext text)
    {
        if (text is not SkiaMeasureContext measure) throw new NotSupportedException("This window's surface does not draw with Skia.");
        var theme = look.Theme ?? (look.OnPaper && !shown && IsDark(appTheme) ? Theme.Light : appTheme);
        var root = content ?? windowRoot;
        float width = setup?.ContentSize.Width ?? PdfOptions.A4Width;
        if (!shown)
        {
            if (_sheet is null)
            {
                _sheet = Flex.Column();
                _sheet.AddChild(content!);
            }
            float laidOut = look.Width ?? width / wanted.Scale;
            root = _sheet.Width(laidOut);
            _sheet.MarkLayoutDirty();   // the paper can have changed
            LayOut(root, laidOut, theme, direction, measure);
        }
        var box = root.Layout.AbsoluteBorderBox;
        if (!(box.Width > 0f && box.Height > 0f))
            throw new InvalidOperationException($"There is nothing to save: the content is {box.Width} × {box.Height}.");
        // A share of the height (a grid's "1fr" row) is endless where the height is the content's own.
        if (box.Height > TallestContent)
            throw new InvalidOperationException("The content has no end: something in it is as tall as the room it gets. Give that a height.");

        using var document = new SkiaPdfDocument(measure, look.Title, look.Author);
        // A window's dark content keeps its ground on paper: its letters are light.
        var ground = look.Background ?? (!look.OnPaper ? theme.Background : Color.Transparent);
        Color? behind = look is { OnPaper: true, Background: null } && shown && IsDark(theme) ? theme.Background : null;
        if (setup is null)
        {
            return new MadePages(document.Write([new SkiaPdfPage(new Size(box.Width, box.Height), ground, ctx =>
            {
                ctx.PushTranslate(-box.X, -box.Y);
                ElementRenderer.RenderTree(root, ctx);
                ctx.Pop();
            })]), 1);
        }

        // What a window shows is made smaller where it is too wide. Content made for the pages has their width, or one of its
        // own that is made to fit.
        float fit = width / box.Width;
        float scale = shown ? Math.Min(1f, fit) * wanted.Scale : look.Width is null ? fit : fit * wanted.Scale;
        using var bands = new Bands(setup, theme, direction, measure);
        using var plan = bands.Split(root, document.Context, scale);
        var page = setup.PageSize;
        var margins = setup.Margins;
        // What is narrower than the page stands at the side its lines start on.
        float left = margins.Left + (root.IsRightToLeft ? width - box.Width * scale : 0f);
        var pages = new List<SkiaPdfPage>(bands.Count);
        for (int i = 0; i < bands.Count; i++)
        {
            if (!wanted.Has(i)) continue;
            int n = i;
            pages.Add(new SkiaPdfPage(page, ground, ctx =>
            {
                float top = margins.Top + bands.HeaderHeight(n);
                ctx.PushTranslate(left, top);
                ctx.PushTransform(Matrix3x2.CreateScale(scale));
                if (behind is { } fill) ctx.DrawRect(new Rect(0, 0, box.Width, bands.Room(n) / scale), fill);
                plan.Draw(ctx, n, beside: Math.Min(margins.Left, margins.Right) / scale);
                ctx.Pop();
                ctx.Pop();
                bands.Draw(ctx, n);
            }));
        }
        return pages.Count == 0 ? default : new MadePages(document.Write(pages), pages.Count);
    }

    private static void LayOut(Element root, float width, Theme theme, LayoutDirection direction, IMeasureContext text)
    {
        StyleResolver.Resolve(root, theme, direction);
        new LayoutEngine(text).PerformLayout(root, width, float.PositiveInfinity, forceRootFill: false);
    }

    private static bool IsDark(Theme theme)
    {
        var c = theme.Background;
        return c.A > 0 && 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B < 128f;
    }

    public void Dispose()
    {
        _sheet?.RemoveChild(content!);
        _sheet = null;
    }

    /// <summary>The header and the footer of every page. They take room from the content, so how many pages there are
    /// depends on them, and what they say can depend on how many there are.</summary>
    private sealed class Bands(PageSetup setup, Theme theme, LayoutDirection direction, IMeasureContext text) : IDisposable
    {
        private readonly List<(BoxElement? Header, BoxElement? Footer)> _pages = [];
        private readonly float _width = setup.ContentSize.Width;
        private int _count;

        /// <summary>How many pages there are, which can be one more than the content fills.</summary>
        public int Count => _count;

        /// <summary>Splits the content, and again while the number of pages it comes to changes what the headers and footers
        /// take. A footer for the last page alone can make one page more, and the content then fit without that: the page
        /// stays, with the footer on it.</summary>
        public PagePlan Split(Element root, IRenderContext ctx, float scale)
        {
            if (!(_width > 0f && setup.ContentSize.Height > 0f))
                throw new InvalidOperationException($"The margins leave nothing of the page: {setup.ContentSize.Width} × {setup.ContentSize.Height}.");
            bool bare = setup.Header is null && setup.Footer is null;
            // Before it is known there are many: no page is the last.
            _count = 999;
            var tried = new List<int>();
            for (bool settled = false; ;)
            {
                var plan = new PagePlan(root, ctx, page => Room(page) / scale);
                int pages = plan.PageCount;
                if (bare || settled || _count == pages)
                {
                    _count = settled ? Math.Max(_count, pages) : pages;
                    return plan;
                }
                var rooms = new float[pages];
                for (int i = 0; i < pages; i++) rooms[i] = Room(i);
                Forget();
                // Round in a circle.
                settled = tried.Contains(pages) || tried.Count == 8;
                tried.Add(pages);
                _count = settled ? tried.Max() : pages;
                if (!settled && !rooms.Where((room, i) => Math.Abs(Room(i) - room) >= 0.1f).Any()) return plan;
                plan.Dispose();
            }
        }

        public float HeaderHeight(int page) => Of(page).Header?.Layout.Height ?? 0f;

        /// <summary>The height a page has for content.</summary>
        public float Room(int page)
        {
            var (header, footer) = Of(page);
            return setup.ContentSize.Height - (header?.Layout.Height ?? 0f) - (footer?.Layout.Height ?? 0f);
        }

        private (BoxElement? Header, BoxElement? Footer) Of(int page)
        {
            while (_pages.Count <= page)
            {
                var number = new PageNumber(_pages.Count + 1, Math.Max(_count, _pages.Count + 1));
                _pages.Add((Band(setup.Header?.Invoke(number)), Band(setup.Footer?.Invoke(number))));
            }
            return _pages[page];
        }

        private BoxElement? Band(Element? content)
        {
            if (content is null) return null;
            var band = Flex.Column().Width(_width);
            band.AddChild(content);
            LayOut(band, _width, theme, direction, text);
            return band;
        }

        public void Draw(IRenderContext ctx, int page)
        {
            var (header, footer) = Of(page);
            var margins = setup.Margins;
            if (header is not null) DrawAt(header, margins.Top);
            if (footer is not null) DrawAt(footer, setup.PageSize.Height - margins.Bottom - footer.Layout.Height);

            void DrawAt(Element band, float y)
            {
                ctx.PushTranslate(margins.Left, y);
                ElementRenderer.RenderTree(band, ctx);
                ctx.Pop();
            }
        }

        private void Forget()
        {
            foreach (var (header, footer) in _pages)
            {
                if (header is not null) header.RemoveChild(header.Children[0]);
                if (footer is not null) footer.RemoveChild(footer.Children[0]);
            }
            _pages.Clear();
        }

        public void Dispose() => Forget();
    }
}
