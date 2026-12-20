using System.Globalization;

namespace HultUI.Charts;

/// <summary>
/// A number axis, linear or logarithmic, with ticks at 1, 2, 2.5 and 5 × 10ⁿ. The presets
/// carry units: <see cref="Duration"/> takes nanoseconds and labels in ns, µs, ms or s;
/// <see cref="Bytes"/> takes bytes and labels in B to GB (1024-based); <see cref="Ratio"/> is a
/// log scale around 1 with a "×" suffix; <see cref="Percent"/> takes fractions (0.25 is 25 %).
/// A linear axis labels all its ticks in one unit, chosen from the range, so the labels line up.
/// </summary>
public sealed class NumberAxis : Axis
{
    private enum Kind { Linear, Log, Ratio }

    private readonly Kind _kind;
    private readonly Unit[] _units;
    private readonly Func<double, string>? _format;

    private readonly record struct Unit(double Factor, string Suffix);

    private static readonly Unit[] NoUnits = [new(1, "")];
    private static readonly Unit[] DurationUnits = [new(1, " ns"), new(1e3, " µs"), new(1e6, " ms"), new(1e9, " s")];
    private static readonly Unit[] ByteUnits = [new(1, " B"), new(1024, " KB"), new(1024 * 1024, " MB"), new(1024d * 1024 * 1024, " GB")];
    private static readonly Unit[] PercentUnits = [new(0.01, " %")];
    private static readonly Unit[] RatioUnits = [new(1, "×")];

    private NumberAxis(Kind kind, Unit[] units, Func<double, string>? format)
    {
        _kind = kind;
        _units = units;
        _format = format;
    }

    private NumberAxis(NumberAxis other) : base(other)
    {
        _kind = other._kind;
        _units = other._units;
        _format = other._format;
    }

    private NumberAxis(NumberAxis other, Kind kind) : this(other) => _kind = kind;

    /// <summary>A plain linear axis; <paramref name="format"/>, when given, labels every tick and
    /// value.</summary>
    public static NumberAxis Linear(Func<double, string>? format = null) => new(Kind.Linear, NoUnits, format);

    /// <summary>A plain log axis: ticks at powers of ten, and at 2 and 5 between them when the range
    /// spans three decades or fewer. Values at or below zero fall at the low end.</summary>
    public static NumberAxis Log(Func<double, string>? format = null) => new(Kind.Log, NoUnits, format);

    /// <summary>Nanoseconds, labelled in ns, µs, ms or s: one unit for the whole axis, chosen
    /// from the range.</summary>
    public static NumberAxis Duration() => new(Kind.Linear, DurationUnits, null);

    /// <summary>Bytes, labelled in B, KB, MB or GB (1024-based), one unit for the whole axis.</summary>
    public static NumberAxis Bytes() => new(Kind.Linear, ByteUnits, null);

    /// <summary>Ratios on a log scale around 1 ("0.5×", "1×", "2×"), the range made even on both
    /// sides of 1 so that twice as fast and twice as slow are the same length.</summary>
    public static NumberAxis Ratio() => new(Kind.Ratio, RatioUnits, null);

    /// <summary>Fractions, labelled as percentages: 0.25 is "25 %".</summary>
    public static NumberAxis Percent() => new(Kind.Linear, PercentUnits, null);

    /// <summary>Whether this axis maps values by their logarithm.</summary>
    public bool IsLog => _kind != Kind.Linear;

    /// <summary>This axis with a title, read as part of the chart's description.</summary>
    public NumberAxis Title(string? title) => new(this) { TitleText = title };

    /// <summary>The same axis on a log scale, its units, title, range and culture kept: a duration
    /// or size over several decades, each tick in the unit that suits it ("100 ns", "1 µs",
    /// "10 ms"). A log or ratio axis is returned as it is.</summary>
    public NumberAxis Logarithmic() => _kind == Kind.Linear ? new NumberAxis(this, Kind.Log) : this;

    /// <summary>This axis with both ends fixed, so two charts side by side can share a scale.</summary>
    public NumberAxis Range(double min, double max) => new(this) { FixedMin = min, FixedMax = max };

    /// <summary>This axis formatting numbers in <paramref name="culture"/> rather than the current
    /// culture.</summary>
    public NumberAxis Culture(CultureInfo culture) => new(this) { CultureOverride = culture };

