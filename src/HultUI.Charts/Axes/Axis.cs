using System.Globalization;

namespace HultUI.Charts;

/// <summary>One labelled tick on an axis, at <see cref="Value"/> in the data's own units.</summary>
public readonly record struct AxisTick(double Value, string Label);

/// <summary>
/// An axis: how a chart turns values into positions and labels. <see cref="Fit"/> settles it on
/// some data, giving an <see cref="AxisScale"/>. Axes are immutable: <c>Title</c>, <c>Range</c>
/// and <c>Culture</c> return a changed copy, so one preset can be shared by several charts.
/// </summary>
public abstract class Axis
{
    private protected Axis() { }

    private protected Axis(Axis other)
    {
        TitleText = other.TitleText;
        FixedMin = other.FixedMin;
        FixedMax = other.FixedMax;
        CultureOverride = other.CultureOverride;
    }

    /// <summary>The axis's title, read as part of the chart's description; null for none.</summary>
    public string? TitleText { get; private protected set; }

    /// <summary>The fixed lower end from <c>Range</c>, or null to follow the data.</summary>
    public double? FixedMin { get; private protected set; }

    /// <summary>The fixed upper end from <c>Range</c>, or null to follow the data.</summary>
    public double? FixedMax { get; private protected set; }

    /// <summary>The culture from <c>Culture</c>, or null for the current culture at format time.</summary>
    public CultureInfo? CultureOverride { get; private protected set; }

    private protected CultureInfo FormatCulture => CultureOverride ?? CultureInfo.CurrentCulture;

    /// <summary>
    /// Settles the axis on data running from <paramref name="dataMin"/> to
    /// <paramref name="dataMax"/>: the range padded out to the next tick (unless
    /// <c>Range</c> fixed an end), and about <paramref name="maxTicks"/> ticks at steps that read
    /// well. <paramref name="includeZero"/> stretches the range to zero, as bars want. NaN or
    /// infinite ends, as from no data, give a default range.
    /// </summary>
    public abstract AxisScale Fit(double dataMin, double dataMax, int maxTicks = 6, bool includeZero = false);

    /// <summary>One value as a tooltip or a screen reader gives it: in the unit that suits the value
    /// itself, to three significant digits ("1.24 µs").</summary>
    public abstract string FormatValue(double value);

    /// <summary>A value and its error, both in the value's unit and to the value's precision
    /// ("1.24 µs ± 0.03 µs").</summary>
    public virtual string FormatValue(double value, double error) =>
        $"{FormatValue(value)} ± {FormatValue(error)}";

    // ── Shared tick arithmetic ──

    /// <summary>The least of 1, 2, 2.5, 5 × 10ⁿ at or above <paramref name="raw"/>.</summary>
    internal static double NiceStep(double raw)
    {
        if (!(raw > 0) || double.IsInfinity(raw)) return 1;
        int exp = (int)Math.Floor(Math.Log10(raw));
        double pow = Math.Pow(10, exp);
        double f = raw / pow;
        const double eps = 1e-9;
        double nice = f <= 1 + eps ? 1 : f <= 2 + eps ? 2 : f <= 2.5 + eps ? 2.5 : f <= 5 + eps ? 5 : 10;
        return nice * pow;
    }

    /// <summary>How many decimals the labels of ticks <paramref name="step"/> apart need.</summary>
    internal static int DecimalsFor(double step)
    {
        if (!(step > 0)) return 0;
        int exp = (int)Math.Floor(Math.Log10(step) + 1e-9);
        double mantissa = step / Math.Pow(10, exp);
        int d = Math.Max(0, -exp);
        // 2.5, 0.25: one more digit than the power of ten says, while below 10.
        if (Math.Abs(mantissa - 2.5) < 1e-6 && exp <= 0) d++;
        return Math.Min(d, 12);
    }

    /// <summary>Decimals for three significant digits of <paramref name="value"/>.</summary>
    internal static int SignificantDecimals(double value, int digits = 3)
    {
        double a = Math.Abs(value);
        if (a == 0 || double.IsNaN(a) || double.IsInfinity(a)) return 0;
        int exp = (int)Math.Floor(Math.Log10(a) + 1e-12);
        return Math.Clamp(digits - 1 - exp, 0, 12);
    }

    /// <summary>The ticks from <paramref name="start"/> to <paramref name="end"/>,
    /// <paramref name="step"/> apart, each a whole multiple of the step (so no drift).</summary>
    internal static List<double> StepTicks(double start, double end, double step)
    {
        var ticks = new List<double>();
        if (!(step > 0)) return ticks;
        long first = (long)Math.Ceiling(start / step - 1e-9);
        long last = (long)Math.Floor(end / step + 1e-9);
        if (last - first > 1000) last = first + 1000;
        int decimals = DecimalsFor(step) + 1;
        for (long i = first; i <= last; i++)
        {
            double v = Math.Round(i * step, Math.Min(15, decimals + 3));
            ticks.Add(v == 0 ? 0 : v); // no -0
        }
        return ticks;
    }

    internal static bool Usable(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
}

/// <summary>
/// What an axis settled on for some data (<see cref="Axis.Fit"/>): its range, its ticks, and
/// where a value falls between two pixel positions.
/// </summary>
public sealed class AxisScale
{
    internal AxisScale(Axis axis, double min, double max, bool isLog, IReadOnlyList<AxisTick> ticks)
    {
        Axis = axis;
        Min = min;
        Max = max;
        IsLog = isLog;
        Ticks = ticks;
    }

    /// <summary>The axis this was fitted from, for formatting values.</summary>
    public Axis Axis { get; }

    /// <summary>The low end of the range, in the data's units.</summary>
    public double Min { get; }

    /// <summary>The high end of the range, in the data's units.</summary>
    public double Max { get; }

    /// <summary>Whether values map by their logarithm.</summary>
    public bool IsLog { get; }

    /// <summary>The labelled ticks, low to high, all inside the range.</summary>
    public IReadOnlyList<AxisTick> Ticks { get; }

    /// <summary>Where <paramref name="value"/> falls in the range: 0 at <see cref="Min"/>, 1 at
    /// <see cref="Max"/>, outside 0–1 outside the range. On a log scale a value at or below 0
    /// falls at <see cref="Min"/>.</summary>
    public double Fraction(double value)
    {
        if (IsLog)
        {
            if (!(value > 0)) return 0;
            double lo = Math.Log(Min), hi = Math.Log(Max);
            return hi == lo ? 0.5 : (Math.Log(value) - lo) / (hi - lo);
        }
        return Max == Min ? 0.5 : (value - Min) / (Max - Min);
    }

    /// <summary>The value at <paramref name="fraction"/> of the range, the inverse of
    /// <see cref="Fraction"/>.</summary>
    public double ValueAt(double fraction) => IsLog
        ? Math.Exp(Math.Log(Min) + (Math.Log(Max) - Math.Log(Min)) * fraction)
        : Min + (Max - Min) * fraction;

    /// <summary>Where <paramref name="value"/> falls between pixel positions
    /// <paramref name="start"/> (at <see cref="Min"/>) and <paramref name="end"/>
    /// (at <see cref="Max"/>); <paramref name="end"/> may be the smaller, as a y axis's is.</summary>
    public float Position(double value, float start, float end) =>
        (float)(start + (end - start) * Fraction(value));
}
