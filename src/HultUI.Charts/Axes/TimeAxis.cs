using System.Globalization;

namespace HultUI.Charts;

/// <summary>
/// A time axis: ticks at calendar steps, from seconds to years, placed and labelled in local time
/// in the culture's own patterns. Values are <see cref="DateTime"/> ticks in UTC as doubles
/// (<see cref="ToValue(DateTime)"/>), exact to about 13 µs, which a chart of runs never needs finer.
/// </summary>
public sealed class TimeAxis : Axis
{
    private enum Unit { Second, Minute, Hour, Day, Week, Month, Year }

    private readonly record struct Step(Unit Unit, int Count, double ApproxSeconds);

    private static readonly Step[] Steps =
    [
        new(Unit.Second, 1, 1), new(Unit.Second, 2, 2), new(Unit.Second, 5, 5), new(Unit.Second, 10, 10),
        new(Unit.Second, 15, 15), new(Unit.Second, 30, 30),
        new(Unit.Minute, 1, 60), new(Unit.Minute, 2, 120), new(Unit.Minute, 5, 300), new(Unit.Minute, 10, 600),
        new(Unit.Minute, 15, 900), new(Unit.Minute, 30, 1800),
        new(Unit.Hour, 1, 3600), new(Unit.Hour, 2, 7200), new(Unit.Hour, 3, 10800), new(Unit.Hour, 6, 21600),
        new(Unit.Hour, 12, 43200),
        new(Unit.Day, 1, 86400), new(Unit.Day, 2, 172800),
        new(Unit.Week, 1, 604800), new(Unit.Week, 2, 1209600),
        new(Unit.Month, 1, 2629746), new(Unit.Month, 2, 5259492), new(Unit.Month, 3, 7889238), new(Unit.Month, 6, 15778476),
        new(Unit.Year, 1, 31556952), new(Unit.Year, 2, 63113904), new(Unit.Year, 5, 157784760),
        new(Unit.Year, 10, 315569520), new(Unit.Year, 20, 631139040), new(Unit.Year, 50, 1577847600),
        new(Unit.Year, 100, 3155695200),
    ];

    private readonly TimeZoneInfo _zone;

    private TimeAxis(TimeZoneInfo zone) => _zone = zone;

    private TimeAxis(TimeAxis other, TimeZoneInfo? zone = null) : base(other) => _zone = zone ?? other._zone;

    /// <summary>Steps chosen from the range, in local time.</summary>
    public static TimeAxis Auto() => new(TimeZoneInfo.Local);

    /// <summary>This axis placing and labelling ticks in <paramref name="zone"/> rather than local
    /// time: for tests, and for runs from a machine elsewhere.</summary>
    public TimeAxis InZone(TimeZoneInfo zone) => new(this, zone);

    /// <summary>This axis with a title, read as part of the chart's description.</summary>
    public TimeAxis Title(string? title) => new(this) { TitleText = title };

    /// <summary>This axis from <paramref name="from"/> to <paramref name="to"/> whatever the data.</summary>
    public TimeAxis Range(DateTime from, DateTime to) => new(this) { FixedMin = ToValue(from), FixedMax = ToValue(to) };

    /// <summary>This axis formatting dates in <paramref name="culture"/>.</summary>
    public TimeAxis Culture(CultureInfo culture) => new(this) { CultureOverride = culture };

    /// <summary>A time as this axis's value: UTC ticks. A time of unspecified kind counts as local.</summary>
    public static double ToValue(DateTime time) =>
        (time.Kind == DateTimeKind.Utc ? time : DateTime.SpecifyKind(time, DateTimeKind.Local).ToUniversalTime()).Ticks;

    /// <summary>A time as this axis's value: UTC ticks.</summary>
    public static double ToValue(DateTimeOffset time) => time.UtcTicks;

