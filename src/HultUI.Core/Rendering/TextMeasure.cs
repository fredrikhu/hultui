using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Rendering;

/// <summary>
/// Ambient text measurement usable from <c>Build()</c>, where no layout/measure
/// pass is running. The active window installs <see cref="Context"/> from its
/// render surface's measure context; the helpers measure a string in a given
/// style so application code can size, budget, or truncate text against real
/// glyph metrics instead of approximating by character count.
/// </summary>
/// <remarks>
/// This is main-thread ambient state, like the rest of the build/layout pipeline —
/// call it from the UI thread. Before the first window exists (or in a headless
/// setup that installs no context) the measure helpers return zero width, so
/// callers should treat a zero result as "unknown" and fall back gracefully.
/// </remarks>
public static class TextMeasure
{
    /// <summary>
    /// The measure context of the active window, or <c>null</c> before one exists.
    /// The framework sets this; application code normally only reads via the helpers.
    /// </summary>
    public static IMeasureContext? Context { get; set; }

    /// <summary>
    /// Measures a single line of <paramref name="text"/> in <paramref name="style"/>.
    /// Returns <see cref="Size.Zero"/> for empty text or when no context is installed.
    /// </summary>
    public static Size Measure(string text, ResolvedInheritedStyle style) =>
        string.IsNullOrEmpty(text) || Context is null
            ? Size.Zero
            : Context.MeasureText(text, style, float.PositiveInfinity, 1);

    /// <summary>
    /// How many spaces wide a tab in a text is. It is drawn as that much blank wherever it stands, not
    /// up to the next multiple of it: a line's tabs in front indent it, and a tab after other text
    /// leaves a gap but lines nothing up with the line above.
    /// </summary>
    public const int TabSpaces = 4;

    /// <summary>Width of a single line of <paramref name="text"/> in <paramref name="style"/>.</summary>
    public static float MeasureWidth(string text, ResolvedInheritedStyle style) =>
        Measure(text, style).Width;

    /// <summary>
    /// Size of <paramref name="text"/> wrapped into <paramref name="maxWidth"/> — the height
    /// covers every line the text breaks into. Lets a caller know how tall a label will be
    /// before it is built, which is what a virtualized list of wrapped rows needs in order to
    /// place rows it has not realized.
    /// <para>
    /// Measured through the same pipeline that will draw it — an unlimited line count, which
    /// is what makes text wrap — so the answer is the height the label actually occupies
    /// rather than an estimate. Returns <see cref="Size.Zero"/> when no context is installed
    /// or the width is unusable; treat that as "unknown" and fall back.
    /// </para>
    /// <para>
    /// Pass the label's <paramref name="spans"/> when it has bold, italic or resized ranges:
    /// they shape wider or taller and so wrap differently. Paint-only spans change nothing.
    /// </para>
    /// </summary>
    public static Size MeasureWrapped(string text, ResolvedInheritedStyle style, float maxWidth,
        IReadOnlyList<TextSpan>? spans = null)
    {
        if (Context is null || maxWidth <= 0) return Size.Zero;
        // A context that can answer the size without the layout does (IWrappedSizeContext).
        return Context is IWrappedSizeContext sizes
            ? sizes.MeasureWrapped(text ?? "", style, maxWidth, spans)
            : Context.MeasureText(text ?? "", style, maxWidth, null, TextOverflow.Clip, spans);
    }

    /// <summary>
    /// Width of <paramref name="text"/> at a font size/family, without building a full
    /// style. Fills the fields that don't affect width from the resolver defaults.
    /// </summary>
    public static float MeasureWidth(string text, float fontSize,
        string fontFamily = "sans-serif", FontWeight fontWeight = FontWeight.Regular) =>
        MeasureWidth(text, StyleFor(fontSize, fontFamily, fontWeight));

    /// <summary>
    /// The metrics of the font <paramref name="style"/> names (<see cref="IMeasureContext.MeasureFont"/>):
    /// the cell size of a monospace grid, the baseline, where an underline goes. Null when no
    /// context is installed.
    /// </summary>
    public static FontMetrics? MeasureFont(ResolvedInheritedStyle style) => Context?.MeasureFont(style);

    /// <summary>The metrics of a font at a size, without building a full style.</summary>
    public static FontMetrics? MeasureFont(float fontSize, string fontFamily = FontFamilies.SansSerif,
        FontWeight fontWeight = FontWeight.Regular) =>
        MeasureFont(StyleFor(fontSize, fontFamily, fontWeight));

    /// <summary>
    /// Whether the face <paramref name="style"/> resolves to has its own glyph for
    /// <paramref name="codePoint"/> (<see cref="IMeasureContext.HasGlyph"/>). Null when no context
    /// is installed.
    /// </summary>
    public static bool? HasGlyph(ResolvedInheritedStyle style, int codePoint) => Context?.HasGlyph(style, codePoint);

    /// <summary>
    /// Builds a minimal <see cref="ResolvedInheritedStyle"/> for measurement from a
    /// font size/family/weight, using the resolver defaults for the rest.
    /// </summary>
    public static ResolvedInheritedStyle StyleFor(float fontSize,
        string fontFamily = "sans-serif", FontWeight fontWeight = FontWeight.Regular) =>
        StyleResolver.DefaultStyle with
        {
            FontSize = fontSize,
            FontFamily = fontFamily,
            FontWeight = fontWeight,
        };
}