    public override AxisScale Fit(double dataMin, double dataMax, int maxTicks = 6, bool includeZero = false)
    {
        maxTicks = Math.Max(2, maxTicks);
        double lo = FixedMin ?? dataMin, hi = FixedMax ?? dataMax;
        if (!Usable(lo) || !Usable(hi)) { lo = _kind == Kind.Linear ? 0 : 1; hi = _kind == Kind.Linear ? 1 : 10; }
        if (lo > hi) (lo, hi) = (hi, lo);
        return _kind switch
        {
            Kind.Linear => FitLinear(lo, hi, maxTicks, includeZero),
            Kind.Log => FitLog(lo, hi, maxTicks),
            _ => FitRatio(lo, hi, maxTicks),
        };
    }

    private AxisScale FitLinear(double lo, double hi, int maxTicks, bool includeZero)
    {
        if (lo == hi)
        {
            double d = lo == 0 ? 1 : Math.Abs(lo) * 0.1;
            if (FixedMin is null) lo -= d;
            if (FixedMax is null) hi += d;
        }
        if (includeZero)
        {
            if (FixedMin is null) lo = Math.Min(lo, 0);
            if (FixedMax is null) hi = Math.Max(hi, 0);
        }

        var unit = UnitFor(Math.Max(Math.Abs(lo), Math.Abs(hi)));
        double ulo = lo / unit.Factor, uhi = hi / unit.Factor;
        double step = NiceStep((uhi - ulo) / maxTicks);
        double start = FixedMin is null ? Math.Floor(ulo / step + 1e-9) * step : ulo;
        double end = FixedMax is null ? Math.Ceiling(uhi / step - 1e-9) * step : uhi;
        // A range on one side of zero stays there: padding never makes positive data cross it.
        if (lo >= 0 && start < 0) start = 0;
        if (hi <= 0 && end > 0) end = 0;

        int decimals = DecimalsFor(step);
        var ticks = new List<AxisTick>();
        foreach (double u in StepTicks(start, end, step))
            ticks.Add(new AxisTick(u * unit.Factor, Label(u, decimals, unit)));
        return new AxisScale(this, start * unit.Factor, end * unit.Factor, false, ticks);
    }

    private AxisScale FitLog(double lo, double hi, int maxTicks)
    {
        if (!(hi > 0)) hi = 1;
        if (!(lo > 0)) lo = hi / 1000;
        if (lo == hi) { lo /= 2; hi *= 2; }

        double decades = Math.Log10(hi) - Math.Log10(lo);
        if (decades < 1) return LogOverLinearTicks(lo, hi, maxTicks);

        int kLo = (int)Math.Floor(Math.Log10(lo) + 1e-9), kHi = (int)Math.Ceiling(Math.Log10(hi) - 1e-9);
        int every = Math.Max(1, (int)Math.Ceiling((kHi - kLo) / (double)maxTicks));
        bool between = kHi - kLo <= 3;
        double min = FixedMin is null ? Math.Pow(10, kLo) : lo;
        double max = FixedMax is null ? Math.Pow(10, kHi) : hi;
        var ticks = new List<AxisTick>();
        for (int k = kLo; k <= kHi; k++)
        {
            double pow = Math.Pow(10, k);
            if ((k - kLo) % every == 0) Add(pow);
            if (between && k < kHi) { Add(2 * pow); Add(5 * pow); }
        }
        return new AxisScale(this, min, max, true, ticks);

        void Add(double v)
        {
            if (v < min * (1 - 1e-9) || v > max * (1 + 1e-9)) return;
            ticks.Add(new AxisTick(v, FormatTick(v)));
        }
    }