    /// <summary>A value back as a UTC time.</summary>
    public static DateTime FromValue(double value) =>
        new((long)Math.Clamp(Math.Round(value), DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);

    public override AxisScale Fit(double dataMin, double dataMax, int maxTicks = 6, bool includeZero = false)
    {
        maxTicks = Math.Max(2, maxTicks);
        double lo = FixedMin ?? dataMin, hi = FixedMax ?? dataMax;
        if (!Usable(lo) || !Usable(hi))
        {
            double now = ToValue(DateTime.UtcNow);
            lo = now - TimeSpan.TicksPerDay;
            hi = now;
        }
        if (lo > hi) (lo, hi) = (hi, lo);
        if (hi - lo < TimeSpan.TicksPerSecond) { lo -= TimeSpan.TicksPerSecond; hi += TimeSpan.TicksPerSecond; }

        double seconds = (hi - lo) / TimeSpan.TicksPerSecond;
        var step = Steps[^1];
        foreach (var s in Steps)
            if (seconds / s.ApproxSeconds <= maxTicks) { step = s; break; }

        // Not padded to whole steps, as a number axis is: a step of a month would leave a
        // month of nothing after the last run. The ticks are the calendar steps inside the data.
        var localLo = Local(lo);
        var ticks = new List<AxisTick>();
        bool spansDays = Local(hi).Date != localLo.Date;
        var culture = FormatCulture;
        var t = Floor(localLo, step);
        for (int guard = 0; guard < 1000; guard++)
        {
            double v = ToUtcValue(t);
            if (v > hi + 1e-3) break;
            if (v >= lo - 1e-3) ticks.Add(new AxisTick(v, Label(t, step, spansDays, first: ticks.Count == 0, culture)));
            t = Next(t, step);
        }
        return new AxisScale(this, lo, hi, false, ticks);
    }

    private DateTime Local(double value) => TimeZoneInfo.ConvertTimeFromUtc(FromValue(value), _zone);

    private double ToUtcValue(DateTime local)
    {
        // A local time skipped by a clock change is moved past it.
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (_zone.IsInvalidTime(unspecified)) unspecified = unspecified.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(unspecified, _zone).Ticks;
    }

    private static DateTime Floor(DateTime t, Step step)
    {
        switch (step.Unit)
        {
            case Unit.Second:
            {
                var s = t.Date.AddSeconds(Math.Floor(t.TimeOfDay.TotalSeconds / step.Count) * step.Count);
                return s;
            }
            case Unit.Minute:
                return t.Date.AddMinutes(Math.Floor(t.TimeOfDay.TotalMinutes / step.Count) * step.Count);
            case Unit.Hour:
                return t.Date.AddHours(Math.Floor(t.TimeOfDay.TotalHours / step.Count) * step.Count);
            case Unit.Day:
                return t.Date;
            case Unit.Week:
            {
                int back = ((int)t.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
                return t.Date.AddDays(-back);
            }
            case Unit.Month:
                return new DateTime(t.Year, (t.Month - 1) / step.Count * step.Count + 1, 1);
            default:
                return new DateTime(Math.Max(1, t.Year / step.Count * step.Count), 1, 1);
        }
    }

    private static DateTime Next(DateTime t, Step step) => step.Unit switch
    {
        Unit.Second => t.AddSeconds(step.Count),
        Unit.Minute => t.AddMinutes(step.Count),
        Unit.Hour => t.AddHours(step.Count),
        Unit.Day => t.AddDays(step.Count),
        Unit.Week => t.AddDays(7 * step.Count),
        Unit.Month => t.AddMonths(step.Count),
        _ => t.Year + step.Count > 9999 ? DateTime.MaxValue : t.AddYears(step.Count),
    };

    private static string Label(DateTime t, Step step, bool spansDays, bool first, CultureInfo culture)
    {
        var f = culture.DateTimeFormat;
        switch (step.Unit)
        {
            case Unit.Second:
                return t.ToString(f.LongTimePattern, culture);
            case Unit.Minute:
            case Unit.Hour:
                // A tick at midnight, on an axis over several days, says which day it starts.
                return spansDays && t.TimeOfDay == TimeSpan.Zero
                    ? t.ToString(ShortMonth(f.MonthDayPattern), culture)
                    : t.ToString(f.ShortTimePattern, culture);
            case Unit.Day:
            case Unit.Week:
                return t.ToString(ShortMonth(f.MonthDayPattern), culture);
            case Unit.Month:
                // The year where it changes, and on the first tick, so it is always said once.
                return t.Month == 1 || first || step.Count >= 6
                    ? t.ToString(ShortMonth(f.YearMonthPattern), culture)
                    : t.ToString("MMM", culture);
            default:
                return t.ToString("yyyy", culture);
        }
    }

    /// <summary>The pattern with an abbreviated month: "MMMM dd" becomes "MMM d".</summary>
    private static string ShortMonth(string pattern) =>
        pattern.Replace("MMMM", "MMM").Replace("dd", "d");

    public override string FormatValue(double value)
    {
        if (!Usable(value)) return "–";
        return Local(value).ToString("g", FormatCulture);
    }

    public override string FormatValue(double value, double error) => FormatValue(value);
}
