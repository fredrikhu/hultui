using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Text;
using SkiaSharp;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HultUI.Rendering.Skia;

public sealed class SkiaRenderContext : IRenderContext, IFadingImageContext, IDisposable
{
    private SKCanvas? _canvas;
    private readonly Stack<int> _saveStack = new();
    private TextPipeline? _pipeline;

    // Pooled Skia objects to avoid per-draw-call allocations. The canvas drawing
    // context (CanvasElement's callback surface) draws through the same pool — its
    // callback runs inside this context's render pass, and everything here is reset
    // before each use, so sharing is safe and keeps the pool in one place.
    private readonly SKPaint _pooledPaint = new();
    private readonly SKFont _pooledFont = new() { Subpixel = true };
    private readonly SKRoundRect _pooledRoundRect = new();
    private readonly SKPoint[] _pooledRadii = new SKPoint[4];
    // Built here, drawn and clipped through NativePath, which empties it: no wrapper per shape.
    private readonly SKPathBuilder _pooledPath = new();
    // Canvas text has always drawn SKTypeface.Default without subpixel positioning;
    // a dedicated font keeps those pixels identical rather than inheriting the text
    // renderer's settings.
    private readonly SKFont _pooledCanvasFont = new(SKTypeface.Default, 12f);
    // Reused by every offset→x range query below: a spanned line asks once per
    // span per pass, so a fresh list each time would be per-frame garbage.
    private readonly List<VisualRange> _rangeBuffer = new();
    private SkiaCanvasDrawingContext? _canvasContext;
    private bool _disposed;

    // Frames borrowed from IPixelImageSources during the frame being drawn. The
    // wrapper image references the source's bytes without copying, and Skia reads
    // them lazily — on the GPU backend the upload happens at flush, not at the draw
    // call — so the borrow is held until EndFrame has flushed and only then handed
    // back. A producer can therefore never overwrite, or free, bytes Skia has yet
    // to read.
    private readonly List<HeldFrame> _heldFrames = new();
    private readonly record struct HeldFrame(IPixelImageSource Source, PixelFrame Frame, SKImage Image);

    // On a GPU surface, the texture each pixel source's frame was last uploaded to, and the source's
    // Version then. A redraw that finds the version unchanged draws the texture and borrows nothing:
    // drawing the borrowed bytes instead uploaded the whole frame on every redraw, so a pointer
    // moving over a still remote desktop cost as much as one whose whole screen changed (a 4K
    // frame, about half a core). Kept only while drawn: one not drawn in a frame goes at its end,
    // with its reference to the source. Null on the raster surface, which reads the borrowed bytes
    // where they are and has nothing to upload.
    private GRContext? _gpu;
    private SkiaCardContext? _card;
    private readonly Dictionary<IPixelImageSource, Uploaded> _uploaded = new();
    private readonly record struct Uploaded(SKImage Image, long Version, PixelFormat Format, uint Frame);

    // The GL surface this context draws for, when it is one; the raster surface leaves
    // it null and IGpuImageSources then fall back to their pixel path. Wrapped
    // textures are kept per source and rebuilt only when the frame's texture, size or
    // orientation changes — a wrapper is a view, so its content follows the texture.
    private ISkiaExternalSurface? _glSurface;
    private readonly Dictionary<IGpuImageSource, (GpuFrame Frame, SKImage Image)> _wrappedTextures = new();

    /// <summary>
    /// Sources that will not draw again (<see cref="IExternalGLSurface.ReleaseFrameTarget"/>), from
    /// any thread: their wrappers go when the next frame begins. Kept, a wrapper's key held the
    /// source for the window's life, and the source its renderer and its pixel ring: a player
    /// disposed on the GL renderer stayed reachable, with every frame buffer its sink had written
    /// (plan 17 round 15: 230 KB a player with the fake backend's frame, ~20 KB with mpv).
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentQueue<IGpuImageSource> _releasedSources = new();

    /// <summary>The wrappers kept for GPU sources' own textures. For tests.</summary>
    internal int WrappedTextureCount => _wrappedTextures.Count;

    /// <summary><paramref name="source"/> will not draw again: its wrapper, if it has one, is
    /// disposed as the next frame begins. Any thread.</summary>
    internal void ReleaseGpuSource(IGpuImageSource source) => _releasedSources.Enqueue(source);

    internal SKPaint PooledPaint => _pooledPaint;
    internal SKPathBuilder PooledPath => _pooledPath;
    internal SKFont PooledCanvasFont => _pooledCanvasFont;

    // Cached positioned-blob per run of glyphs. Shaping itself is cached by
    // TextPipeline.MeasurementCache — this cache is only to skip the blob-builder
    // copy when the same run is drawn repeatedly (same frame, or across frames).
    // Keyed by what the run draws, not by the run: a paragraph laid out again after
    // an edit makes new runs for every line, the ones that did not change too.
    // The blobs are native handles (NativeTextBlob), each holding the one reference this
    // context gives up when the map lets it go or the context is disposed: an SKTextBlob
    // wrapper was 80 B per new blob.
    private readonly Dictionary<ShapedRun, KeptBlob> _runBlobCache = new(SameGlyphs.Instance);
    internal const int RunBlobCacheMaxSize = 2048;
    internal int CachedBlobCount => _runBlobCache.Count;

    // Every native blob this context made and gave up, for the tests that hold the two equal.
    internal long BlobsMade { get; private set; }
    internal long BlobsReleased { get; private set; }

    // ── What the blob maps keep ──
    //
    // Both maps (runs' blobs and stretches' sub-blobs) are bounded by RunBlobCacheMaxSize, and a
    // full map used to empty whole: a screen that needed more made every blob again on every frame
    // (plan 17, round 5: a dense-colour terminal 2,338 a frame at 1200×900 and 6,662 at
    // 1600×1000, a Chinese one 4,096 run blobs at 1080p; each a native copy of its glyphs, and on
    // a GPU surface a new blob ID whose vertex data Skia makes again). Now each blob carries the
    // frame that last drew it, and a full map lets go only of what neither this frame nor the
    // last drew. The next sweep waits until the map holds twice what the sweep kept, and at
    // least its bound: a screen whose two frames need fewer than half the bound keeps the map at
    // its bound, as before, and a big screen's first frame grows the map by doubling, with no
    // look at any entry while none is older than the last frame (a sweep on every new blob past
    // the bound was O(n²)). The map empties whole, as it did, when what two frames drew holds
    // more than MaxGlyphsKept glyphs.
    private struct KeptBlob(nint blob, int glyphs, uint frame, bool onBaseline)
    {
        public readonly nint Blob = blob;
        // The glyph count, its sign bit set when every glyph sits on the baseline (a y offset of
        // 0), so the blob may be drawn with its baseline on a whole device pixel (BaselineOnPixel).
        // In the count's sign rather than a field of its own: a bool made the entry 24 bytes, and
        // the maps' entries 8 more each (plan 17, round 7: scroll/jump 3.0 -> 3.7 KB a step).
        private readonly int _glyphs = onBaseline ? glyphs | int.MinValue : glyphs;
        public uint Frame = frame;
        public readonly int Glyphs => _glyphs & int.MaxValue;
        public readonly bool OnBaseline => _glyphs < 0;
    }

    // For each map: how many of its blobs this frame and the last drew, the glyphs it holds, and
    // the size at which it next sweeps.
    private struct BlobUse
    {
        public int DrawnNow, DrawnBefore, SweepAt;
        public long Glyphs;

        public static BlobUse Empty => new() { SweepAt = RunBlobCacheMaxSize };

        public void Touch(ref KeptBlob kept, uint frame)
        {
            if (kept.Frame == frame) return;
            if (kept.Frame == frame - 1) DrawnBefore--;
            DrawnNow++;
            kept.Frame = frame;
        }

        public void Added(int glyphs)
        {
            DrawnNow++;
            Glyphs += glyphs;
        }

        public void NextFrame()
        {
            DrawnBefore = DrawnNow;
            DrawnNow = 0;
        }
    }

    /// <summary>The most glyphs a blob map keeps in the blobs this frame and the last drew
    /// (about 2.6 MB of glyph ids and places, natively): two frames of a dense-colour terminal
    /// at 3840×2100 hold ~96,000. Past it a full map empties whole, as every full map did.</summary>
    internal const int MaxGlyphsKept = 1 << 18;

    private uint _frame;
    private BlobUse _runUse = BlobUse.Empty, _subUse = BlobUse.Empty;

    /// <summary>Entries the blob maps' sweeps looked at, for the tests that hold a sweep to
    /// maps that have something to let go.</summary>
    internal long SweptEntries { get; private set; }

    // Every new blob is built in this one builder: making the blob hands it over and leaves the
    // builder empty for the next. A builder per blob was 80 B more per new blob (216 -> 136),
    // and a scrolled list draws dozens of new rows a step.
    private readonly SKTextBlobBuilder _blobBuilder = new();

    public SkiaRenderContext()
    {
        NativeTextBlob.EnsureAvailable();
        NativePath.EnsureAvailable();
    }

    // Sub-blobs: the glyphs of one run that can ink one colour stretch of a spanned line (see
    // DrawRunPart). Keyed by the run itself, not its glyphs, so a lookup hashes nothing: a run
    // laid out again makes new ones, let go when the map sweeps. The map is made at its bound's
    // capacity with the first sub-blob (~90 KB, once per context that draws a spanned line), so
    // filling it allocates nothing more unless a screen needs more than half the bound.
    private readonly record struct SubRun(ShapedRun Run, int Start, int End);
    private Dictionary<SubRun, KeptBlob>? _subBlobCache;
    internal int CachedSubBlobCount => _subBlobCache?.Count ?? 0;

    /// <summary>Whether a colour stretch draws only the glyphs that can reach it. Off, each
    /// stretch draws its runs whole, as before: the reference the pixel tests hold it to.</summary>
    internal bool DrawsStretchesFromSubBlobs { get; set; } = true;

    /// <summary>Glyphs handed to Skia in text blobs and outlines, for the tests and probes that
    /// count them.</summary>
    internal long GlyphsDrawn { get; private set; }

    // How far each face's glyphs ink left and right of their origin, per unit of size: its
    // bounding box and a slack (InkExtentOf), or, where Skia marks the box as a guess, each run's
    // own glyphs (RunInkExtentOf), whose bounds the face keeps (GlyphInks); neither for a colour or
    // bitmap face.
    private readonly Dictionary<IResolvedFont, FaceInk> _inkExtents = new(ReferenceEqualityComparer.Instance);
    internal readonly record struct InkExtent(float Left, float Right);
    private readonly record struct FaceInk(InkExtent? Box, GlyphInks? Glyphs, float Slack);
    private readonly SKFont _boundsFont = new() { LinearMetrics = true };

    // The glyph bounds a run's extent is taken from are read from Skia in pieces of a fixed size,
    // into kept buffers.
    private const int BoundsPiece = 256;
    private ushort[]? _boundsGlyphs;
    private SKRect[]? _glyphBounds;

    /// <summary>Glyph bounds read from Skia for the faces whose box is a guess, and runs whose
    /// extent was taken from them, for the tests that hold each glyph to one read.</summary>
    internal long GlyphInksRead { get; private set; }
    internal long RunExtentsFromGlyphs { get; private set; }

    /// <summary>
    /// How far each glyph of a face whose box is a guess inks left and right of its origin at
    /// 2048, as Skia gives its bounds: read the first time a run holds the glyph, then kept for
    /// the face. A run's extent is the union of its glyphs', taken where a spanned line draws it.
    /// The runs' extents were kept per run instead, which kept every run drawn alive after the
    /// text caches had let it go (plan 17, round 5: 2.29 MB after a 20,000-line Cascadia document
    /// closed); a face holds at most its own glyphs, in pages of 256 made as they are first needed
    /// (2 KB each: Cascadia's ASCII is one).
    /// </summary>
    private sealed class GlyphInks
    {
        private const int PageBits = 8, PageSize = 1 << PageBits;
        private readonly InkExtent[]?[] _pages = new InkExtent[]?[(ushort.MaxValue + 1) >> PageBits];

        /// <summary>Not read yet; and read by the run asking now (so it asks once).</summary>
        public static readonly InkExtent Unread = new(float.NaN, float.NaN), Asked = new(float.NaN, 0f);

        /// <summary>The page holding <paramref name="glyph"/>, at the glyph's low byte: its left
        /// and right at 2048, or <see cref="Unread"/> or <see cref="Asked"/> (a NaN left). A glyph
        /// with no ink is +∞ to −∞ (it widens nothing), one whose bounds are not numbers −∞ to +∞
        /// (its run's extent then reaches everywhere, as it did when a bound not a number joined
        /// it): the table holds no NaN once a glyph is read.</summary>
        public InkExtent[] PageOf(ushort glyph)
        {
            ref var page = ref _pages[glyph >> PageBits];
            if (page is null)
            {
                page = new InkExtent[PageSize];
                page.AsSpan().Fill(Unread);
            }
            return page;
        }
    }

    // Per spanned line, for each run: whether its glyphs are in X order (0 not asked yet, 1 yes,
    // 2 no, 3 drawn whole: no extent is known) and its ink extent; and the margin in layout units
    // that covers two device pixels under the canvas matrix (NaN: stretches draw whole runs). And
    // the clip in the canvas's own space, outside which a stretch draws nothing.
    private byte[] _runXOrder = new byte[16];
    private InkExtent[] _runInk = new InkExtent[16];
    private float _stretchMargin;
    private SKRect _stretchClip;
    private static readonly SKRect Everywhere = new(float.NegativeInfinity, float.NegativeInfinity,
        float.PositiveInfinity, float.PositiveInfinity);

    // The same runs as glyph outlines, for TextAsOutlines.
    private readonly Dictionary<ShapedRun, SKPath?> _runPathCache = new(SameGlyphs.Instance);

    /// <summary>
    /// Two runs draw the same pixels when they hold the same glyphs at the same places, in the
    /// same face and size, whichever layout made them. Runs are matched by their text as well, and
    /// hashed by face, size and text: two runs whose glyphs follow from their text
    /// (<see cref="ShapedRun.GlyphsFollowText"/>: every run the word cache makes) hold the same
    /// glyphs when they hold the same text, so a pair of them is matched without reading a glyph;
    /// any other pair needs its glyphs equal too.
    ///
    /// <para>The glyphs were the key: hashed and compared on every lookup of a run new to the map,
    /// which, since a run of several words puts its glyph array together when first read, made
    /// that array only to find a blob made before. Every resize over wrapped or ellipsized text and
    /// every scroll that reveals it did (plan 17, round 6: 3,885 of the 4,599 glyphs a step of
    /// text/wrap put together, scroll/jump 10.5 KB a step). Runs of equal glyphs and other text now
    /// make a blob each; none of the perf suite's rows draws one.</para>
    /// </summary>
    private sealed class SameGlyphs : IEqualityComparer<ShapedRun>
    {
        public static readonly SameGlyphs Instance = new();

        public bool Equals(ShapedRun? a, ShapedRun? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a is null || b is null || !ReferenceEquals(a.Font, b.Font) || a.FontSize != b.FontSize
                || !string.Equals(a.Text, b.Text))
                return false;
            return (a.GlyphsFollowText && b.GlyphsFollowText)
                || ReferenceEquals(a.Glyphs, b.Glyphs) || a.Glyphs.AsSpan().SequenceEqual(b.Glyphs);
        }

