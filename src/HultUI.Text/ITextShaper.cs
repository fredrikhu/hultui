namespace HultUI.Text;

public interface ITextShaper
{
    /// <summary>
    /// Shapes one directional run. <paramref name="rtl"/> sets the shaping
    /// direction explicitly — the pipeline resolves direction per UAX #9 and never
    /// lets the shaper guess, because a guess is per-buffer and mixed-direction
    /// text needs it per-run (docs/plans/14-bidi.md).
    /// <para>A tab is blank, <see cref="HultUI.Core.Rendering.TextMeasure.TabSpaces"/> spaces wide wherever
    /// it stands in the run: the pipeline adds a line up from words shaped apart, so a width that depended
    /// on where the tab is in its line would not add up.</para>
    /// </summary>
    ShapedRun Shape(string text, IResolvedFont font, float fontSize, bool rtl = false);
}