    private AxisScale FitRatio(double lo, double hi, int maxTicks)
    {
        if (!(hi > 0)) hi = 1;
        if (!(lo > 0)) lo = Math.Min(hi, 1) / 2;
        // Even on both sides of 1 in log space, and always holding 1.
        if (FixedMin is null && FixedMax is null)
        {
            double far = Math.Max(Math.Max(hi, 1 / lo), 1.1);
            lo = 1 / far;
            hi = far;
        }
        if (lo == hi) { lo /= 2; hi *= 2; }

        double span = Math.Log2(hi) - Math.Log2(lo);
        if (span < 2) return LogOverLinearTicks(lo, hi, maxTicks);

        // Powers of two: …, 0.25×, 0.5×, 1×, 2×, 4×, …
        double kStep = Math.Max(1, Math.Round(NiceStep(span / maxTicks)));
        double kLo = Math.Floor(Math.Log2(lo) / kStep + 1e-9) * kStep;
        double kHi = Math.Ceiling(Math.Log2(hi) / kStep - 1e-9) * kStep;
        double min = FixedMin is null ? Math.Pow(2, kLo) : lo;
        double max = FixedMax is null ? Math.Pow(2, kHi) : hi;
        var ticks = new List<AxisTick>();
        for (double k = kLo; k <= kHi + 1e-9; k += kStep)
        {
            double v = Math.Pow(2, k);
            if (v >= min * (1 - 1e-9) && v <= max * (1 + 1e-9)) ticks.Add(new AxisTick(v, FormatTick(v)));
        }
        return new AxisScale(this, min, max, true, ticks);
    }

    /// <summary>A log axis less than a decade (or a factor of 4 of ratios) wide: ticks at linear
    /// steps, which read better there than powers do, still placed by their logarithm.</summary>
    private AxisScale LogOverLinearTicks(double lo, double hi, int maxTicks)
    {
        // In one unit chosen from the range, as a linear axis labels its ticks (a ratio has one).
        var unit = _kind == Kind.Ratio ? _units[0] : UnitFor(Math.Max(Math.Abs(lo), Math.Abs(hi)));
        double ulo = lo / unit.Factor, uhi = hi / unit.Factor;
        double step = NiceStep((uhi - ulo) / maxTicks);
        double start = FixedMin is null ? Math.Floor(ulo / step + 1e-9) * step : ulo;
        double end = FixedMax is null ? Math.Ceiling(uhi / step - 1e-9) * step : uhi;
        if (!(start > 0)) start = ulo; // a log range cannot reach zero
        int decimals = DecimalsFor(step);
        var ticks = new List<AxisTick>();
        foreach (double u in StepTicks(start, end, step))
            if (u > 0) ticks.Add(new AxisTick(u * unit.Factor, _format?.Invoke(u * unit.Factor) ?? Label(u, decimals, unit)));
        return new AxisScale(this, start * unit.Factor, end * unit.Factor, true, ticks);
    }

    private Unit UnitFor(double magnitude)
    {
        var unit = _units[0];
        foreach (var u in _units)
            if (magnitude >= u.Factor * (1 - 1e-9)) unit = u;
        return unit;
    }

    private string Label(double inUnit, int decimals, Unit unit)
    {
        if (_format is not null) return _format(inUnit * unit.Factor);
        if (inUnit == 0 && unit.Suffix != "×") return "0";
        return inUnit.ToString("N" + decimals, FormatCulture) + unit.Suffix;
    }

    /// <summary>A tick on a log axis: in the unit that suits it, with the digits it needs.</summary>
    private string FormatTick(double v)
    {
        if (_format is not null) return _format(v);
        var unit = _kind == Kind.Ratio ? _units[0] : UnitFor(Math.Abs(v));
        double inUnit = v / unit.Factor;
        int decimals = 0;
        while (decimals < 6 && Math.Abs(Math.Round(inUnit, decimals) - inUnit) > Math.Abs(inUnit) * 1e-9) decimals++;
        return Label(inUnit, decimals, unit);
    }

    public override string FormatValue(double value)
    {
        if (_format is not null) return _format(value);
        if (!Usable(value)) return "–";
        var unit = _kind == Kind.Ratio ? _units[0] : UnitFor(Math.Abs(value));
        double inUnit = value / unit.Factor;
        int decimals = SignificantDecimals(inUnit);
        return inUnit.ToString("N" + decimals, FormatCulture) + unit.Suffix;
    }

    public override string FormatValue(double value, double error)
    {
        if (_format is not null) return $"{_format(value)} ± {_format(error)}";
        if (!Usable(value) || !Usable(error)) return FormatValue(value);
        var unit = _kind == Kind.Ratio ? _units[0] : UnitFor(Math.Abs(value));
        double inUnit = value / unit.Factor;
        int decimals = SignificantDecimals(inUnit);
        var culture = FormatCulture;
        return inUnit.ToString("N" + decimals, culture) + unit.Suffix + " ± " +
            (error / unit.Factor).ToString("N" + decimals, culture) + unit.Suffix;
    }
}