        public int GetHashCode(ShapedRun run) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(run.Font), run.FontSize, run.Text);
    }

    // A run whose glyph array is not put together yet (most of the runs a resize or a scroll lays
    // out) is put together here for its new blob, not as an array of its own: the blob is all a
    // run drawn whole wants its glyphs for. Made with the first such blob and grown to the longest
    // run, up to MaxBlobGlyphsComposed; a longer run puts its own array together, as before.
    private GlyphPosition[]? _blobGlyphs;
    private const int MaxBlobGlyphsComposed = 4096;
    // The outlines TextAsOutlines draws; made when it is turned on.
    private GlyphOutlines? _glyphOutlines;
    private bool _textAsOutlines;

    /// <summary>
    /// Draws text as its glyphs' outlines through Skia's own path rasteriser, rather than
    /// through the platform's glyph scaler. DirectWrite on Windows and FreeType on Linux shade
    /// the same font file differently — thousands of pixels over a few lines, even unhinted.
    /// The outlines are read by HarfBuzz from the font file (<see cref="GlyphOutlines"/>), not
    /// by those two, whose outlines differ slightly too, so they come out byte for byte the same
    /// on every OS. Slower, and without hinting; for golden images, which have to match on every
    /// machine.
    /// </summary>
    /// <exception cref="EntryPointNotFoundException">Turned on with a HarfBuzz library that lacks
    /// the draw API.</exception>
    public bool TextAsOutlines
    {
        get => _textAsOutlines;
        set
        {
            if (value) _glyphOutlines ??= new GlyphOutlines();
            _textAsOutlines = value;
        }
    }

    /// <summary>
    /// <paramref name="text"/> in <paramref name="font"/> as one path of HarfBuzz-read outlines,
    /// its origin at (<paramref name="x"/>, <paramref name="y"/>): what
    /// <see cref="SKFont.GetTextPath(string, SKPoint)"/> makes, the glyphs placed where it places
    /// them, but the same on every OS. Only under <see cref="TextAsOutlines"/>.
    /// </summary>
    internal SKPath TextOutlinePath(SKFont font, string text, float x, float y)
    {
        var outlines = _glyphOutlines ?? throw new InvalidOperationException("TextAsOutlines is off.");
        var glyphs = font.GetGlyphs(text);
        var positions = font.GetGlyphPositions(text, new SKPoint(x, y));
        var typeface = font.Typeface ?? SKTypeface.Default;
        using var builder = new SKPathBuilder();
        for (int i = 0; i < glyphs.Length; i++)
            outlines.Add(builder, typeface, glyphs[i], font.Size, positions[i].X, positions[i].Y);
        return builder.Detach();
    }

    /// <summary>Set for a page of PDF: text is drawn by it, with its characters and each glyph once.</summary>
    internal PdfText? PdfText { get; init; }

    /// <summary>The face canvas-element text draws in, when not the platform's default — a
    /// pinned collection's, so that text is pinned too.</summary>
    internal SKTypeface? CanvasTypeface { get; set; }

    // The device scale of the frame being drawn. The canvas carries it as a transform, so
    // everything below works in layout units and never sees device pixels — except the border
    // snapping, which is entirely about where a band lands on the device grid.
    private float _scale = 1f;

    // The canvas's save count with only the surface's own saves on it; see SetCanvas.
    private int _baseSaveCount = 1;

    /// <param name="canvas">The canvas the next frame draws into.</param>
    /// <param name="baseSaveCount">Its save count with only the surface's own saves on it: 1 for a
    /// canvas as its SKSurface made it, 2 while the Vulkan surface clips an over-allocated target to
    /// the window. <see cref="BeginFrame"/> restores the canvas to it, so the surface's clip stays.</param>
    internal void SetCanvas(SKCanvas canvas, int baseSaveCount = 1)
    {
        _canvas = canvas;
        _baseSaveCount = baseSaveCount;
        _deviceMatrixKnown = false;
    }
    internal void SetGLSurface(ISkiaExternalSurface surface) => _glSurface = surface;
    /// <summary>The GPU context the surface draws with: pixel frames are uploaded to it once per version.</summary>
    internal void SetGpuContext(GRContext context) => _gpu = context;
    /// <summary>As <see cref="SetGpuContext"/>, for a surface on a host's device.</summary>
    internal void SetCard(SkiaCardContext context) => (_gpu, _card) = (context.Skia, context);
    internal void SetPipeline(TextPipeline pipeline) => _pipeline = pipeline;
    internal SKCanvas Canvas => _canvas ?? throw new InvalidOperationException("No canvas set. Call BeginFrame first.");

    /// <summary>Counts frames begun: what a canvas path's native copy is kept against.</summary>
    internal uint FrameNumber => _frame;

    public void BeginFrame(float width, float height, float scaleFactor, Color? clearColor = null)
    {
        _scale = scaleFactor > 0f ? scaleFactor : 1f;
        // A new frame for the blob maps: what the last one drew is kept when they sweep.
        _frame++;
        _runUse.NextFrame();
        _subUse.NextFrame();
        // Nothing should be held here; a frame that threw between a draw and its
        // EndFrame would have leaked its borrows into this one.
        ReleaseHeldFrames();
        while (_releasedSources.TryDequeue(out var released)) ForgetGpuSource(released);
        // Nor should a push: a clip or layer left by a frame that threw would hold every later
        // frame, its clear included, inside it. Back to the count the surface handed the canvas
        // over at, not to 1: restored to 1, a Vulkan drag frame lost the clip to the window its
        // surface had just set, and cleared and drew out to the allocated edge (plan 17, round 8:
        // ClipBounds 1601×1068 layout px for an 800×533 window). Once a frame, not once a push.
        _saveStack.Clear();
        Canvas.RestoreToCount(_baseSaveCount);
        Canvas.ResetMatrix();
        Canvas.Scale(scaleFactor);
        _deviceMatrixKnown = false;
        var clear = clearColor is { } c ? ToSkColor(c) : SKColors.Transparent;
        if (PdfText is null) Canvas.Clear(clear);
        // A page starts out empty, and a PDF has no clearing: a transparent clear would fill it black.
        else if (clear.Alpha > 0) Canvas.DrawColor(clear, SKBlendMode.SrcOver);
    }

    public void EndFrame()
    {
        _card?.Forget();
        Canvas.Flush();
        ReleaseHeldFrames();
        // Every frame draws the whole tree, so a source not drawn in this one has left the screen.
        foreach (var (source, uploaded) in _uploaded)
        {
            if (uploaded.Frame == _frame) continue;
            uploaded.Image.Dispose();
            _uploaded.Remove(source);
        }
    }

    private void ReleaseHeldFrames()
    {
        if (_heldFrames.Count == 0) return;
        foreach (var held in _heldFrames)
        {
            held.Image.Dispose();
            held.Source.Release(held.Frame);
        }
        _heldFrames.Clear();
    }

    public void DrawRect(Rect rect, Color fill)
    {
        if (fill.A == 0) return;
        _pooledPaint.Reset();
        _pooledPaint.Color = ToSkColor(fill);
        // Snapped: these are carets, selection bands and dividers, and every one of them is a
        // hard-edged shape that reads as blurry when it lands between pixels.
        Canvas.DrawRect(ToSkRect(SnapFill(rect)), _pooledPaint);
    }

    public void DrawBoxShadow(Rect box, CornerRadius radius, BoxShadow shadow)
    {
        if (shadow.Color.A == 0) return;

        // Grow (or shrink) by spread, then offset. Blur is expressed as a diameter;
        // Skia's mask filter takes a sigma, ~half the blur radius.
        var rect = new Rect(
            box.X - shadow.Spread + shadow.OffsetX,
            box.Y - shadow.Spread + shadow.OffsetY,
            box.Width + shadow.Spread * 2f,
            box.Height + shadow.Spread * 2f);

        var blur = shadow.Blur > 0f ? BlurFilter(shadow.Blur * 0.5f) : null;

        _pooledPaint.Reset();
        _pooledPaint.Color = ToSkColor(shadow.Color);
        _pooledPaint.IsAntialias = true;
        _pooledPaint.MaskFilter = blur;

        var skRect = ToSkRect(rect);
        if (radius.IsZero)
            Canvas.DrawRect(skRect, _pooledPaint);
        else
            Canvas.DrawRoundRect(ToSkRoundRect(skRect, InflateRadius(radius, shadow.Spread)), _pooledPaint);

        // Detach the blur so the pooled paint never holds a filter the cache may dispose.
        _pooledPaint.MaskFilter = null;
    }

    // ── Effect objects ──
    //
    // A blur, a gradient and a dash are native objects with a managed wrapper each: made and
    // disposed per draw they cost 104 B a shadow, 168 B a gradient and 136 B a dashed or dotted
    // border (its interval array and the wrapper), on every frame they are on screen (a popover's
    // or a dialog's shadow, the scrims over a picture, a drop target's dashed outline). They are
    // kept instead: filters by sigma, shaders by what they draw, dashes by style and width. The
    // maps are bounded and emptied whole when full, like the blob cache; a draw detaches what it
    // used, so emptying never frees an object a paint still holds, and Skia keeps its own
    // reference to anything a pending draw needs.

    private readonly Dictionary<float, SKMaskFilter?> _blurFilters = new();
    internal const int BlurFilterCacheMaxSize = 32;

    // Keyed by the snapped stroke width the intervals are made from: whole device pixels
    // (SnapWidth), so a screen has a few. Made per draw, eight dashed borders were all of the
    // Graphite spike's mixed scene's 1,092 B a frame on Ganesh (MixedDrawAllocationTests).
    private readonly Dictionary<(BorderStyle Style, float Width), SKPathEffect> _dashEffects = new();
    internal const int DashEffectCacheMaxSize = 32;
    internal int CachedDashEffectCount => _dashEffects.Count;

    // Keyed by content, not by the Gradient: an app that builds its gradient in Build hands an
    // equal new one on every rebuild. Keyed by the snapped box's size, not its place: the shader
    // spans the box where one of that size was first drawn, and a box drawn anywhere else is drawn
    // there with the canvas moved by the difference. Keyed by place, Junction History's "Details"
    // affordance, which follows the focused row, made a new shader (about 350 B and a native one)
    // on every key onto a row not visited yet. A box that stays where it was first drawn draws
    // through no move at all: at a fractional scale a shader made at (0, 0) and moved rounds a
    // few gradient pixels one level away from one made in place (Aperture's hero scrims at 1.5).
    // A scrolled box does not move (scrolling translates the canvas).
    private readonly Dictionary<GradientKey, KeptGradient> _gradientShaders = new(GradientKeyComparer.Instance);
    internal const int GradientShaderCacheMaxSize = 256;

    internal int CachedBlurFilterCount => _blurFilters.Count;
    internal int CachedGradientShaderCount => _gradientShaders.Count;

    private SKMaskFilter? BlurFilter(float sigma)
    {
        if (_blurFilters.TryGetValue(sigma, out var filter))
            return filter;
        if (_blurFilters.Count >= BlurFilterCacheMaxSize)
            ClearBlurFilters();
        filter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
        _blurFilters[sigma] = filter;
        return filter;
    }

    private void ClearBlurFilters()
    {
        foreach (var filter in _blurFilters.Values)
            filter?.Dispose();
        _blurFilters.Clear();
    }

    private void ClearGradientShaders()
    {
        foreach (var kept in _gradientShaders.Values)
            kept.Shader?.Dispose();
        _gradientShaders.Clear();
    }

    /// <summary>A kept gradient shader and the top left of the box it spans.</summary>
    private readonly struct KeptGradient(SKShader? shader, float x, float y)
    {
        public readonly SKShader? Shader = shader;
        public readonly float X = x;
        public readonly float Y = y;
    }

    /// <summary>The dash a border of <paramref name="style"/> strokes with at
    /// <paramref name="width"/>, kept; null for a solid one.</summary>
    private SKPathEffect? DashEffect(BorderStyle style, float width)
    {
        if (style is not (BorderStyle.Dashed or BorderStyle.Dotted))
            return null;
        if (_dashEffects.TryGetValue((style, width), out var dash))
            return dash;
        if (_dashEffects.Count >= DashEffectCacheMaxSize)
            ClearDashEffects();
        dash = style == BorderStyle.Dashed
            ? SKPathEffect.CreateDash([width * 3f, width * 2f], 0f)
            : SKPathEffect.CreateDash([width * 0.1f, width * 2f], 0f);
        _dashEffects[(style, width)] = dash;
        return dash;
    }

    private void ClearDashEffects()
    {
        foreach (var dash in _dashEffects.Values)
            dash.Dispose();
        _dashEffects.Clear();
        foreach (var dash in _patternDashes.Values)
            dash?.Dispose();
        _patternDashes.Clear();
    }

    // A canvas stroke's dash pattern (StrokeStyle.Dashes), kept by its values and offset: a style
    // made afresh with an equal pattern finds the effect made before. The stored key holds a copy
    // of the values, so an array the app changes later cannot change a key inside the map. Null is
    // kept too, for a pattern SVG draws solid.
    private readonly Dictionary<DashPatternKey, SKPathEffect?> _patternDashes = new(DashPatternKeyComparer.Instance);
    internal int CachedDashPatternCount => _patternDashes.Count;

    /// <summary>The dash a canvas stroke of <paramref name="dashes"/> from
    /// <paramref name="offset"/> strokes with, kept; null for a pattern SVG draws solid: a negative
    /// length, or none above zero. An odd count is repeated to make it even, as in SVG.</summary>
    internal SKPathEffect? DashEffect(float[] dashes, float offset)
    {
        if (_patternDashes.TryGetValue(new DashPatternKey(dashes, offset), out var dash))
            return dash;
        if (_patternDashes.Count >= DashEffectCacheMaxSize)
            ClearDashEffects();

        bool solid = dashes.Length == 0;
        float sum = 0f;
        foreach (float d in dashes)
        {
            if (d < 0f || !float.IsFinite(d)) solid = true;
            sum += d;
        }
        if (!(sum > 0f)) solid = true;
        if (!solid)
        {
            var intervals = dashes.Length % 2 == 0 ? (float[])dashes.Clone() : [.. dashes, .. dashes];
            dash = SKPathEffect.CreateDash(intervals, float.IsFinite(offset) ? offset : 0f);
        }
        _patternDashes[new DashPatternKey((float[])dashes.Clone(), offset)] = dash;
        return dash;
    }

    private readonly struct DashPatternKey(float[] dashes, float offset)
    {
        public readonly float[] Dashes = dashes;
        public readonly float Offset = offset;
    }

    private sealed class DashPatternKeyComparer : IEqualityComparer<DashPatternKey>
    {
        public static readonly DashPatternKeyComparer Instance = new();

        public bool Equals(DashPatternKey a, DashPatternKey b) =>
            a.Offset.Equals(b.Offset) && a.Dashes.AsSpan().SequenceEqual(b.Dashes);

        public int GetHashCode(DashPatternKey key)
        {
            var hash = new HashCode();
            hash.Add(key.Offset);
            foreach (float d in key.Dashes) hash.Add(d);
            return hash.ToHashCode();
        }
    }

    // Gradient shaders made over a box where the box is, for fills that cannot be drawn somewhere
    // else and moved into place: a canvas path. Kept by the gradient, the box's size and its
    // position; the shaders in _gradientShaders, made wherever a box of that size was first
    // drawn, serve the boxes that happen to sit there.
    private readonly Dictionary<(GradientKey Key, float X, float Y), SKShader> _placedGradientShaders =
        new(PlacedGradientKeyComparer.Instance);

    /// <summary>A kept shader for <paramref name="gradient"/> spanning <paramref name="box"/>
    /// exactly where it is.</summary>
    internal SKShader? PlacedGradientShader(Gradient gradient, Rect box)
    {
        if (gradient.Stops.Count == 0) return null;
        var kept = GradientShader(gradient, box);
        if (kept.X == box.X && kept.Y == box.Y) return kept.Shader;

        var lookup = (new GradientKey(gradient.Kind, gradient.AngleDegrees, gradient.Stops, box.Width, box.Height), box.X, box.Y);
        if (_placedGradientShaders.TryGetValue(lookup, out var shader)) return shader;
        if (_placedGradientShaders.Count >= GradientShaderCacheMaxSize) ClearPlacedGradientShaders();

        shader = NewGradientShader(gradient, box, out var copy);
        _placedGradientShaders[(new GradientKey(gradient.Kind, gradient.AngleDegrees, copy, box.Width, box.Height), box.X, box.Y)] = shader;
        return shader;
    }

    /// <summary>A kept shader for <paramref name="gradient"/> over a box of
    /// <paramref name="box"/>'s size, and where it was made: the box is drawn there, with the
    /// canvas moved by the difference (as <see cref="DrawGradientRect"/> does).</summary>
    internal (SKShader? Shader, float X, float Y) MovableGradientShader(Gradient gradient, Rect box)
    {
        if (gradient.Stops.Count == 0) return (null, box.X, box.Y);
        var kept = GradientShader(gradient, box);
        return (kept.Shader, kept.X, kept.Y);
    }

    private void ClearPlacedGradientShaders()
    {
        foreach (var shader in _placedGradientShaders.Values)
            shader.Dispose();
        _placedGradientShaders.Clear();
    }

    private sealed class PlacedGradientKeyComparer : IEqualityComparer<(GradientKey Key, float X, float Y)>
    {
        public static readonly PlacedGradientKeyComparer Instance = new();

        public bool Equals((GradientKey Key, float X, float Y) a, (GradientKey Key, float X, float Y) b) =>
            a.X.Equals(b.X) && a.Y.Equals(b.Y) && GradientKeyComparer.Instance.Equals(a.Key, b.Key);

        public int GetHashCode((GradientKey Key, float X, float Y) key) =>
            HashCode.Combine(GradientKeyComparer.Instance.GetHashCode(key.Key), key.X, key.Y);
    }

    /// <summary>What a gradient shader draws: the gradient's kind, angle and stops over a box of a
    /// size, wherever the box is. A stored key holds a copy of the stops, so a stop array the app
    /// changes later cannot change a key inside the map.</summary>
    private readonly struct GradientKey(GradientKind kind, float angle, IReadOnlyList<GradientStop> stops,
        float width, float height)
    {
        public readonly GradientKind Kind = kind;
        public readonly float Angle = angle;
        public readonly IReadOnlyList<GradientStop> Stops = stops;
        public readonly float Width = width;
        public readonly float Height = height;
    }

    private sealed class GradientKeyComparer : IEqualityComparer<GradientKey>
    {
        public static readonly GradientKeyComparer Instance = new();

        public bool Equals(GradientKey a, GradientKey b)
        {
            if (a.Kind != b.Kind || !a.Angle.Equals(b.Angle) || !a.Width.Equals(b.Width)
                || !a.Height.Equals(b.Height) || a.Stops.Count != b.Stops.Count)
                return false;
            for (int i = 0; i < a.Stops.Count; i++)
                if (!a.Stops[i].Equals(b.Stops[i]))
                    return false;
            return true;
        }

        public int GetHashCode(GradientKey key)
        {
            var hash = new HashCode();
            hash.Add((int)key.Kind);
            hash.Add(key.Angle);
            hash.Add(key.Width);
            hash.Add(key.Height);
            for (int i = 0; i < key.Stops.Count; i++)
                hash.Add(key.Stops[i]);
            return hash.ToHashCode();
        }
    }

    private static CornerRadius InflateRadius(CornerRadius r, float d) => new(
        Math.Max(0f, r.TopLeft + d),
        Math.Max(0f, r.TopRight + d),
        Math.Max(0f, r.BottomRight + d),
        Math.Max(0f, r.BottomLeft + d));

    public void DrawGradientRect(Rect rect, CornerRadius radius, Gradient gradient)
    {
        var stops = gradient.Stops;
        if (stops.Count == 0) return;

        // Same grid as a solid background, or a gradient-filled box and a solid one beside it
        // would sit half a pixel apart.
        rect = SnapBox(rect);
        var kept = GradientShader(gradient, rect);

        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        _pooledPaint.Shader = kept.Shader;

        // The box is drawn where the shader spans it, with the canvas moved to the box's own place
        // when that is somewhere else.
        bool moved = kept.X != rect.X || kept.Y != rect.Y;
        var skRect = ToSkRect(moved ? new Rect(kept.X, kept.Y, rect.Width, rect.Height) : rect);
        if (moved)
        {
            Canvas.Save();
            Canvas.Translate(rect.X - kept.X, rect.Y - kept.Y);
        }
        if (radius.IsZero)
            Canvas.DrawRect(skRect, _pooledPaint);
        else
            Canvas.DrawRoundRect(ToSkRoundRect(skRect, radius), _pooledPaint);
        if (moved)
            Canvas.Restore();

        // Detach so the pooled paint never holds a shader the cache may dispose.
        _pooledPaint.Shader = null;
    }

    /// <summary>The kept shader for <paramref name="gradient"/> over a box of
    /// <paramref name="box"/>'s size, made over <paramref name="box"/> itself when there is none.</summary>
    private KeptGradient GradientShader(Gradient gradient, Rect box)
    {
        var stops = gradient.Stops;
        if (_gradientShaders.TryGetValue(new GradientKey(gradient.Kind, gradient.AngleDegrees, stops,
                box.Width, box.Height), out var cached))
            return cached;

        var shader = NewGradientShader(gradient, box, out var copy);
        if (_gradientShaders.Count >= GradientShaderCacheMaxSize)
            ClearGradientShaders();
        var kept = new KeptGradient(shader, box.X, box.Y);
        _gradientShaders[new GradientKey(gradient.Kind, gradient.AngleDegrees, copy, box.Width, box.Height)] = kept;
        return kept;
    }

    /// <summary>A new shader for <paramref name="gradient"/> spanning <paramref name="box"/>, and a
    /// copy of its stops for the key it is kept under.</summary>
    private static SKShader NewGradientShader(Gradient gradient, Rect box, out GradientStop[] copy)
    {
        var stops = gradient.Stops;
        var colors = new SKColor[stops.Count];
        var positions = new float[stops.Count];
        copy = new GradientStop[stops.Count];
        for (int i = 0; i < stops.Count; i++)
        {
            copy[i] = stops[i];
            colors[i] = ToSkColor(stops[i].Color);
            positions[i] = stops[i].Offset;
        }

        var skRect = ToSkRect(box);
        float cx = skRect.MidX, cy = skRect.MidY;
        return gradient.Kind == GradientKind.Linear
            ? CreateLinearShader(gradient.AngleDegrees, skRect, colors, positions)
            : SKShader.CreateRadialGradient(
                new SKPoint(cx, cy),
                MathF.Sqrt(skRect.Width * skRect.Width + skRect.Height * skRect.Height) * 0.5f,
                colors, positions, SKShaderTileMode.Clamp);
    }

    // Builds a linear-gradient shader whose axis spans the rect edge-to-edge along
    // the given angle (0 = left→right, 90 = top→bottom, clockwise).
    private static SKShader CreateLinearShader(float angleDegrees, SKRect rect, SKColor[] colors, float[] positions)
    {
        float rad = angleDegrees * (MathF.PI / 180f);
        float dx = MathF.Cos(rad), dy = MathF.Sin(rad);
        float cx = rect.MidX, cy = rect.MidY;
        // Projection of the half-extents onto the axis makes the gradient reach the
        // far edges rather than stopping at the centre.
        float half = MathF.Abs(dx) * (rect.Width * 0.5f) + MathF.Abs(dy) * (rect.Height * 0.5f);
        var start = new SKPoint(cx - dx * half, cy - dy * half);
        var end = new SKPoint(cx + dx * half, cy + dy * half);
        return SKShader.CreateLinearGradient(start, end, colors, positions, SKShaderTileMode.Clamp);
    }

    /// <summary>A corner radius pulled in by <paramref name="by"/>, so a stroke inset into the
    /// box keeps its arcs concentric with the box's own instead of bulging.</summary>
    private static CornerRadius Deflate(CornerRadius r, float by) => new(
        MathF.Max(0f, r.TopLeft - by),
        MathF.Max(0f, r.TopRight - by),
        MathF.Max(0f, r.BottomRight - by),
        MathF.Max(0f, r.BottomLeft - by));

    // ── Pixel snapping ───────────────────────────────────────────────────────────────────
    //
    // A stroke centred on a box edge straddles it: at 100% a 1px border came out as two
    // half-covered pixels, and at 150% as two at three-quarters. Nothing was ever crisp, and
    // half the width spilled outside the border box. WinUI paints two fully-covered pixels at
    // 150% and nothing either side, which is what these put back.
    //
    // The rule is CSS's, and the order matters: snap the *edges* onto the device grid, then take
    // the width from the snapped edges — never round position and size independently. Two boxes
    // that share a coordinate snap it to the same pixel, so a gap cannot open between things
    // that were flush. Rounding them apart is the classic way to get a one-pixel seam.
    //
    // Only borders are snapped, plus the box a border is drawn on so the two agree. Arcs are
    // left alone: snapping a curve steps it, and WinUI antialiases its corners too.

    /// <summary>A layout coordinate moved onto the nearest device pixel boundary.</summary>
    private float SnapCoord(float dip) => MathF.Round(dip * _scale, MidpointRounding.AwayFromZero) / _scale;

    /// <summary>A border width in whole device pixels. Never rounds a border away entirely —
    /// a hairline asked for at all stays visible, the way CSS keeps a 0.5px border at 1x.</summary>
    private float SnapWidth(float dip) => dip <= 0f
        ? 0f
        : MathF.Max(1f, MathF.Round(dip * _scale, MidpointRounding.AwayFromZero)) / _scale;

    /// <summary>The box with every edge on the grid. Because the edges land first, a width
    /// measured from them comes out the same on all four sides.</summary>
    private Rect SnapBox(Rect box)
    {
        float l = SnapCoord(box.X), t = SnapCoord(box.Y);
        float r = SnapCoord(box.X + box.Width), b = SnapCoord(box.Y + box.Height);
        return new Rect(l, t, MathF.Max(0f, r - l), MathF.Max(0f, b - t));
    }

    private Thickness SnapThickness(Thickness w) =>
        new(SnapWidth(w.Top), SnapWidth(w.Right), SnapWidth(w.Bottom), SnapWidth(w.Left));

    /// <summary>
    /// A filled rect on the grid. Same edge-first rule as <see cref="SnapBox"/>, plus the clamp
    /// that keeps a thin one visible: two edges of a sub-pixel rect can round to the same device
    /// pixel and collapse it to nothing, which for a caret or a divider is a worse bug than the
    /// softness being fixed. A rect that was already empty stays empty — an unselected range
    /// must not turn into a one-pixel smear.
    /// </summary>
    private Rect SnapFill(Rect r)
    {
        float l = SnapCoord(r.X), t = SnapCoord(r.Y);
        float w = r.Width <= 0f ? 0f : MathF.Max(1f / _scale, SnapCoord(r.X + r.Width) - l);
        float h = r.Height <= 0f ? 0f : MathF.Max(1f / _scale, SnapCoord(r.Y + r.Height) - t);
        return new Rect(l, t, w, h);
    }

    public void DrawBorder(Rect box, CornerRadius radius, Color color, Thickness w, BorderStyle style)
    {
        if (color.A == 0) return;

        box = SnapBox(box);
        w = SnapThickness(w);

        bool uniform = w.Top == w.Right && w.Right == w.Bottom && w.Bottom == w.Left;
        var skColor = ToSkColor(color);

        if (!uniform)
        {
            float x = box.X, y = box.Y, bw = box.Width, bh = box.Height;

            if (radius.IsZero)
            {
                // Square box: paint each edge as a rect inside the border box, so a
                // single-sided or asymmetric border renders exactly (no averaging).
                _pooledPaint.Reset();
                _pooledPaint.Color = skColor;
                _pooledPaint.IsAntialias = true;
                if (w.Top > 0) Canvas.DrawRect(SKRect.Create(x, y, bw, w.Top), _pooledPaint);
                if (w.Bottom > 0) Canvas.DrawRect(SKRect.Create(x, y + bh - w.Bottom, bw, w.Bottom), _pooledPaint);
                if (w.Left > 0) Canvas.DrawRect(SKRect.Create(x, y, w.Left, bh), _pooledPaint);
                if (w.Right > 0) Canvas.DrawRect(SKRect.Create(x + bw - w.Right, y, w.Right, bh), _pooledPaint);
                return;
            }

            // Rounded box: the rects above would cut straight across the corner arcs and leave
            // square ends sticking out of a rounded control. Stroke the real outline instead,
            // clipped to one region at a time.
            //
            // Two kinds of region, and both are needed. An edge's band covers its straight run.
            // A corner's arc lies inside neither adjacent band — it bulges away from both — so
            // each side also draws its half of the corners it touches, split on the corner box's
            // diagonal the way CSS splits them. Without the corner halves a border between two
            // present sides simply stops at the curve and starts again after it, which is what
            // the sample's content frame looked like: a rounded panel with a border that gave up
            // at the corner.
            float tl = radius.TopLeft, tr = radius.TopRight;
            float br = radius.BottomRight, bl = radius.BottomLeft;

            if (w.Top > 0)
            {
                StrokeClipped(SKRect.Create(x, y, bw, w.Top), w.Top);
                StrokeCorner(x, y, x + tl, y, x + tl, y + tl, w.Top);
                StrokeCorner(x + bw, y, x + bw - tr, y, x + bw - tr, y + tr, w.Top);
            }
            if (w.Bottom > 0)
            {
                StrokeClipped(SKRect.Create(x, y + bh - w.Bottom, bw, w.Bottom), w.Bottom);
                StrokeCorner(x, y + bh, x + bl, y + bh, x + bl, y + bh - bl, w.Bottom);
                StrokeCorner(x + bw, y + bh, x + bw - br, y + bh, x + bw - br, y + bh - br, w.Bottom);
            }
            if (w.Left > 0)
            {
                StrokeClipped(SKRect.Create(x, y, w.Left, bh), w.Left);
                StrokeCorner(x, y, x, y + tl, x + tl, y + tl, w.Left);
                StrokeCorner(x, y + bh, x, y + bh - bl, x + bl, y + bh - bl, w.Left);
            }
            if (w.Right > 0)
            {
                StrokeClipped(SKRect.Create(x + bw - w.Right, y, w.Right, bh), w.Right);
                StrokeCorner(x + bw, y, x + bw, y + tr, x + bw - tr, y + tr, w.Right);
                StrokeCorner(x + bw, y + bh, x + bw, y + bh - br, x + bw - br, y + bh - br, w.Right);
            }
            return;

            // The outline, inset by half the stroke so it lands inside the border box — matching
            // where the square-corner path puts its bars, so switching a control to a rounded
            // corner does not also move its border half a pixel outwards.
            void Stroke(float width)
            {
                float half = width / 2f;
                var path = ToSkRect(new Rect(
                    box.X + half, box.Y + half, box.Width - width, box.Height - width));

                _pooledPaint.Reset();
                _pooledPaint.Color = skColor;
                _pooledPaint.IsAntialias = true;
                _pooledPaint.IsStroke = true;
                _pooledPaint.StrokeWidth = width;
                Canvas.DrawRoundRect(ToSkRoundRect(path, Deflate(radius, half)), _pooledPaint);
            }

            void StrokeClipped(SKRect clip, float width)
            {
                Canvas.Save();
                Canvas.ClipRect(clip);
                Stroke(width);
                Canvas.Restore();
            }

            // One side's half of one corner: the triangle from the box's outer corner, along
            // this side's edge to where the arc begins, and back along the diagonal.
            void StrokeCorner(float ax, float ay, float bx, float by, float cx, float cy, float width)
            {
                if (Math.Abs(bx - ax) < 0.01f && Math.Abs(by - ay) < 0.01f) return;   // no radius here

                // The pooled path: the clip copies it, and Stroke draws a round rect, not a path.
                var tri = _pooledPath;
                tri.Reset();
                tri.MoveTo(ax, ay);
                tri.LineTo(bx, by);
                tri.LineTo(cx, cy);
                tri.Close();

                Canvas.Save();
                NativePath.Clip(Canvas, tri, SKClipOperation.Intersect, antialias: true);
                Stroke(width);
                Canvas.Restore();
            }
        }

        // Uniform width: stroke the outline inset by half the width, so the band lands inside
        // the border box on whole device pixels rather than straddling the edge.
        float sw = w.Top;
        if (sw <= 0) return;

        _pooledPaint.Reset();
        _pooledPaint.Color = skColor;
        _pooledPaint.IsStroke = true;
        _pooledPaint.StrokeWidth = sw;
        _pooledPaint.IsAntialias = true;
        if (style == BorderStyle.Dotted)
            _pooledPaint.StrokeCap = SKStrokeCap.Round;

        _pooledPaint.PathEffect = DashEffect(style, sw);

        float half = sw / 2f;
        var skRect = ToSkRect(new Rect(box.X + half, box.Y + half, box.Width - sw, box.Height - sw));
        if (radius.IsZero)
            Canvas.DrawRect(skRect, _pooledPaint);
        else
            Canvas.DrawRoundRect(ToSkRoundRect(skRect, Deflate(radius, half)), _pooledPaint);

        // Detach so the pooled paint never holds a dash the cache may dispose.
        _pooledPaint.PathEffect = null;
    }

    public void DrawRoundedRect(Rect rect, CornerRadius radius, Color fill, Color stroke, Thickness strokeWidth)
    {
        bool stroked = stroke.A > 0 && (strokeWidth.Top > 0 || strokeWidth.Right > 0
                                        || strokeWidth.Bottom > 0 || strokeWidth.Left > 0);
        // The box snaps whether or not it carries a border, so a background lands on the grid
        // like everything else — and, because two boxes sharing a coordinate snap it to the same
        // pixel, adjacent fills stay flush instead of showing a seam between them.
        rect = SnapBox(rect);
        if (stroked)
            strokeWidth = SnapThickness(strokeWidth);

        var skRect = ToSkRect(rect);

        if (fill.A > 0)
        {
            _pooledPaint.Reset();
            _pooledPaint.Color = ToSkColor(fill);
            _pooledPaint.IsAntialias = true;

            // Pull the fill back under the border rather than out to the same edge. Two
            // antialiased curves on one boundary do not compose into a clean line — they blend,
            // and on a rounded box the fill showed *through* the border at the corners while the
            // straight runs stayed clean. Half the border width is enough: the fill's soft edge
            // then falls in the middle of the band and the border covers it outright. Half rather
            // than the whole width so the fill still runs under most of the border, which is what
            // a translucent border composites against.
            var fillRect = skRect;
            var fillRadius = radius;
            if (stroked)
            {
                float inset = (strokeWidth.Top + strokeWidth.Right + strokeWidth.Bottom + strokeWidth.Left) / 8f;
                fillRect = ToSkRect(new Rect(rect.X + inset, rect.Y + inset,
                    MathF.Max(0f, rect.Width - inset * 2f), MathF.Max(0f, rect.Height - inset * 2f)));
                fillRadius = Deflate(radius, inset);
            }

            if (fillRadius.IsZero)
                Canvas.DrawRect(fillRect, _pooledPaint);
            else
                Canvas.DrawRoundRect(ToSkRoundRect(fillRect, fillRadius), _pooledPaint);
        }

        if (stroked)
        {
            // Use average stroke width for now (uniform border)
            float avgStroke = (strokeWidth.Top + strokeWidth.Right + strokeWidth.Bottom + strokeWidth.Left) / 4f;
            _pooledPaint.Reset();
            _pooledPaint.Color = ToSkColor(stroke);
            _pooledPaint.IsStroke = true;
            _pooledPaint.StrokeWidth = avgStroke;
            _pooledPaint.IsAntialias = true;

            // Inset by half the width: a stroke is centred on the path it follows, so stroking
            // the box's own outline would put half the band outside the border box.
            float half = avgStroke / 2f;
            var band = ToSkRect(new Rect(rect.X + half, rect.Y + half,
                MathF.Max(0f, rect.Width - avgStroke), MathF.Max(0f, rect.Height - avgStroke)));
            if (radius.IsZero)
                Canvas.DrawRect(band, _pooledPaint);
            else
                Canvas.DrawRoundRect(ToSkRoundRect(band, Deflate(radius, half)), _pooledPaint);
        }
    }

    public void DrawText(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow, int? maxLines)
    {
        if (string.IsNullOrEmpty(text) || _pipeline is null) return;

        var layout = _pipeline.Layout(text, style, bounds.Width, maxLines, overflow);
        _pooledPaint.Reset();
        _pooledPaint.Color = ToSkColor(style.TextColor);
        _pooledPaint.IsAntialias = true;

        // Start/End follow the direction the text actually resolved to, which for
        // TextDirection.Auto is only known now that it has been laid out.
        float alignFactor = TextAlignment.Factor(style.TextAlign, layout.IsRtlParagraph, style.LayoutDirection);

        // Indexed, here and in every text draw below: Lines and Runs are interfaces, and a
        // foreach over one boxes its enumerator — 72 B per label per frame, on every frame.
        var lines = layout.Lines;
        // Lines wholly above or below the clip draw nothing, as in DrawParagraph: a plain label in
        // a scroll view can run far past its viewport. A label of one line reads no clip.
        bool cull = lines.Count > 1 && CullsTextLines;
        var clip = cull ? Canvas.LocalClipBounds : default;
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            // The clip first: reading a line's runs makes them, and these lines draw nothing.
            if (cull && LineOutsideClip(bounds.Y + line.OffsetY, line.Height, clip)) continue;
            // Shift the line horizontally for center/right alignment. The layout
            // itself is width-independent (and shared from cache), so alignment is
            // applied here at draw time against the actual box width.
            float alignOffset = alignFactor > 0f && bounds.Width > line.Width
                ? (bounds.Width - line.Width) * alignFactor
                : 0f;
            float baseX = bounds.X + alignOffset;
            float lineY = bounds.Y + line.OffsetY + line.Ascent;

            PdfText?.StartLine(text, line);
            DrawRuns(line, baseX, lineY);

            if (style.Decoration != TextDecoration.None)
                DrawTextDecoration(style, baseX, lineY, line);
        }
    }

    // Every run of one line at its baseline, in the pooled paint.
    private void DrawRuns(TextLine line, float baseX, float baselineY)
    {
        var runs = line.Runs;
        for (int ri = 0; ri < runs.Count; ri++)
        {
            var run = runs[ri];
            DrawRun(run, baseX + run.OffsetX, baselineY);
        }
    }

    public void DrawText(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow,
        int? maxLines, IReadOnlyList<TextSpan>? spans)
    {
        if (spans is null || spans.Count == 0)
        {
            DrawText(text, bounds, style, overflow, maxLines);
            return;
        }
        if (string.IsNullOrEmpty(text) || _pipeline is null) return;

        // Span-aware layout: metric-affecting spans (bold, italic, size) shape and
        // wrap here; paint-only span lists take the identical plain-layout path.
        var layout = _pipeline.Layout(text, style, bounds.Width, maxLines, overflow, spans);
        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;

        // Start/End follow the direction the text actually resolved to, which for
        // TextDirection.Auto is only known now that it has been laid out.
        float alignFactor = TextAlignment.Factor(style.TextAlign, layout.IsRtlParagraph, style.LayoutDirection);

        var lines = layout.Lines;
        bool cull = lines.Count > 1 && CullsTextLines;
        var clip = cull ? Canvas.LocalClipBounds : default;
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            if (cull && LineOutsideClip(bounds.Y + line.OffsetY, line.Height, clip)) continue;
            float alignOffset = alignFactor > 0f && bounds.Width > line.Width
                ? (bounds.Width - line.Width) * alignFactor
                : 0f;
            float baseX = bounds.X + alignOffset;
            float lineY = bounds.Y + line.OffsetY + line.Ascent;

            PdfText?.StartLine(text, line);
            DrawSpannedLine(line, spans, style, baseX, lineY, bounds.Y + line.OffsetY);

            if (style.Decoration != TextDecoration.None)
            {
                _pooledPaint.Color = ToSkColor(style.TextColor);
                DrawTextDecoration(style, baseX, lineY, line);
            }
        }
    }

    /// <summary>
    /// One line of text, never wrapped, from (<paramref name="x"/>, <paramref name="y"/>) rightward:
    /// a canvas's <see cref="ICanvasDrawingContext.DrawTextLine"/>. Not one of the
    /// <see cref="DrawText(string, Rect, ResolvedInheritedStyle, TextOverflow, int?)"/> overloads,
    /// whose alignment offset against an infinite box would be infinite for centred or
    /// right-to-left text: here there is no box and no alignment. Returns the line's width.
    /// </summary>
    internal float DrawTextLine(string text, float x, float y, ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans,
        bool draw = true)
    {
        if (string.IsNullOrEmpty(text) || _pipeline is null) return 0f;

        bool spanned = spans is { Count: > 0 };
        var layout = spanned
            ? _pipeline.Layout(text, style, float.PositiveInfinity, 1, TextOverflow.Clip, spans)
            : _pipeline.Layout(text, style, float.PositiveInfinity, 1, TextOverflow.Clip);
        if (layout.Lines.Count == 0) return 0f;
        var line = layout.Lines[0];
        // Nothing would show: the width alone, so pieces after it are placed as if it had drawn.
        if (!draw) return line.Width;

        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        float baseline = y + line.OffsetY + line.Ascent;
        if (spanned)
        {
            DrawSpannedLine(line, spans!, style, x, baseline, y + line.OffsetY);
        }
        else
        {
            _pooledPaint.Color = ToSkColor(style.TextColor);
            DrawRuns(line, x, baseline);
        }

        if (style.Decoration != TextDecoration.None)
        {
            _pooledPaint.Color = ToSkColor(style.TextColor);
            DrawTextDecoration(style, x, baseline, line);
        }
        return line.Width;
    }

    public TextParagraph LayoutParagraph(string text, ResolvedInheritedStyle style, float maxWidth,
        IReadOnlyList<TextSpan>? spans = null, int? maxLines = null, TextOverflow overflow = TextOverflow.Clip) =>
        _pipeline is null
            ? TextParagraph.FromLines(this, text, style, maxWidth, spans, maxLines, overflow)
            : _pipeline.LayoutParagraph(text, style, maxWidth, spans, maxLines, overflow);

    // The span-aware DrawText's loop over lines the paragraph already holds: nothing is laid out
    // again, and the empty line a paragraph adds after a final newline has no runs to draw.
    public void DrawParagraph(TextParagraph paragraph, Point origin)
    {
        if (paragraph is not PipelineTextParagraph p)
        {
            float width = float.IsInfinity(paragraph.MaxWidth) ? paragraph.Size.Width : paragraph.MaxWidth;
            DrawText(paragraph.Text, new Rect(origin.X, origin.Y, width, paragraph.Size.Height),
                paragraph.Style, paragraph.Overflow, paragraph.MaxLines, paragraph.Spans);
            return;
        }

        var style = p.Style;
        var spans = p.Spans is { Count: > 0 } s ? s : null;
        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;

        // Lines wholly above or below the clip draw nothing: a paragraph in an editor can run
        // far past its viewport.
        var clip = Canvas.LocalClipBounds;
        var lines = p.TextLines;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            // The clip first: reading a line's runs makes them, and these lines draw nothing.
            float lineTop = origin.Y + line.OffsetY;
            if (LineOutsideClip(lineTop, line.Height, clip)) continue;
            if (line.Runs.Count == 0) continue;
            float baseX = origin.X + p.LineLeft(i);
            float lineY = lineTop + line.Ascent;

            PdfText?.StartLine(p.Text, line);
            if (spans is not null)
                DrawSpannedLine(line, spans, style, baseX, lineY, lineTop);
            else
            {
                _pooledPaint.Color = ToSkColor(style.TextColor);
                DrawRuns(line, baseX, lineY);
            }

            if (style.Decoration != TextDecoration.None)
            {
                _pooledPaint.Color = ToSkColor(style.TextColor);
                DrawTextDecoration(style, baseX, lineY, line);
            }
        }
    }

    /// <summary>Whether DrawText skips the lines of a label of several lines that are wholly
    /// outside the clip, as DrawParagraph always has, and a line in several colours the stretches
    /// left and right of it. Off, it draws every line and stretch, as before: the reference the
    /// pixel tests hold it to.</summary>
    internal bool CullsTextLines { get; set; } = true;

    // Whether a line whose box starts at lineTop is wholly above or below the clip, in the
    // canvas's own space (LocalClipBounds: any transform and layer are in it). A line's height of
    // slack each way covers what hangs out of its box: ascenders, descenders and stacked marks
    // past a tight line height, an underline. Sideways only a coloured line's stretches are skipped
    // (DrawLineSegment).
    private static bool LineOutsideClip(float lineTop, float lineHeight, SKRect clip) =>
        lineTop > clip.Bottom + lineHeight || lineTop + 2 * lineHeight < clip.Top;

    public Rect? TextPaintBounds(string text, Rect bounds, ResolvedInheritedStyle style, TextOverflow overflow,
        int? maxLines, IReadOnlyList<TextSpan>? spans)
    {
        if (string.IsNullOrEmpty(text) || _pipeline is null) return new Rect(bounds.X, bounds.Y, 0f, 0f);

        // The same layout and the same placement as the DrawText overloads above.
        var layout = spans is { Count: > 0 }
            ? _pipeline.Layout(text, style, bounds.Width, maxLines, overflow, spans)
            : _pipeline.Layout(text, style, bounds.Width, maxLines, overflow);
        float alignFactor = TextAlignment.Factor(style.TextAlign, layout.IsRtlParagraph, style.LayoutDirection);
        // Decorations hang below the baseline by a fraction of the size (DrawDecorationRects).
        float underlineBottom = Math.Max(1f, style.FontSize * 0.12f) + Math.Max(1f, style.FontSize * 0.07f);

        // Indexed: these are interfaces, and foreach over one allocates an enumerator per line.
        var ink = new Rect(bounds.X, bounds.Y, 0f, 0f);
        var lines = layout.Lines;
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            float alignOffset = alignFactor > 0f && bounds.Width > line.Width
                ? (bounds.Width - line.Width) * alignFactor
                : 0f;
            float baseX = bounds.X + alignOffset;
            float lineTop = bounds.Y + line.OffsetY;
            float lineY = lineTop + line.Ascent;

            // The line box holds span backgrounds; the underline can sit below it.
            ink = ink.Union(new Rect(baseX, lineTop, line.Width,
                Math.Max(line.Height, line.Ascent + underlineBottom)));

            // Glyph ink: the blob's bounds are Skia's conservative ones, from the font's bounding
            // box at each glyph's position, so an overhang or a stacked mark is inside them.
            var runs = line.Runs;
            for (int ri = 0; ri < runs.Count; ri++)
            {
                var run = runs[ri];
                SKRect r;
                if (TextAsOutlines)
                {
                    if (BuildShapedPath(run) is not { } path) continue;
                    r = path.Bounds;
                }
                else
                {
                    nint blob = BuildShapedBlob(run, out _);
                    if (blob == 0) continue;
                    r = NativeTextBlob.Bounds(blob);
                }
                if (r.IsEmpty) continue;
                float x = baseX + run.OffsetX;
                ink = ink.Union(new Rect(x + r.Left, lineY + r.Top, r.Width, r.Height));
            }
        }
        return ink;
    }

    // Draws one laid-out line as constant-color segments split at span boundaries.
    // Glyphs are never re-shaped or moved: each segment clips to its x-range and
    // draws the same glyphs at the same places, so kerning and ligatures render exactly
    // as the plain path does (a boundary inside a ligature splits its color mid-glyph).
    private void DrawSpannedLine(TextLine line, IReadOnlyList<TextSpan> spans, ResolvedInheritedStyle style,
        float baseX, float baselineY, float lineTop)
    {
        // The drawn text is the concatenation of the line's runs (trailing
        // whitespace is trimmed at shaping; an ellipsized line ends in "…").
        // Drawn char i corresponds to source index line.Start + i.
        int drawnLength = 0;
        var runs = line.Runs;
        for (int ri = 0; ri < runs.Count; ri++)
            drawnLength += runs[ri].Text.Length;
        if (drawnLength == 0) return;

        var measurer = PrefixMeasurer(line, style);

        // Only the spans that reach into this line: sorted and apart, so the first is a binary
        // search away and the last is the one before the first that starts past the line. A long
        // paragraph has hundreds of spans and dozens of lines; scanning every span for every
        // line was most of drawing it.
        int first = FirstSpanEndingAfter(spans, line.Start);
        int stop = first;
        while (stop < spans.Count && spans[stop].Start < line.Start + drawnLength) stop++;

        // Background pass first so every glyph (including ones whose ink crosses
        // a span boundary) draws on top of the finished highlight rects.
        for (int k = first; k < stop; k++)
        {
            var span = spans[k];
            if (span.Background.A == 0) continue;
            int bs = Math.Clamp(span.Start - line.Start, 0, drawnLength);
            int be = Math.Clamp(span.End - line.Start, 0, drawnLength);
            if (be <= bs) continue;
            _pooledPaint.Color = ToSkColor(span.Background);
            // One rect per contiguous visual piece: a span crossing a direction
            // boundary covers two stretches of the line, not the span between them.
            line.VisualRanges(bs, be, _rangeBuffer, measurer);
            foreach (var r in _rangeBuffer)
                if (r.X1 > r.X0)
                    Canvas.DrawRect(SKRect.Create(baseX + r.X0, lineTop, r.X1 - r.X0, line.Height), _pooledPaint);
        }

        // Glyphs, one stretch of one colour at a time. Spans that meet in the same colour — a bold
        // word in the line's own colour, a code span — are one stretch under one clip: a clip and
        // a redraw of the runs under it for every span edge was most of a styled line's cost.
        // Each stretch draws only the glyphs that can reach it (DrawRunPart), and one wholly left or
        // right of the clip draws nothing: a panned line of minified code has thousands off screen.
        PrepareStretches(runs.Count);
        int stretch = 0, at = 0;
        var colour = style.TextColor;
        for (int k = first; k < stop && at < drawnLength; k++)
        {
            var span = spans[k];
            // A transparent colour colours nothing: the text keeps the colour it has there, the
            // element's or, where spans overlap (a TextArea's may: a find match over a token),
            // the other span's. Taken as the element's colour, a match that began at a token's
            // start or ran into the next token painted those characters in it. Where spans do
            // not overlap the stretches are the same either way.
            if (span.Color.A == 0) continue;
            int s = Math.Clamp(span.Start - line.Start, 0, drawnLength);
            int e = Math.Clamp(span.End - line.Start, 0, drawnLength);
            if (e <= at) continue;
            if (s > at) Continue(at, style.TextColor);
            Continue(Math.Max(s, at), span.Color);
            at = e;
        }
        if (at < drawnLength) Continue(at, style.TextColor);
        DrawLineSegment(line, stretch, drawnLength, colour, style, baseX, baselineY, lineTop);

        // From `from` on the text is `c`: the stretch before it is drawn when that changes its colour.
        void Continue(int from, Color c)
        {
            if (c == colour) return;
            DrawLineSegment(line, stretch, from, colour, style, baseX, baselineY, lineTop);
            stretch = from;
            colour = c;
        }

        // Decorations last, over the glyphs — the same order the element-level
        // decoration draws in, so a spanned underline crosses descenders exactly
        // the way a whole-element one does.
        for (int k = first; k < stop; k++)
        {
            var span = spans[k];
            if (span.Decoration == TextDecoration.None) continue;
            int s = Math.Clamp(span.Start - line.Start, 0, drawnLength);
            int e = Math.Clamp(span.End - line.Start, 0, drawnLength);
            if (e <= s) continue;
            var fg = span.Color.A == 0 ? style.TextColor : span.Color;
            _pooledPaint.Color = ToSkColor(fg);
            line.VisualRanges(s, e, _rangeBuffer, measurer);
            foreach (var r in _rangeBuffer)
                if (r.X1 > r.X0)
                    DrawDecorationRects(span.Decoration, style.FontSize, line.Ascent,
                        baseX + r.X0, r.X1 - r.X0, baselineY);
        }
    }

    // The first of `spans` (sorted by start, apart) that ends after `offset`; Count when none does.
    private static int FirstSpanEndingAfter(IReadOnlyList<TextSpan> spans, int offset)
    {
        int lo = 0, hi = spans.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (spans[mid].End <= offset) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private void DrawLineSegment(TextLine line, int startChar, int endChar, Color color,
        ResolvedInheritedStyle style, float baseX, float baselineY, float lineTop)
    {
        if (color.A == 0 || endChar <= startChar) return;

        _pooledPaint.Color = ToSkColor(color);
        line.VisualRanges(startChar, endChar, _rangeBuffer, PrefixMeasurer(line, style));
        var runs = line.Runs;
        foreach (var r in _rangeBuffer)
        {
            if (r.X1 <= r.X0) continue;
            // In a PDF a glyph is drawn once, in the stretch its middle is in, and can reach out of it.
            float slack = PdfText is null ? 0f : line.Height;
            if (baseX + r.X1 <= _stretchClip.Left - slack || baseX + r.X0 >= _stretchClip.Right + slack) continue;
            if (PdfText is { } pdf)
            {
                for (int ri = 0; ri < runs.Count; ri++)
                    pdf.DrawRunPart(Canvas, runs[ri], baseX + runs[ri].OffsetX, baselineY,
                        r.X0 - runs[ri].OffsetX, r.X1 - runs[ri].OffsetX, _pooledPaint);
                continue;
            }
            int save = Canvas.Save();
            // Hard-edged (non-AA) clip so adjacent segments tile without seams; a glyph
            // crossing the boundary is drawn by both segments, each contributing its half.
            Canvas.ClipRect(SKRect.Create(baseX + r.X0, lineTop, r.X1 - r.X0, line.Height));
            for (int ri = 0; ri < runs.Count; ri++)
            {
                var run = runs[ri];
                if (run.OffsetX >= r.X1 || run.OffsetX + run.Width <= r.X0) continue;
                DrawRunPart(run, ri, baseX + run.OffsetX, baselineY, r.X0 - run.OffsetX, r.X1 - run.OffsetX);
            }
            Canvas.RestoreToCount(save);
        }
    }

    // Before a spanned line's stretches: no run's glyph order known yet, and the margin that
    // covers two device pixels in layout units, from the canvas matrix. A glyph's coverage
    // reaches at most a pixel past its outline, and the hard-edged clip takes in pixels whose
    // centre is inside it, half a pixel past its edge; a device pixel is 1/σ layout units at
    // most, σ the matrix's smaller singular value (a rotation leaves it 1, a scale-down makes it
    // small). Under perspective, or a matrix that collapses x, stretches draw whole runs. And the
    // clip, a device pixel wider than it is (LocalClipBounds), which covers the half pixel past its
    // edge a stretch's own clip can take in.
    private void PrepareStretches(int runCount)
    {
        _stretchClip = CullsTextLines ? Canvas.LocalClipBounds : Everywhere;
        if (_runXOrder.Length < runCount)
        {
            _runXOrder = new byte[Math.Max(runCount, 2 * _runXOrder.Length)];
            _runInk = new InkExtent[_runXOrder.Length];
        }
        else Array.Clear(_runXOrder, 0, runCount);

        _stretchMargin = float.NaN;
        if (TextAsOutlines || !DrawsStretchesFromSubBlobs) return;
        var m = Canvas.TotalMatrix;
        if (m.Persp0 != 0f || m.Persp1 != 0f || m.Persp2 != 1f) return;
        float a = m.ScaleX, b = m.SkewY, c = m.SkewX, d = m.ScaleY;
        float sum = a * a + b * b + c * c + d * d, det = a * d - b * c;
        float sigma = MathF.Sqrt(MathF.Max(0f, (sum - MathF.Sqrt(MathF.Max(0f, sum * sum - 4f * det * det))) / 2f));
        if (sigma < 1e-3f || !float.IsFinite(sigma)) return;
        _stretchMargin = 2f / sigma;
    }

    /// <summary>
    /// One run under one colour stretch's clip, <paramref name="x0"/>..<paramref name="x1"/>
    /// run-relative: drawn from a kept sub-blob of only the glyphs whose ink can reach the clip.
    /// The rest would be clipped away whole, so leaving them out changes no pixel; drawing every
    /// run whole under every stretch handed Skia its glyphs once per stretch (plan 17, round 3:
    /// Junction's diff, 24,527 glyphs a hover frame). A glyph at X inks inside its run's extent
    /// around X (<see cref="RunInkExtentOf"/>: its face's, or its glyphs' own where the face's box
    /// is a guess) and the margin; a face with no extent (colour emoji, bitmap strikes) draws the
    /// run whole, as does a part that is the whole run.
    /// </summary>
    private void DrawRunPart(ShapedRun run, int runIndex, float x, float y, float x0, float x1)
    {
        if (float.IsNaN(_stretchMargin))
        {
            DrawRun(run, x, y);
            return;
        }
        var glyphs = run.Glyphs;
        // Once a line for each run: its extent, and whether its glyphs are in X order.
        if (_runXOrder[runIndex] == 0)
        {
            if (RunInkExtentAndOrderOf(run, out bool xOrdered) is { } extent)
            {
                _runInk[runIndex] = extent;
                _runXOrder[runIndex] = xOrdered ? (byte)1 : (byte)2;
            }
            else _runXOrder[runIndex] = 3;
        }
        if (_runXOrder[runIndex] == 3)
        {
            DrawRun(run, x, y);
            return;
        }
        var ink = _runInk[runIndex];
        float left = ink.Left * run.FontSize - _stretchMargin, right = ink.Right * run.FontSize + _stretchMargin;
        var (start, end) = GlyphRange.Reaching(glyphs, _runXOrder[runIndex] == 1, left, right, x0, x1);
        if (end <= start) return;   // no glyph inks this stretch: the whole run would draw nothing here
        if (end - start == glyphs.Length)
        {
            DrawRun(run, x, y);
            return;
        }
        nint blob = SubBlob(run, start, end, out bool onBaseline);
        if (blob != 0)
        {
            LastBlobBaseline = onBaseline ? BaselineOnPixel(y, run.FontSize) : y;
            NativeTextBlob.Draw(Canvas, blob, x, LastBlobBaseline, _pooledPaint);
            GlyphsDrawn += end - start;
        }
        GC.KeepAlive(this);
    }

    // The kept sub-blob of glyphs [start, end) of a run, at their places in the run, and whether
    // they all sit on the baseline.
    private nint SubBlob(ShapedRun run, int start, int end, out bool onBaseline)
    {
        var cache = _subBlobCache ??= new Dictionary<SubRun, KeptBlob>(RunBlobCacheMaxSize);
        var key = new SubRun(run, start, end);
        ref var kept = ref CollectionsMarshal.GetValueRefOrNullRef(cache, key);
        if (!Unsafe.IsNullRef(ref kept))
        {
            _subUse.Touch(ref kept, _frame);
            onBaseline = kept.OnBaseline;
            return kept.Blob;
        }

        _pooledFont.Typeface = (SKTypeface)run.Font.NativeHandle;
        _pooledFont.Size = run.FontSize;
        var buffer = _blobBuilder.AllocateRawPositionedRun(_pooledFont, end - start);
        var glyphSpan = buffer.Glyphs;
        var positionSpan = buffer.Positions;
        var glyphs = run.Glyphs;
        bool flat = true;
        for (int i = start; i < end; i++)
        {
            glyphSpan[i - start] = (ushort)glyphs[i].GlyphId;
            positionSpan[i - start] = new SKPoint(glyphs[i].X, glyphs[i].Y);
            flat &= glyphs[i].Y == 0f;
        }
        nint blob = NativeTextBlob.Make(_blobBuilder);
        if (blob != 0) BlobsMade++;

        if (cache.Count >= _subUse.SweepAt)
            Sweep(cache, ref _subUse);
        cache[key] = new KeptBlob(blob, end - start, _frame, flat);
        _subUse.Added(end - start);
        onBaseline = flat;
        return blob;
    }

    private void ClearSubBlobCache()
    {
        if (_subBlobCache is { } cache) Empty(cache, ref _subUse);
    }

    // A full map: lets go of the blobs neither this frame nor the last drew (when there are any:
    // a map of only those has nothing to look for), empties whole if what is left holds more than
    // MaxGlyphsKept glyphs, and puts the next sweep at twice what is kept, and at least the bound.
    private void Sweep<TKey>(Dictionary<TKey, KeptBlob> map, ref BlobUse use) where TKey : notnull
    {
        if (map.Count > use.DrawnNow + use.DrawnBefore)
        {
            SweptEntries += map.Count;
            uint frame = _frame;
            foreach (var (key, kept) in map)
            {
                if (frame - kept.Frame <= 1) continue;
                Release(kept.Blob);
                use.Glyphs -= kept.Glyphs;
                map.Remove(key);
            }
        }
        if (use.Glyphs > MaxGlyphsKept)
            Empty(map, ref use);
        use.SweepAt = Math.Max(RunBlobCacheMaxSize, 2 * map.Count);
    }

    // Gives up this context's reference to every blob in the map: each was made once and is
    // released once, here or in a sweep.
    private void Empty<TKey>(Dictionary<TKey, KeptBlob> map, ref BlobUse use) where TKey : notnull
    {
        foreach (var kept in map.Values)
            Release(kept.Blob);
        map.Clear();
        use = BlobUse.Empty;
    }

    /// <summary>
    /// How far left and right of its origin any glyph of <paramref name="font"/> can ink, per
    /// unit of font size: the face's bounding box — what Skia itself culls whole blobs by — plus
    /// a slack for what the box leaves out (an eighth of the size; a quarter more for a slanted
    /// face, whose synthetic slant the box may not include). Null for a face whose box Skia marks
    /// untrustworthy or that is empty — every variable font, whose box is its default instance's;
    /// its runs give their own (<see cref="RunInkExtentOf"/>) — and for colour and bitmap faces
    /// (COLR, CBDT, sbix, SVG, EBDT): their glyphs are images whose bounds are their own.
    /// </summary>
    internal InkExtent? InkExtentOf(IResolvedFont font) => FaceInkOf(font).Box;

    /// <summary>
    /// How far left and right of its origin any glyph of <paramref name="run"/> can ink, per unit
    /// of font size: its face's extent (<see cref="InkExtentOf"/>) or, for an outline face whose
    /// box Skia marks as a guess (Cascadia Mono and Code, Segoe UI Variable, Bahnschrift, Noto
    /// Sans on Fedora: variable fonts), the union of its own glyphs' bounds as Skia gives them for
    /// that face, with the same slack. The glyphs' bounds are read once and kept for the face
    /// (<see cref="GlyphInks"/>); the union is taken again on each call, once per run a spanned
    /// line draws, and holds nothing of the run. Null where neither is known: a colour or bitmap
    /// face, whose runs are drawn whole.
    /// </summary>
    internal InkExtent? RunInkExtentOf(ShapedRun run) => RunInkExtentAndOrderOf(run, out _);

    // The same, and whether the run's glyphs are in X order (GlyphRange.XOrdered), found in the
    // same pass over them where the extent is the glyphs' own.
    internal InkExtent? RunInkExtentAndOrderOf(ShapedRun run, out bool xOrdered)
    {
        var face = FaceInkOf(run.Font);
        var glyphs = run.Glyphs;
        if (face.Glyphs is not { } inks)
        {
            xOrdered = face.Box is not null && GlyphRange.XOrdered(glyphs);
            return face.Box;
        }
        RunExtentsFromGlyphs++;

        // The union of the glyphs' bounds at 2048, as the face's box is taken, in any order: the
        // glyphs read now are joined after the rest. The table holds no NaN once a glyph is read,
        // so a comparison finds the least and the most as MathF.Min and Max did over the run read
        // whole, but for the sign of a zero, which the slack added below takes away.
        const float Size = 2048f;
        float left = 0f, right = 0f, lastX = float.NegativeInfinity;
        bool ordered = true;
        int unread = 0;
        InkExtent[]? page = null;
        int pageOf = -1;
        for (int i = 0; i < glyphs.Length; i++)
        {
            ref readonly var glyph = ref glyphs[i];
            if (glyph.X < lastX) ordered = false;
            lastX = glyph.X;
            ushort id = (ushort)glyph.GlyphId;
            if (id >> 8 != pageOf)
            {
                page = inks.PageOf(id);
                pageOf = id >> 8;
            }
            var ink = page![(byte)id];
            if (float.IsNaN(ink.Left))
            {
                // Not read yet: read with the rest of its piece, once.
                if (!float.IsNaN(ink.Right)) continue;
                page[(byte)id] = GlyphInks.Asked;
                (_boundsGlyphs ??= new ushort[BoundsPiece])[unread++] = id;
                if (unread == BoundsPiece)
                {
                    ReadGlyphInks(run.Font, inks, unread, ref left, ref right);
                    unread = 0;
                }
                continue;
            }
            if (ink.Left < left) left = ink.Left;
            if (ink.Right > right) right = ink.Right;
        }
        if (unread > 0) ReadGlyphInks(run.Font, inks, unread, ref left, ref right);
        xOrdered = ordered;

        // A bound that is not a number reaches everywhere: every stretch then draws the run whole.
        return float.IsFinite(left) && float.IsFinite(right)
            ? new InkExtent(left / Size - face.Slack, right / Size + face.Slack)
            : new InkExtent(float.NegativeInfinity, float.PositiveInfinity);
    }

    // Reads the bounds of the first `count` glyphs in _boundsGlyphs from Skia, in one call (a glyph
    // Skia has metrics for already costs a lookup), keeps them in the face's table, and joins them
    // into the union.
    private void ReadGlyphInks(IResolvedFont font, GlyphInks inks, int count, ref float left, ref float right)
    {
        var ids = _boundsGlyphs!;
        var bounds = _glyphBounds ??= new SKRect[BoundsPiece];
        _boundsFont.Typeface = (SKTypeface)font.NativeHandle;
        _boundsFont.Size = 2048f;
        _boundsFont.GetGlyphWidths(ids.AsSpan(0, count), Span<float>.Empty, bounds.AsSpan(0, count));
        GlyphInksRead += count;
        for (int i = 0; i < count; i++)
        {
            var b = bounds[i];
            var ink = b.IsEmpty ? new InkExtent(float.PositiveInfinity, float.NegativeInfinity)
                : float.IsNaN(b.Left) || float.IsNaN(b.Right) ? new InkExtent(float.NegativeInfinity, float.PositiveInfinity)
                : new InkExtent(b.Left, b.Right);
            inks.PageOf(ids[i])[(byte)ids[i]] = ink;
            if (ink.Left < left) left = ink.Left;
            if (ink.Right > right) right = ink.Right;
        }
    }

    // What the face's ink is known by: its box, its runs' glyphs (an outline face whose box is a
    // guess), or neither (a colour or bitmap face, or one without outlines).
    private FaceInk FaceInkOf(IResolvedFont font)
    {
        if (_inkExtents.TryGetValue(font, out var known)) return known;
        var face = default(FaceInk);
        var typeface = (SKTypeface)font.NativeHandle;
        bool outlines = typeface.GetTableSize(Tag('g', 'l', 'y', 'f')) > 0
            || typeface.GetTableSize(Tag('C', 'F', 'F', ' ')) > 0 || typeface.GetTableSize(Tag('C', 'F', 'F', '2')) > 0;
        bool images = typeface.GetTableSize(Tag('C', 'O', 'L', 'R')) > 0 || typeface.GetTableSize(Tag('C', 'B', 'D', 'T')) > 0
            || typeface.GetTableSize(Tag('s', 'b', 'i', 'x')) > 0 || typeface.GetTableSize(Tag('S', 'V', 'G', ' ')) > 0
            || typeface.GetTableSize(Tag('E', 'B', 'D', 'T')) > 0;
        if (outlines && !images)
        {
            // As SkTypeface computes its bounds: the metrics at 2048 with linear metrics, scaled
            // to one unit. SkFontMetrics' first field is its flags (NativeTextBlobTests holds the
            // layout), and kBoundsInvalid_Flag says the box is a guess.
            const float Size = 2048f;
            const uint BoundsInvalid = 1u << 4;
            _boundsFont.Typeface = typeface;
            _boundsFont.Size = Size;
            _boundsFont.GetFontMetrics(out var metrics);
            uint flags = System.Runtime.CompilerServices.Unsafe.As<SKFontMetrics, uint>(ref metrics);
            float xMin = metrics.XMin / Size, xMax = metrics.XMax / Size;
            float slack = typeface.FontSlant == SKFontStyleSlant.Upright ? 0.125f : 0.375f;
            face = (flags & BoundsInvalid) == 0 && float.IsFinite(xMin) && float.IsFinite(xMax) && xMax > xMin
                ? new FaceInk(new InkExtent(MathF.Min(xMin, 0f) - slack, MathF.Max(xMax, 0f) + slack), null, slack)
                : new FaceInk(null, new GlyphInks(), slack);
        }
        _inkExtents[font] = face;
        return face;

        static uint Tag(char a, char b, char c, char d) => (uint)(a << 24 | b << 16 | c << 8 | d);
    }

    // Draws underline and/or strike-through for a line. The paint is already set
    // to the text color; decorations reuse it as a fill for the rule rectangles.
    private void DrawTextDecoration(ResolvedInheritedStyle style, float x, float baselineY, TextLine line)
        => DrawDecorationRects(style.Decoration, style.FontSize, line.Ascent, x, line.Width, baselineY);

    /// <summary>
    /// A dotted underline from <paramref name="x"/> to x + <paramref name="width"/>: squares of the
    /// rule's thickness, one apart, on whole device pixels and on one grid for every run. Placed at
    /// the run's fractional x and antialiased, a dot covered two pixels by halves, and at a period
    /// of two pixels the row read as a faint solid line; started at each run's own edge, two escapes
    /// side by side met with a double dot or a double gap. Only what the clip shows is drawn.
    /// </summary>
    private void DrawDots(float x, float width, float y, float thickness)
    {
        var m = Canvas.TotalMatrix;
        // Snapped only where device pixels are rows and columns of the canvas's own space.
        bool axisAligned = m.SkewX == 0f && m.SkewY == 0f && m.Persp0 == 0f && m.Persp1 == 0f
            && m.Persp2 == 1f && m.ScaleX > 0f && m.ScaleY > 0f;
        float sx = axisAligned ? m.ScaleX : 1f, sy = axisAligned ? m.ScaleY : 1f;
        float tx = axisAligned ? m.TransX : 0f, ty = axisAligned ? m.TransY : 0f;

        var clip = Canvas.LocalClipBounds;
        float left = MathF.Round(Math.Max(x, clip.Left) * sx + tx);
        float right = MathF.Round(Math.Min(x + width, clip.Right) * sx + tx);
        if (!(right > left)) return;
        float dot = Math.Max(1f, MathF.Round(thickness * sx));
        float period = dot * 2;
        float top = MathF.Round(y * sy + ty);
        float height = Math.Max(1f, MathF.Round(thickness * sy));

        long last = (long)MathF.Ceiling(right / period);
        for (long k = (long)MathF.Floor(left / period); k < last; k++)
        {
            float d0 = Math.Max(k * period, left), d1 = Math.Min(k * period + dot, right);
            if (d1 > d0)
                Canvas.DrawRect(SKRect.Create((d0 - tx) / sx, (top - ty) / sy, (d1 - d0) / sx, height / sy), _pooledPaint);
        }
    }

    // One geometry for element-level and span-level decorations, in whatever color
    // the pooled paint currently holds.
    private void DrawDecorationRects(TextDecoration decoration, float fontSize, float ascent,
        float x, float width, float baselineY)
    {
        float thickness = Math.Max(1f, fontSize * 0.07f);

        if ((decoration & TextDecoration.Underline) != 0)
        {
            float y = baselineY + Math.Max(1f, fontSize * 0.12f);
            Canvas.DrawRect(SKRect.Create(x, y, width, thickness), _pooledPaint);
        }
        else if ((decoration & TextDecoration.DottedUnderline) != 0)
        {
            DrawDots(x, width, baselineY + Math.Max(1f, fontSize * 0.12f), thickness);
        }

        if ((decoration & TextDecoration.LineThrough) != 0)
        {
            // Roughly the x-height midpoint above the baseline.
            float y = baselineY - ascent * 0.33f - thickness / 2f;
            Canvas.DrawRect(SKRect.Create(x, y, width, thickness), _pooledPaint);
        }
    }

    /// <summary>
    /// Linear filtering with mipmaps: images here are usually drawn smaller than their
    /// source (icons rasterized above their display size, thumbnails), which is exactly
    /// the case point sampling handles worst.
    /// </summary>
    private static readonly SKSamplingOptions DownscaleSampling =
        new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>What a still picture is drawn from: its own image, which Skia uploads when it first has to, or on
    /// a host's device the texture the context keeps of it (<see cref="SkiaCardContext.Textured(IImageSource, SKImage?)"/>).</summary>
    /// <param name="moves">Whether the next frame may show another picture: an animation.</param>
    private SKImage? Still(IImageSource source, out bool moves)
    {
        moves = false;
        var still = source as SkiaImageSource;
        if (still is null)
        {
            if (source is not SkiaAnimatedImageSource animated) return null;
            still = animated.FrameToDraw();
            moves = true;
        }
        if (still is null) return null;
        return _card is { } context ? context.Textured(source, still.Image) : still.Image;
    }

    /// <summary>How a still picture is resampled. An animation's frame is a new picture many times a second,
    /// so its smaller sizes are made only where it is drawn at less than half its own, where it would
    /// shimmer without them.</summary>
    private SKSamplingOptions StillSampling(bool moves, float drawnWidth, float ownWidth)
    {
        if (!moves) return DownscaleSampling;
        if (!_deviceMatrixKnown) ReadDeviceMatrix();
        return drawnWidth * _deviceMaxScale * 2f >= ownWidth ? FrameSampling : DownscaleSampling;
    }

    // Whether a source can be put on a page of PDF. A GPU source draws for its window's surface alone,
    // and one asked for pixels before that surface has drawn it would make pixels from then on.
    private static bool DrawsInPdf(IImageSource source) =>
        source is not IGpuImageSource || source is GpuFrameSink { Mode: GpuSinkMode.Pixels };

    public void DrawImage(IImageSource source, Rect destRect, ImageFit fit)
    {
        if (PdfText is not null && !DrawsInPdf(source)) return;
        // On a GL surface a GPU source is always drawn as one — no frame yet means
        // nothing this frame, not its pixel path. Elsewhere it is whatever else it is.
        //
        // A Vulkan surface is an external surface only when its driver will share an image
        // with a GL context, so it is asked rather than assumed: if it will not, the source
        // falls through to its pixel path below, which is what every non-GL surface does and
        // what a video did on this renderer before phase 4.
        if (source is IGpuImageSource gpuSource && _glSurface is { } gl && gl.SupportsExternalGL)
        {
            DrawGpuFrame(gpuSource, gl, destRect, fit);
            return;
        }

        if (source is IPixelImageSource pixelSource)
        {
            DrawPixelFrame(pixelSource, destRect, fit);
            return;
        }

        if (source is SkiaSvgImageSource svg)
        {
            DrawSvg(svg, destRect, fit, 1f);
            return;
        }

        if (Still(source, out bool moves) is not { } image)
            return;

        var srcW = (float)image.Width;
        var srcH = (float)image.Height;
        var destW = destRect.Width;
        var destH = destRect.Height;

        var (drawRect, srcRect) = ComputeImageFit(fit, srcW, srcH, destW, destH, destRect);
        // An icon rasterized at its drawn size times the scale, or a poster fetched at its card's,
        // was blended with its neighbours wherever layout left it between two device pixels.
        FrameOnWholePixels(ref drawRect, ref srcRect);

        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        // IsAntialias smooths the destination rect's edges; it says nothing about how
        // the source is resampled, and Skia's default for that is nearest-neighbour.
        // Every downscaled image was therefore point-sampled — icons came out visibly
        // aliased, and geometry thinner than a destination pixel (Phosphor's `minus`
        // bar is 6% of its box) could land between samples and vanish outright.
        Canvas.DrawImage(image, srcRect, ToSkRect(drawRect), StillSampling(moves, drawRect.Width, srcRect.Width), _pooledPaint);
    }

    /// <summary>
    /// A still image at an opacity in one draw: what <see cref="DrawImage(IImageSource, Rect, ImageFit)"/>
    /// draws, its alpha scaled by the alpha <see cref="PushOpacity(float, Rect)"/> would composite
    /// its group with. A GPU or frame-stream source keeps its group: false, nothing drawn.
    /// </summary>
    bool IFadingImageContext.TryDrawImage(IImageSource source, Rect destRect, ImageFit fit, float opacity)
    {
        if (source is IGpuImageSource || source is IPixelImageSource) return false;
        if (source is SkiaSvgImageSource svg)
        {
            DrawSvg(svg, destRect, fit, opacity);
            return true;
        }
        if (Still(source, out bool moves) is not { } image)
            return true;   // nothing to draw, as DrawImage draws nothing

        var (drawRect, srcRect) = ComputeImageFit(fit, image.Width, image.Height, destRect.Width, destRect.Height, destRect);
        // Where DrawImage would put it, so a fade neither starts nor ends with a jump.
        FrameOnWholePixels(ref drawRect, ref srcRect);
        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        _pooledPaint.Color = new SKColor(255, 255, 255, (byte)(opacity * 255));
        Canvas.DrawImage(image, srcRect, ToSkRect(drawRect), StillSampling(moves, drawRect.Width, srcRect.Width), _pooledPaint);
        return true;
    }

    /// <summary>
    /// One rectangle of the image, in its own pixels, stretched over the destination —
    /// how a frame is taken out of a sprite sheet. A GPU or pixel-stream source has no
    /// sheet to cut from, so it draws whole. A crop drawn at its own size lands on whole
    /// device pixels as a whole image does (<see cref="FrameOnWholePixels"/>).
    /// </summary>
    public void DrawImage(IImageSource source, Rect destRect, Rect sourceRect)
    {
        if (source is SkiaSvgImageSource svg)
        {
            DrawSvg(svg, destRect, ToSkRect(sourceRect), 1f);
            return;
        }
        if (Still(source, out bool moves) is not { } image)
        {
            DrawImage(source, destRect, ImageFit.Fill);
            return;
        }

        var srcRect = ToSkRect(sourceRect);
        FrameOnWholePixels(ref destRect, ref srcRect);
        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        Canvas.DrawImage(image, srcRect, ToSkRect(destRect), StillSampling(moves, destRect.Width, srcRect.Width), _pooledPaint);
    }

    private void DrawSvg(SkiaSvgImageSource source, Rect destRect, ImageFit fit, float opacity)
    {
        var size = source.IntrinsicSize;
        if (size.Width <= 0f || size.Height <= 0f) return;
        var (drawRect, part) = ComputeImageFit(fit, size.Width, size.Height, destRect.Width, destRect.Height, destRect);
        DrawSvg(source, drawRect, part, opacity);
    }

    /// <summary>
    /// A part of an SVG picture over a rectangle. On screen it is made into pixels at exactly the size it has there,
    /// and those are drawn until the size changes (<see cref="SkiaSvgImageSource.Raster"/>). On a page of PDF, turned,
    /// or while its size changes, its shapes are drawn themselves, in the same place.
    /// </summary>
    private void DrawSvg(SkiaSvgImageSource source, Rect drawRect, SKRect part, float opacity)
    {
        if (!(drawRect.Width > 0f && drawRect.Height > 0f && part.Width > 0f && part.Height > 0f)) return;
        if (source.Picture(_pipeline) is not { } picture) return;

        if (!_deviceMatrixKnown) ReadDeviceMatrix();
        if (PdfText is null && _framesSnap)
        {
            // Whole device pixels, as a picture of pixels is put on them (FrameOnWholePixels): the edges of an icon
            // made on a grid fall on the grid's multiples.
            float s = _deviceScaleX, tx = _deviceTransX, ty = _deviceTransY;
            float x = MathF.Round(s * drawRect.X + tx, MidpointRounding.AwayFromZero);
            float y = MathF.Round(s * drawRect.Y + ty, MidpointRounding.AwayFromZero);
            float w = MathF.Max(1f, MathF.Round(s * drawRect.Width, MidpointRounding.AwayFromZero));
            float h = MathF.Max(1f, MathF.Round(s * drawRect.Height, MidpointRounding.AwayFromZero));
            drawRect = new Rect((x - tx) / s, (y - ty) / s, w / s, h / s);
            if (w < 1 << 20 && h < 1 << 20 && source.Raster(picture, (int)w, (int)h, part) is { } pixels)
            {
                if ((_card is { } context ? context.Textured(pixels) : pixels.Image) is not { } image) return;
                _pooledPaint.Reset();
                _pooledPaint.IsAntialias = true;
                _pooledPaint.Color = new SKColor(255, 255, 255, (byte)(opacity * 255));
                Canvas.DrawImage(image, new SKRect(0, 0, w, h), ToSkRect(drawRect), FrameSampling, _pooledPaint);
                return;
            }
        }

        int before = Canvas.Save();
        Canvas.ClipRect(ToSkRect(drawRect), SKClipOperation.Intersect, antialias: true);
        Canvas.Translate(drawRect.X, drawRect.Y);
        Canvas.Scale(drawRect.Width / part.Width, drawRect.Height / part.Height);
        Canvas.Translate(-part.Left, -part.Top);
        var placed = Canvas.TotalMatrix;
        using var forPage = PdfText is null ? null : source.PagePicture(_pipeline, MathF.Sqrt(MathF.Abs(placed.ScaleX * placed.ScaleY - placed.SkewX * placed.SkewY)));
        if (forPage is not null) picture = forPage;
        if (opacity < 1f)
        {
            _pooledPaint.Reset();
            _pooledPaint.Color = new SKColor(255, 255, 255, (byte)(opacity * 255));
            Canvas.DrawPicture(picture, _pooledPaint);
        }
        else
        {
            Canvas.DrawPicture(picture);
        }
        Canvas.RestoreToCount(before);
    }

    /// <summary>
    /// Bilinear only, no mipmaps: a raster image's mip chain is rebuilt every time
    /// the image is new, and a frame source's image is new every frame — several
    /// milliseconds per 1080p frame for nothing. Downscaling beyond 2× will alias;
    /// a video that small on screen is not where quality is being judged.
    /// </summary>
    private static readonly SKSamplingOptions FrameSampling =
        new(SKFilterMode.Linear, SKMipmapMode.None);

    /// <summary>
    /// Forces alpha to one. An image declared opaque is still blitted with whatever
    /// its fourth byte holds — Skia's opaque fast path copies rather than blends —
    /// and a decoder's rgb0 leaves that byte as zero or garbage, which then reads as
    /// transparent wherever the destination alpha matters (a headless capture, a
    /// layer). Black under the frame: colour + 0, and alpha 1 whatever it was. Not a colour matrix,
    /// which works on colours divided by their alpha: on the GPU, where the frame's texture has the
    /// fourth byte as it came, one of zero turned every colour but the pure ones white or garish.
    /// </summary>
    private static readonly SKColorFilter ForceOpaque =
        SKColorFilter.CreateBlendMode(SKColors.Black, SKBlendMode.DstOver);

    private void DrawGpuFrame(IGpuImageSource source, ISkiaExternalSurface gl, Rect destRect, ImageFit fit)
    {
        if (!source.TryRenderFrame(gl, out var frame))
            return;

        // A renderer-owned frame's image is the surface's: it knows when the storage under it is
        // replaced, and keeps the wrapper until then (SkiaVulkanRenderSurface). A source-owned GL
        // texture has no layout to go stale and is wrapped here, once per texture and size.
        SKImage? image;
        if (frame.RendererOwned)
        {
            // A source that drew into a texture of its own before the surface lent it one.
            if (_wrappedTextures.Remove(source, out var stale)) stale.Image.Dispose();
            image = gl.WrapFrame(frame);
            if (image is null) return;
        }
        else
        {
            bool haveWrapper = _wrappedTextures.TryGetValue(source, out var wrapped);
            if (!haveWrapper || wrapped.Frame != frame)
            {
                wrapped.Image?.Dispose();
                var made = gl.WrapFrame(frame);
                if (made is null)
                {
                    _wrappedTextures.Remove(source);
                    return;
                }
                wrapped = (frame, made);
                _wrappedTextures[source] = wrapped;
            }
            image = wrapped.Image;
        }

        var (drawRect, srcRect) = ComputeImageFit(fit, frame.Width, frame.Height,
            destRect.Width, destRect.Height, destRect);
        // A video at its coded size, centred by Contain on half a pixel, was blended across every row.
        FrameOnWholePixels(ref drawRect, ref srcRect);

        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        // A frame of linear light arrives in the producer's luminance units, not the canvas's.
        // The surface owns that conversion because only it knows what its own 1.0 is worth.
        _pooledPaint.ColorFilter = gl.FrameColorFilter(frame);
        Canvas.DrawImage(image, srcRect, ToSkRect(drawRect), FrameSampling, _pooledPaint);
        _pooledPaint.ColorFilter = null;
    }

    /// <summary>
    /// Drops the wrapper kept for a source, freeing its reference to the texture and to the
    /// source. Render thread. A source that goes for good says so through its surface's
    /// <see cref="IExternalGLSurface.ReleaseFrameTarget"/>, which drops it as the next frame
    /// begins; one that simply stops being drawn keeps it.
    /// </summary>
    public void ForgetGpuSource(IGpuImageSource source)
    {
        if (_wrappedTextures.Remove(source, out var wrapped))
            wrapped.Image.Dispose();
    }

    private void DrawPixelFrame(IPixelImageSource source, Rect destRect, ImageFit fit)
    {
        if (!TryWrapPixelFrame(source, out var image, out var format))
            return;

        var (drawRect, srcRect) = ComputeImageFit(fit, image.Width, image.Height,
            destRect.Width, destRect.Height, destRect);
        FrameOnWholePixels(ref drawRect, ref srcRect);

        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        if (NeedsForcedOpacity(format)) _pooledPaint.ColorFilter = ForceOpaque;
        Canvas.DrawImage(image, srcRect, ToSkRect(drawRect), FrameSampling, _pooledPaint);
        _pooledPaint.ColorFilter = null;
    }

    /// <summary>How far, in device pixels, a frame's drawn size may be from its own and still count as
    /// drawn at its own size: float error from layout's divisions (176 × 1.5 / 264), not a resample.</summary>
    private const float OneToOneSlack = 1f / 64f;

    /// <summary>
    /// A frame drawn at its own size, one of its pixels to one device pixel, moved so its pixels
    /// land on the device's: the drawn rect's origin goes to the nearest whole device pixel (rounded
    /// as fills are, so a picture keeps its place against the box around it) and its size to exactly
    /// the frame's. Left where layout put it, a still placed at x 221.555 was resampled bilinearly
    /// across every pixel and looked soft (plan 17, round 22, step 20: Reel's seek-bar card at 100 %).
    /// A pixel frame (<see cref="DrawPixelFrame"/>) and a GPU frame (<see cref="DrawGpuFrame"/>: a video
    /// through GL, or through Vulkan's GL interop) follow it, and since step 22 so does a still bitmap
    /// (<see cref="SkiaImageSource"/>, whole or a crop, and faded): an icon rasterized at its drawn size
    /// times the scale, or a poster fetched at its card's.
    ///
    /// <para>Only where that holds and the canvas only moves and scales evenly: drawn larger or
    /// smaller, the frame is resampled wherever it lands, and under a rotation, a skew or an uneven
    /// scale there is no grid to land on. Those draw as layout placed them. A crop that starts between
    /// two of the frame's pixels (<see cref="ImageFit.Cover"/> centring an odd difference) starts at
    /// the nearest one instead, or its pixels would still fall between the device's.</para>
    /// </summary>
    private void FrameOnWholePixels(ref Rect drawRect, ref SKRect srcRect)
    {
        if (!_deviceMatrixKnown) ReadDeviceMatrix();
        if (!_framesSnap) return;
        float s = _deviceScaleX, w = srcRect.Width, h = srcRect.Height;
        if (w <= 0f || h <= 0f
            || MathF.Abs(drawRect.Width * s - w) > OneToOneSlack
            || MathF.Abs(drawRect.Height * s - h) > OneToOneSlack)
            return;
        float tx = _deviceTransX, ty = _deviceTransY;
        float x = MathF.Round(s * drawRect.X + tx, MidpointRounding.AwayFromZero);
        float y = MathF.Round(s * drawRect.Y + ty, MidpointRounding.AwayFromZero);
        drawRect = new Rect((x - tx) / s, (y - ty) / s, w / s, h / s);
        float left = MathF.Round(srcRect.Left, MidpointRounding.AwayFromZero);
        float top = MathF.Round(srcRect.Top, MidpointRounding.AwayFromZero);
        if (left != srcRect.Left || top != srcRect.Top)
            srcRect = new SKRect(left, top, left + w, top + h);
    }

    /// <summary>
    /// Borrows <paramref name="source"/>'s current frame and wraps it as an image without
    /// copying. The borrow is held until the frame has been flushed — see
    /// <see cref="_heldFrames"/> — so the caller only draws the image and never releases it.
    /// On a GPU surface the frame is uploaded once per version and the texture drawn until the
    /// next (<see cref="_uploaded"/>).
    /// </summary>
    private bool TryWrapPixelFrame(IPixelImageSource source, out SKImage image, out PixelFormat format)
    {
        // Read before the borrow, so the frame borrowed is this version or a later one: a kept
        // texture is never older than the version it is kept under says.
        long version = source.Version;
        bool haveUploaded = _uploaded.TryGetValue(source, out var uploaded);
        // Uploaded in this frame counts as current too: a sink lends a second element of the
        // same frame the frame it lent the first, however many it has published since.
        if (haveUploaded && (uploaded.Version == version || uploaded.Frame == _frame))
        {
            _uploaded[source] = uploaded with { Frame = _frame };
            image = uploaded.Image;
            format = uploaded.Format;
            return true;
        }

        image = null!;
        format = default;
        if (!source.TryAcquire(out var frame))
            return false;

        var (colorType, alphaType) = frame.Format switch
        {
            PixelFormat.Rgba8888 => (SKColorType.Rgba8888, SKAlphaType.Premul),
            PixelFormat.Bgra8888 => (SKColorType.Bgra8888, SKAlphaType.Premul),
            PixelFormat.Rgbx8888 => (SKColorType.Rgba8888, SKAlphaType.Opaque),
            PixelFormat.Bgrx8888 => (SKColorType.Bgra8888, SKAlphaType.Opaque),
            // Skia expands a grey level into all three channels at draw time, on the GPU
            // as a swizzle of a one-channel texture, so a quarter of the bytes go up.
            PixelFormat.Gray8 => (SKColorType.Gray8, SKAlphaType.Opaque),
            _ => throw new ArgumentOutOfRangeException(nameof(frame.Format), frame.Format, null),
        };

        var info = new SKImageInfo(frame.Width, frame.Height, colorType, alphaType);
        // No copy: the image is a view over the source's bytes, so the borrow
        // outlives this call — see _heldFrames.
        var wrapped = SKImage.FromPixels(info, frame.Pixels, frame.Stride);
        if (wrapped is null)
        {
            source.Release(frame);
            return false;
        }
        _heldFrames.Add(new HeldFrame(source, frame, wrapped));
        image = wrapped;
        format = frame.Format;

        // Skia copies the bytes into the texture here; the borrow is still held until EndFrame,
        // as before. A texture it cannot make leaves the wrapper to upload at flush, as before.
        if (_gpu is not null && wrapped.ToTextureImage(_gpu, mipmapped: false) is { } texture)
        {
            if (haveUploaded) uploaded.Image.Dispose();
            _uploaded[source] = new Uploaded(texture, version, frame.Format, _frame);
            image = texture;
        }
        return true;
    }

    // Gray8 has no fourth byte to be garbage, so only the x formats need alpha forced.
    private static bool NeedsForcedOpacity(PixelFormat format) =>
        format is PixelFormat.Rgbx8888 or PixelFormat.Bgrx8888;

    private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);
    private static readonly SKSamplingOptions CubicSampling = new(SKCubicResampler.CatmullRom);

    private static SKSamplingOptions ToSkSampling(ImageSampling sampling, bool frameSource) => sampling switch
    {
        ImageSampling.Nearest => NearestSampling,
        ImageSampling.Linear => FrameSampling,
        ImageSampling.Cubic => CubicSampling,
        _ => frameSource ? FrameSampling : DownscaleSampling,
    };

    /// <summary>
    /// A rectangle of a still image or of a frame source's current frame, resampled as asked.
    /// A GPU source has no pixels here to cut from or to filter, so it draws whole as before.
    /// </summary>
    public void DrawImage(IImageSource source, Rect destRect, Rect sourceRect, ImageSampling sampling)
    {
        if (PdfText is not null && !DrawsInPdf(source)) return;
        if (source is SkiaSvgImageSource svg)
        {
            // It has no pixels to choose between: it is made for the size it is drawn at.
            DrawSvg(svg, destRect, ToSkRect(sourceRect), 1f);
            return;
        }
        SKImage image;
        bool forceOpaque = false, frameSource = false;
        if (source is IGpuImageSource && _glSurface is { SupportsExternalGL: true })
        {
            DrawImage(source, destRect, ImageFit.Fill);
            return;
        }
        if (source is IPixelImageSource pixelSource)
        {
            if (!TryWrapPixelFrame(pixelSource, out image, out var format))
                return;
            forceOpaque = NeedsForcedOpacity(format);
            frameSource = true;
        }
        else if (Still(source, out _) is { } still)
        {
            image = still;
        }
        else
        {
            return;
        }

        _pooledPaint.Reset();
        _pooledPaint.IsAntialias = true;
        if (forceOpaque) _pooledPaint.ColorFilter = ForceOpaque;
        Canvas.DrawImage(image, ToSkRect(sourceRect), ToSkRect(destRect), ToSkSampling(sampling, frameSource), _pooledPaint);
        _pooledPaint.ColorFilter = null;
    }

    private static (Rect drawRect, SKRect srcRect) ComputeImageFit(
        ImageFit fit, float srcW, float srcH, float destW, float destH, Rect destRect)
    {
        var fullSrc = new SKRect(0, 0, srcW, srcH);

        switch (fit)
        {
            case ImageFit.Fill:
                return (destRect, fullSrc);

            case ImageFit.None:
            {
                // Draw at natural size, centered
                float x = destRect.X + (destW - srcW) / 2;
                float y = destRect.Y + (destH - srcH) / 2;
                return (new Rect(x, y, srcW, srcH), fullSrc);
            }

            case ImageFit.Contain:
            {
                float scale = Math.Min(destW / srcW, destH / srcH);
                float w = srcW * scale;
                float h = srcH * scale;
                float x = destRect.X + (destW - w) / 2;
                float y = destRect.Y + (destH - h) / 2;
                return (new Rect(x, y, w, h), fullSrc);
            }

            case ImageFit.Cover:
            {
                float scale = Math.Max(destW / srcW, destH / srcH);
                float visibleW = destW / scale;
                float visibleH = destH / scale;
                float srcX = (srcW - visibleW) / 2;
                float srcY = (srcH - visibleH) / 2;
                return (destRect, new SKRect(srcX, srcY, srcX + visibleW, srcY + visibleH));
            }

            case ImageFit.ScaleDown:
            {
                // Like Contain but only shrink, never enlarge
                float scale = Math.Min(1f, Math.Min(destW / srcW, destH / srcH));
                float w = srcW * scale;
                float h = srcH * scale;
                float x = destRect.X + (destW - w) / 2;
                float y = destRect.Y + (destH - h) / 2;
                return (new Rect(x, y, w, h), fullSrc);
            }

            default:
                return (destRect, fullSrc);
        }
    }

    public Size MeasureText(string text, ResolvedInheritedStyle style)
    {
        if (string.IsNullOrEmpty(text) || _pipeline is null)
            return Size.Zero;

        // Route through the same pipeline DrawText uses so CJK / emoji characters
        // are measured with their fallback fonts, not the primary font's .notdef
        // (which would return 0 width and put the caret in the wrong place).
        var layout = _pipeline.Layout(text, style, float.PositiveInfinity, maxLines: 1);
        return layout.Size;
    }

    public ITextPrefixWidths? MeasureTextPrefixes(string text, ResolvedInheritedStyle style) =>
        _pipeline?.MeasurePrefixes(text, style);

    // A view in the pipeline's scratch, good until the next text call (IRenderContext's contract).
    public ITextPrefixWidths? MeasureTextPrefixes(string text, int start, int length, ResolvedInheritedStyle style) =>
        _pipeline?.MeasurePrefixes(text, start, length, style);

    public float MonospaceAsciiAdvance(ResolvedInheritedStyle style) =>
        _pipeline?.MonospaceAsciiAdvance(style) ?? 0f;

    public float MeasureTextWidth(ReadOnlySpan<char> text, ResolvedInheritedStyle style) =>
        text.IsEmpty || _pipeline is null ? 0f : _pipeline.MeasureWidth(text, style);

    public FontMetrics MeasureFont(ResolvedInheritedStyle style) =>
        _pipeline?.MeasureFont(style) ?? FontMetrics.Estimate(style, Size.Zero);

    public bool HasGlyph(ResolvedInheritedStyle style, int codePoint) =>
        _pipeline?.HasGlyph(style, codePoint) ?? true;

    public IReadOnlyList<TextLineBox> LayoutTextLines(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines)
    {
        if (string.IsNullOrEmpty(text) || _pipeline is null)
            return [];

        var layout = _pipeline.Layout(text, style, maxWidth, maxLines);
        var boxes = new TextLineBox[layout.Lines.Count];
        for (int i = 0; i < layout.Lines.Count; i++)
        {
            var line = layout.Lines[i];
            boxes[i] = new TextLineBox(line.Start, line.Length, line.OffsetY, line.Height, line.Width);
        }
        return boxes;
    }

    // ── Offset ↔ x mapping, direction-aware (docs/plans/14-bidi.md, stage 2) ──
    // All three go through the same laid-out line the text is drawn from, so a
    // caret, a click and a highlight agree with the glyphs on screen even when the
    // line's visual order is not its logical order.

    public float TextCaretX(string lineText, ResolvedInheritedStyle style, int offset)
    {
        var line = SingleLine(lineText, style);
        return line is null ? 0f : line.CaretXAt(offset, PrefixMeasurer(line, style));
    }

    // The line and its measurer found once; each boundary is then what TextCaretX gives for it.
    public void TextCaretXs(string lineText, ResolvedInheritedStyle style, Span<float> xs)
    {
        var line = SingleLine(lineText, style);
        if (line is null)
        {
            xs.Clear();
            return;
        }
        var measurer = PrefixMeasurer(line, style);
        for (int k = 0; k < xs.Length; k++)
            xs[k] = line.CaretXAt(k, measurer);
    }

    public int TextOffsetAtX(string lineText, ResolvedInheritedStyle style, float x)
    {
        var line = SingleLine(lineText, style);
        return line is null ? 0 : line.OffsetAtX(x, PrefixMeasurer(line, style));
    }

    public bool TryMoveCaretVisually(
        string lineText, ResolvedInheritedStyle style, int offset, bool right, out int result)
    {
        result = offset;
        var line = SingleLine(lineText, style);
        return line is not null
            && line.TryMoveCaretVisually(offset, right, out result, PrefixMeasurer(line, style));
    }

    public IReadOnlyList<TextRangeBox> TextSelectionRanges(
        string lineText, ResolvedInheritedStyle style, int from, int to)
    {
        var line = SingleLine(lineText, style);
        if (line is null) return [];
        line.VisualRanges(from, to, _rangeBuffer, PrefixMeasurer(line, style));
        if (_rangeBuffer.Count == 0) return [];
        var boxes = new TextRangeBox[_rangeBuffer.Count];
        for (int i = 0; i < _rangeBuffer.Count; i++)
            boxes[i] = new TextRangeBox(_rangeBuffer[i].X0, _rangeBuffer[i].X1);
        return boxes;
    }

    // The single laid-out line behind one string. Unbounded width and one line, so
    // this is the cached single-line layout DrawText and MeasureText already built.
    private TextLine? SingleLine(string lineText, ResolvedInheritedStyle style)
    {
        if (string.IsNullOrEmpty(lineText) || _pipeline is null) return null;
        var layout = _pipeline.Layout(lineText, style, float.PositiveInfinity, maxLines: 1);
        return layout.Lines.Count > 0 ? layout.Lines[0] : null;
    }

    // Only lines whose shaping merged clusters (ligatures, marks, emoji) need a
    // prefix measurer; for the 1:1 case the glyph array answers exactly and this
    // stays null, so the common path allocates no closure.
    private TextPrefixMeasurer? PrefixMeasurer(TextLine line, ResolvedInheritedStyle style)
    {
        var runs = line.Runs;
        for (int i = 0; i < runs.Count; i++)
            if (runs[i].GlyphCount != runs[i].Text.Length)
                return MeasurerFor(style);
        return null;
    }

    // One measurer per style, kept. A line that merged clusters asks for one every time it is
    // drawn with spans or a selection (for its backgrounds and decorations, and again for each
    // colour stretch), and a caret or a click on it asks again: a new closure each time was
    // ~120 B, ~1 KB a frame over two such lines in a viewer. Keyed by the style's value, which is
    // a struct: a key by reference would never find the one made before.
    private readonly Dictionary<ResolvedInheritedStyle, TextPrefixMeasurer> _prefixMeasurers = new();
    private const int PrefixMeasurerCacheMaxSize = 64;

    private TextPrefixMeasurer MeasurerFor(ResolvedInheritedStyle style)
    {
        if (_prefixMeasurers.TryGetValue(style, out var measurer))
            return measurer;
        if (_prefixMeasurers.Count >= PrefixMeasurerCacheMaxSize)
            _prefixMeasurers.Clear();
        return _prefixMeasurers[style] = NewMeasurer(style);
    }

    // Its own method because a lambda capturing a parameter makes C# allocate the closure on
    // entry to the method that declares it, so MeasurerFor would make one on a hit too. A prefix
    // is measured where it stands in the run's text (MeasureTextWidth, the width MeasureText
    // gives it, to the bit), not cut out as a string for every boundary asked about.
    private TextPrefixMeasurer NewMeasurer(ResolvedInheritedStyle style) =>
        (text, length) => MeasureTextWidth(text.AsSpan(0, length), style);

    public void DrawLine(Point from, Point to, Color color, float strokeWidth)
    {
        if (color.A == 0) return;
        _pooledPaint.Reset();
        _pooledPaint.Color = ToSkColor(color);
        _pooledPaint.IsStroke = true;
        _pooledPaint.IsAntialias = true;

        // Only axis-aligned lines snap. Every diagonal here is a glyph drawn by hand — the
        // checkmark in a checkbox, the two legs of a chevron — and forcing their endpoints onto
        // the grid kinks the shape rather than sharpening it. A horizontal or vertical rule has
        // no such shape to lose, so it gets the same treatment as a border: the band centred on
        // a snapped half-pixel so a whole number of device pixels is covered.
        bool horizontal = MathF.Abs(from.Y - to.Y) < 0.001f;
        bool vertical = MathF.Abs(from.X - to.X) < 0.001f;
        if (horizontal || vertical)
        {
            float w = SnapWidth(strokeWidth);
            _pooledPaint.StrokeWidth = w;
            float half = w / 2f;
            if (horizontal)
            {
                float y = SnapCoord(from.Y - half) + half;
                Canvas.DrawLine(SnapCoord(from.X), y, SnapCoord(to.X), y, _pooledPaint);
            }
            else
            {
                float x = SnapCoord(from.X - half) + half;
                Canvas.DrawLine(x, SnapCoord(from.Y), x, SnapCoord(to.Y), _pooledPaint);
            }
            return;
        }

        _pooledPaint.StrokeWidth = strokeWidth;
        Canvas.DrawLine(from.X, from.Y, to.X, to.Y, _pooledPaint);
    }

    /// <summary>
    /// A canvas's styled line (<see cref="ICanvasDrawingContext.DrawLine(Point, Point, Color, in StrokeStyle)"/>),
    /// in the window's coordinates, with <paramref name="paint"/> set up for the stroke's caps and
    /// dashes. A horizontal or vertical line snaps as <see cref="DrawLine"/> does, when the canvas
    /// is only scaled by the window's scale and moved: under a rotation or a zoom the device grid is
    /// not where the snap would put it, and the line keeps its coordinates.
    /// </summary>
    internal void DrawStyledLine(Point from, Point to, float strokeWidth, SKPaint paint)
    {
        bool horizontal = MathF.Abs(from.Y - to.Y) < 0.001f;
        bool vertical = MathF.Abs(from.X - to.X) < 0.001f;
        if ((horizontal || vertical) && OnDeviceGrid())
        {
            float w = SnapWidth(strokeWidth);
            paint.StrokeWidth = w;
            float half = w / 2f;
            if (horizontal)
            {
                float y = SnapCoord(from.Y - half) + half;
                Canvas.DrawLine(SnapCoord(from.X), y, SnapCoord(to.X), y, paint);
            }
            else
            {
                float x = SnapCoord(from.X - half) + half;
                Canvas.DrawLine(x, SnapCoord(from.Y), x, SnapCoord(to.Y), paint);
            }
            return;
        }
        paint.StrokeWidth = strokeWidth;
        Canvas.DrawLine(from.X, from.Y, to.X, to.Y, paint);
    }

    // Whether the canvas maps layout units onto the device grid as the frame set it up to: the
    // window's scale and a move, nothing else.
    private bool OnDeviceGrid()
    {
        var m = Canvas.TotalMatrix;
        return m.SkewX == 0f && m.SkewY == 0f && m.Persp0 == 0f && m.Persp1 == 0f
            && MathF.Abs(m.ScaleX - _scale) < 1e-4f && MathF.Abs(m.ScaleY - _scale) < 1e-4f;
    }

    public void FillPolygon(ReadOnlySpan<Point> points, Color fill)
    {
        if (points.Length < 3 || fill.A == 0) return;
        var path = PathThrough(points);
        path.Close();
        _pooledPaint.Reset();
        _pooledPaint.Color = ToSkColor(fill);
        _pooledPaint.IsAntialias = true;
        NativePath.Draw(Canvas, path, _pooledPaint);
    }

    public void DrawPolyline(ReadOnlySpan<Point> points, Color color, float strokeWidth)
    {
        if (points.Length < 2 || color.A == 0 || strokeWidth <= 0) return;
        var path = PathThrough(points);
        _pooledPaint.Reset();
        _pooledPaint.Color = ToSkColor(color);
        _pooledPaint.IsAntialias = true;
        _pooledPaint.IsStroke = true;
        _pooledPaint.StrokeWidth = strokeWidth;
        _pooledPaint.StrokeJoin = SKStrokeJoin.Round;
        _pooledPaint.StrokeCap = SKStrokeCap.Butt;
        NativePath.Draw(Canvas, path, _pooledPaint);
    }

    // The pooled path, emptied, through the points. The draw copies the geometry, so the path is
    // free again once it returns. A new SKPath per shape was ~80 B, and the shapes are drawn
    // again every frame: a terminal's Powerline separators (5.6 KB a frame over six prompt
    // lines), a rich text editor's ticks. SkiaSharp 4's SKPath costs the same again through its
    // own builder, so this is a builder drawn through NativePath.
    private SKPathBuilder PathThrough(ReadOnlySpan<Point> points)
    {
        var path = _pooledPath;
        path.Reset();
        path.MoveTo(points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++) path.LineTo(points[i].X, points[i].Y);
        return path;
    }

    public void PushClip(Rect clipRect)
    {
        _saveStack.Push(Canvas.Save());
        Canvas.ClipRect(ToSkRect(clipRect));
    }

    public void PushRoundedClip(Rect clipRect, CornerRadius radius)
    {
        _saveStack.Push(Canvas.Save());
        Canvas.ClipRoundRect(ToSkRoundRect(ToSkRect(clipRect), radius));
    }

    public Rect? ClipBounds
    {
        get
        {
            var r = Canvas.LocalClipBounds;
            return new Rect(r.Left, r.Top, r.Width, r.Height);
        }
    }

    public void PushTranslate(float x, float y)
    {
        _saveStack.Push(Canvas.Save() | MovedMatrix);
        Canvas.Translate(x, y);
        _deviceMatrixKnown = false;
    }

    public void PushOpacity(float opacity)
    {
        _pooledPaint.Reset();
        _pooledPaint.Color = new SKColor(255, 255, 255, (byte)(opacity * 255));
        _saveStack.Push(Canvas.SaveLayer(_pooledPaint));
    }

    public void PushOpacity(float opacity, Rect bounds)
    {
        _pooledPaint.Reset();
        _pooledPaint.Color = new SKColor(255, 255, 255, (byte)(opacity * 255));
        // Slack for pixel snapping, which can move an edge half a device pixel outward and widens
        // a sliver to a whole one: 1/scale in layout units, transformed or not, since snapping
        // ignores the transform. Skia rounds the bounds out to whole pixels itself.
        float pad = 1f / _scale;
        var rect = new SKRect(bounds.X - pad, bounds.Y - pad, bounds.Right + pad, bounds.Bottom + pad);
        _saveStack.Push(Canvas.SaveLayer(rect, _pooledPaint));
    }

    public void PushTransform(System.Numerics.Matrix3x2 m)
    {
        _saveStack.Push(Canvas.Save() | MovedMatrix);
        // SKMatrix rows: (scaleX, skewX, transX), (skewY, scaleY, transY).
        var sk = new SKMatrix(m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, 0f, 0f, 1f);
        Canvas.Concat(in sk);
        _deviceMatrixKnown = false;
    }

    public void Pop()
    {
        if (_saveStack.Count == 0) return;
        int save = _saveStack.Pop();
        if ((save & MovedMatrix) != 0) _deviceMatrixKnown = false;
        Canvas.RestoreToCount(save & ~MovedMatrix);
    }

    public ICanvasDrawingContext CreateCanvasContext(Rect bounds)
    {
        // One reusable instance: the context is only valid inside the canvas callback
        // it is handed to, and callbacks cannot nest (a canvas has no children), so
        // re-aiming the same object replaces a per-canvas-per-frame allocation.
        _canvasContext ??= new SkiaCanvasDrawingContext(this);
        _canvasContext.Bounds = bounds;
        return _canvasContext;
    }

    // ── Baselines on whole device pixels ──

    /// <summary>
    /// The baseline a blob whose glyphs all sit on it is drawn at: <paramref name="y"/> moved to
    /// the nearest whole device pixel, where the canvas only scales and moves.
    ///
    /// <para>Skia's GPU text-blob cache keeps a blob's glyph vertices per text blob and per
    /// fraction of a device pixel its origin was drawn at (<c>TextBlob::Key::Make</c> in Skia
    /// m119, which SkiaSharp 3.119 builds, and unchanged in m156, which SkiaSharp 4.156 builds),
    /// in a list per blob that every draw of it scans
    /// (<c>BlobIDCacheEntry::findBlobIndex</c>). The blob maps here share one blob between every
    /// run of the same face, size and text, so a cell or line drawn at many fractional heights
    /// piled up an entry per height for as long as the blob lived: plan 17, round 7 counted
    /// 819 → 5,815 entries scanned a frame over a 200-notch walk of a 300×10 table at 1.5×, and
    /// 170 → 1,217 in a 13 px JSON TextArea (whose line height is fractional at any scale). On a
    /// whole pixel each blob has an entry per fraction of x it is drawn at, which stays put.</para>
    ///
    /// <para>No pixel moves. Skia places a glyph drawn from its atlas ("direct mask") at
    /// <c>floor(device y + ½)</c>, subpixel positioning being along x only while the matrix has
    /// no skew; a glyph at the baseline lands on the same row from either y. That holds only
    /// for glyphs on the baseline (a mark the shaper raised keeps its fraction: its row is
    /// <c>floor(device y + offset + ½)</c>), for text Skia draws from its atlas — smaller than
    /// 162 device pixels on the GPU, where bigger text is a distance field (256 in the raster
    /// backend, then paths), hence the margin — and for a canvas that only scales and moves.
    /// Anything else draws at <paramref name="y"/>.</para>
    /// </summary>
    private float BaselineOnPixel(float y, float fontSize)
    {
        if (!SnapsBaselines) return y;
        if (!_deviceMatrixKnown) ReadDeviceMatrix();
        if (!_baselinesSnap || fontSize * _deviceMaxScale >= MaxSnappedDeviceTextSize) return y;
        // The device y as Skia works it out (t + s·y, in floats) and the y that maps to its whole
        // pixel. Floats do not always map back exactly (a few in a hundred, by a few millionths of
        // a pixel): those leave a handful of fractions per blob, not one per height.
        float s = _deviceScaleY, t = _deviceTransY;
        return (MathF.Floor(s * y + t + 0.5f) - t) / s;
    }

    /// <summary>Text this big or bigger, in device pixels, keeps its baseline where layout put
    /// it (<see cref="BaselineOnPixel"/>): Skia draws it as a distance field from 162 up.</summary>
    internal const float MaxSnappedDeviceTextSize = 128f;

    // The canvas matrix as text and pixel-frame draws read it: known until something moves the
    // matrix (a frame, a pushed translate or transform, or popping one; the pushes that move it
    // carry MovedMatrix on the save stack). Read once for all the text and frames drawn under it,
    // rather than a native call per blob.
    private bool _deviceMatrixKnown, _baselinesSnap, _framesSnap;
    private float _deviceScaleY, _deviceTransY, _deviceMaxScale, _deviceScaleX, _deviceTransX;
    private const int MovedMatrix = 1 << 30;

    /// <summary>Canvas matrices read for snapping baselines and pixel frames, for the tests that hold them to one
    /// per move of the matrix.</summary>
    internal long DeviceMatrixReads { get; private set; }

    /// <summary>Whether blobs of glyphs on their baseline draw at a whole device pixel. Off, text
    /// draws at the baseline layout gave it, as before: the reference the pixel tests hold it to.</summary>
    internal bool SnapsBaselines { get; set; } = true;

    /// <summary>The baseline the last text blob was drawn at, for the tests that look at it.</summary>
    internal float LastBlobBaseline { get; private set; }

    private void ReadDeviceMatrix()
    {
        var m = Canvas.TotalMatrix;
        DeviceMatrixReads++;
        _deviceMatrixKnown = true;
        _baselinesSnap = m.SkewX == 0f && m.SkewY == 0f && m.Persp0 == 0f && m.Persp1 == 0f && m.Persp2 == 1f
            && m.ScaleY != 0f && float.IsFinite(m.ScaleY) && float.IsFinite(m.TransY);
        _deviceScaleY = m.ScaleY;
        _deviceTransY = m.TransY;
        _deviceMaxScale = MathF.Max(MathF.Abs(m.ScaleX), MathF.Abs(m.ScaleY));
        // A pixel frame lands on whole pixels only under a move and an even, unflipped scale.
        _framesSnap = _baselinesSnap && m.ScaleX == m.ScaleY && m.ScaleX > 0f && float.IsFinite(m.TransX);
        _deviceScaleX = m.ScaleX;
        _deviceTransX = m.TransX;
    }

    // ── Text blob building (positioned from HarfBuzz-shaped glyphs) ──

    /// <summary>One shaped run at a baseline, in <see cref="_pooledPaint"/>: as a text blob, or
    /// as outlines under <see cref="TextAsOutlines"/>.</summary>
    private void DrawRun(ShapedRun run, float x, float y)
    {
        if (PdfText is { } pdf)
        {
            pdf.DrawRun(Canvas, run, x, y, _pooledPaint);
            return;
        }
        if (TextAsOutlines)
        {
            if (BuildShapedPath(run) is not { } path) return;
            Canvas.Save();
            Canvas.Translate(x, y);
            _pooledPaint.Style = SKPaintStyle.Fill;
            Canvas.DrawPath(path, _pooledPaint);
            Canvas.Restore();
            GlyphsDrawn += run.GlyphCount;
            return;
        }
        nint blob = BuildShapedBlob(run, out bool onBaseline);
        if (blob != 0)
        {
            LastBlobBaseline = onBaseline ? BaselineOnPixel(y, run.FontSize) : y;
            NativeTextBlob.Draw(Canvas, blob, x, LastBlobBaseline, _pooledPaint);
            GlyphsDrawn += run.GlyphCount;
        }
        // The cache, and so the blob, stays alive until the draw has returned.
        GC.KeepAlive(this);
    }

    private SKPath? BuildShapedPath(ShapedRun run)
    {
        if (_runPathCache.TryGetValue(run, out var cached))
            return cached;
        if (run.Glyphs.Length == 0)
            return null;

        var outlines = _glyphOutlines!;
        var typeface = (SKTypeface)run.Font.NativeHandle;
        using var builder = new SKPathBuilder();
        foreach (var glyph in run.Glyphs)
            outlines.Add(builder, typeface, (uint)glyph.GlyphId, run.FontSize, glyph.X, glyph.Y);
        var path = builder.Detach();

        if (_runPathCache.Count >= RunBlobCacheMaxSize)
            ClearRunPathCache();
        _runPathCache[run] = path;
        return path;
    }

    private void ClearRunPathCache()
    {
        foreach (var path in _runPathCache.Values)
            path?.Dispose();
        _runPathCache.Clear();
    }

    internal nint BlobOf(ShapedRun run) => BuildShapedBlob(run, out _);

    // The cached blob of a run, made on its first draw; 0 for a run with no glyphs. Whether its
    // glyphs all sit on the baseline comes with it.
    private nint BuildShapedBlob(ShapedRun run, out bool onBaseline)
    {
        ref var kept = ref CollectionsMarshal.GetValueRefOrNullRef(_runBlobCache, run);
        if (!Unsafe.IsNullRef(ref kept))
        {
            _runUse.Touch(ref kept, _frame);
            onBaseline = kept.OnBaseline;
            return kept.Blob;
        }

        onBaseline = false;
        int count = run.GlyphCount;
        if (count == 0)
            return 0;
        ReadOnlySpan<GlyphPosition> glyphs = run.GlyphsComposed || count > MaxBlobGlyphsComposed
            ? run.Glyphs
            : ComposedForBlob(run, count);

        var typeface = (SKTypeface)run.Font.NativeHandle;
        _pooledFont.Typeface = typeface;
        _pooledFont.Size = run.FontSize;

        // The raw buffer is a struct. AllocatePositionedRun hands out the same two spans in a
        // class, 56 B more per new blob wherever the compiler does not keep it on the stack:
        // NativeAOT's build of the perf suite heap-allocated it (scroll/jump 9.1 -> 6.3 KB/op).
        var buffer = _blobBuilder.AllocateRawPositionedRun(_pooledFont, glyphs.Length);
        var glyphSpan = buffer.Glyphs;
        var positionSpan = buffer.Positions;

        bool flat = true;
        for (int i = 0; i < glyphs.Length; i++)
        {
            glyphSpan[i] = (ushort)glyphs[i].GlyphId;
            positionSpan[i] = new SKPoint(glyphs[i].X, glyphs[i].Y);
            flat &= glyphs[i].Y == 0f;
        }

        nint blob = NativeTextBlob.Make(_blobBuilder);
        if (blob != 0) BlobsMade++;

        if (_runBlobCache.Count >= _runUse.SweepAt)
            Sweep(_runBlobCache, ref _runUse);
        _runBlobCache[run] = new KeptBlob(blob, glyphs.Length, _frame, flat);
        onBaseline = flat;
        _runUse.Added(glyphs.Length);
        return blob;
    }

    // The glyphs of a run whose array is not put together yet, in the kept buffer.
    private ReadOnlySpan<GlyphPosition> ComposedForBlob(ShapedRun run, int count)
    {
        if (_blobGlyphs is null || _blobGlyphs.Length < count)
            _blobGlyphs = new GlyphPosition[System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(count, 64))];
        var glyphs = _blobGlyphs.AsSpan(0, count);
        run.ComposeGlyphsInto(glyphs);
        return glyphs;
    }

    private void ClearRunBlobCache() => Empty(_runBlobCache, ref _runUse);

    private void Release(nint blob)
    {
        if (blob == 0) return;
        NativeTextBlob.Unref(blob);
        BlobsReleased++;
    }

    // ── Conversion helpers ──

    private static SKColor ToSkColor(Color c) => new(c.R, c.G, c.B, c.A);

    private static SKRect ToSkRect(Rect r) => new(r.X, r.Y, r.X + r.Width, r.Y + r.Height);

    // Returns the shared pooled SKRoundRect configured for the given rect/radii.
    // Valid until the next call — callers must not hold on to (or dispose) it.
    // Draw calls copy the geometry into the native command stream immediately,
    // so sequential reuse within a frame is safe.
    internal SKRoundRect ToSkRoundRect(SKRect rect, CornerRadius r)
    {
        _pooledRadii[0] = new SKPoint(r.TopLeft, r.TopLeft);
        _pooledRadii[1] = new SKPoint(r.TopRight, r.TopRight);
        _pooledRadii[2] = new SKPoint(r.BottomRight, r.BottomRight);
        _pooledRadii[3] = new SKPoint(r.BottomLeft, r.BottomLeft);
        _pooledRoundRect.SetRectRadii(rect, _pooledRadii);
        return _pooledRoundRect;
    }

    private static SKFontStyleWeight ToSkFontWeight(FontWeight weight) => weight switch
    {
        FontWeight.Thin => SKFontStyleWeight.Thin,
        FontWeight.Light => SKFontStyleWeight.Light,
        FontWeight.Regular => SKFontStyleWeight.Normal,
        FontWeight.Medium => SKFontStyleWeight.Medium,
        FontWeight.SemiBold => SKFontStyleWeight.SemiBold,
        FontWeight.Bold => SKFontStyleWeight.Bold,
        FontWeight.ExtraBold => SKFontStyleWeight.ExtraBold,
        FontWeight.Black => SKFontStyleWeight.Black,
        _ => SKFontStyleWeight.Normal
    };

    // A context nobody disposed still gives its blobs back, as the SKTextBlob wrappers' own
    // finalizers did: nothing can draw with an unreachable context, and Skia's unref is safe on
    // any thread. Everything else it holds is a SkiaSharp object with a finalizer of its own.
    ~SkiaRenderContext()
    {
        ClearRunBlobCache();
        ClearSubBlobCache();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        ReleaseHeldFrames();
        // Before the surface disposes the GPU context the textures belong to.
        foreach (var uploaded in _uploaded.Values) uploaded.Image.Dispose();
        _uploaded.Clear();
        foreach (var wrapped in _wrappedTextures.Values) wrapped.Image.Dispose();
        _wrappedTextures.Clear();
        ClearRunBlobCache();
        ClearSubBlobCache();
        ClearRunPathCache();
        ClearBlurFilters();
        ClearGradientShaders();
        ClearPlacedGradientShaders();
        ClearDashEffects();
        _blobBuilder.Dispose();
        _glyphOutlines?.Dispose();
        _boundsFont.Dispose();
        _pooledPaint.Dispose();
        _pooledFont.Dispose();
        _pooledRoundRect.Dispose();
        _pooledPath.Dispose();
        _pooledCanvasFont.Dispose();
    }
}
