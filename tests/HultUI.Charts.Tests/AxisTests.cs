using System.Globalization;
using Xunit;

namespace HultUI.Charts.Tests;

/// <summary>
/// Tick steps, ranges and labels of every axis preset (CHARTS.md §3), in the invariant culture
/// and, for time, in UTC.
/// </summary>
public sealed class AxisTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string[] Labels(AxisScale s) => s.Ticks.Select(t => t.Label).ToArray();

    [Theory]
    [InlineData(0.13, 0.2)]
    [InlineData(1, 1)]
    [InlineData(1.0000000001, 1)]
    [InlineData(2.2, 2.5)]
    [InlineData(3, 5)]
    [InlineData(7, 10)]
    [InlineData(1000, 1000)]
    [InlineData(0.0042, 0.005)]
    public void NiceStep_IsTheLeastOf1_2_2point5_5TimesAPowerOfTenAtOrAbove(double raw, double nice) =>
        Assert.Equal(nice, Axis.NiceStep(raw), 12);

    [Fact]
    public void Duration_UnderAMicrosecond_LabelsInNanoseconds()
    {
        var s = NumberAxis.Duration().Culture(Inv).Fit(0, 800, includeZero: true);
        Assert.Equal(["0", "200 ns", "400 ns", "600 ns", "800 ns"], Labels(s));
        Assert.Equal(0, s.Min);
        Assert.Equal(800, s.Max);
    }

    [Fact]
    public void Duration_OverAMicrosecond_LabelsEveryTickInMicroseconds_PaddedToTheNextTick()
    {
        var s = NumberAxis.Duration().Culture(Inv).Fit(0, 1240, includeZero: true);
        Assert.Equal(["0", "0.25 µs", "0.50 µs", "0.75 µs", "1.00 µs", "1.25 µs"], Labels(s));
        Assert.Equal(1250, s.Max, 6);
        Assert.Equal(500, s.Ticks[2].Value, 6);
    }

    [Fact]
    public void Duration_InMillisecondsAndSeconds()
    {
        Assert.Equal(["0", "1 ms", "2 ms", "3 ms", "4 ms"],
            Labels(NumberAxis.Duration().Culture(Inv).Fit(0, 3.2e6, includeZero: true)));
        Assert.Equal(["0", "0.5 s", "1.0 s", "1.5 s", "2.0 s", "2.5 s"],
            Labels(NumberAxis.Duration().Culture(Inv).Fit(0, 2.5e9, includeZero: true)));
    }

    [Fact]
    public void Bytes_Are1024Based()
    {
        Assert.Equal(["0", "200 B", "400 B", "600 B", "800 B", "1,000 B"],
            Labels(NumberAxis.Bytes().Culture(Inv).Fit(0, 900, includeZero: true)));
        Assert.Equal(["0", "0.25 KB", "0.50 KB", "0.75 KB", "1.00 KB", "1.25 KB", "1.50 KB"],
            Labels(NumberAxis.Bytes().Culture(Inv).Fit(0, 1536, includeZero: true)));
        var mb = NumberAxis.Bytes().Culture(Inv).Fit(0, 3.5 * 1024 * 1024, includeZero: true);
        Assert.Equal(["0", "1 MB", "2 MB", "3 MB", "4 MB"], Labels(mb));
        Assert.Equal(1024 * 1024, mb.Ticks[1].Value);
        Assert.Equal(["0", "0.5 GB", "1.0 GB", "1.5 GB", "2.0 GB", "2.5 GB", "3.0 GB"],
            Labels(NumberAxis.Bytes().Culture(Inv).Fit(0, 2.9 * 1024 * 1024 * 1024, includeZero: true)));
    }

    [Fact]
    public void Percent_TakesFractions()
    {
        var s = NumberAxis.Percent().Culture(Inv).Fit(0, 0.37);
        Assert.Equal(["0", "10 %", "20 %", "30 %", "40 %"], Labels(s));
        Assert.Equal(0.4, s.Max, 9);
        Assert.Equal("25.3 %", NumberAxis.Percent().Culture(Inv).FormatValue(0.253));
    }

    [Fact]
    public void Linear_CrossesZero_OnlyWhenTheDataDoes()
    {
        Assert.Equal(["-4", "-2", "0", "2", "4", "6", "8"], Labels(NumberAxis.Linear().Culture(Inv).Fit(-3, 7)));
        var positive = NumberAxis.Linear().Culture(Inv).Fit(0.1, 0.95);
        Assert.Equal(0, positive.Min);
        Assert.Equal(["0", "0.2", "0.4", "0.6", "0.8", "1.0"], Labels(positive));
    }

    [Fact]
    public void Linear_OneValue_GetsARangeAroundIt_AndIncludeZeroStretchesItDown()
    {
        var one = NumberAxis.Linear().Culture(Inv).Fit(5, 5);
        Assert.True(one.Min < 5 && one.Max > 5);
        var bars = NumberAxis.Linear().Culture(Inv).Fit(5, 5, includeZero: true);
        Assert.Equal(0, bars.Min);
        Assert.True(bars.Max >= 5.5);
    }

    [Fact]
    public void NoData_GivesADefaultRange()
    {
        var s = NumberAxis.Linear().Culture(Inv).Fit(double.NaN, double.NaN);
        Assert.Equal(0, s.Min);
        Assert.Equal(1, s.Max);
        Assert.NotEmpty(s.Ticks);
    }

    [Fact]
    public void Range_FixesBothEnds_AndTheUnitFollowsTheFixedRange()
    {
        var s = NumberAxis.Duration().Range(0, 2000).Culture(Inv).Fit(0, 1240);
        Assert.Equal(0, s.Min);
        Assert.Equal(2000, s.Max);
        Assert.Equal(["0", "0.5 µs", "1.0 µs", "1.5 µs", "2.0 µs"], Labels(s));
    }

    [Fact]
    public void Ratio_Narrow_TicksLinearly_EvenAroundOne()
    {
        var s = NumberAxis.Ratio().Culture(Inv).Fit(0.8, 1.3);
        Assert.True(s.IsLog);
        Assert.Equal(["0.7×", "0.8×", "0.9×", "1.0×", "1.1×", "1.2×", "1.3×"], Labels(s));
        Assert.Contains(s.Ticks, t => t.Value == 1);
    }

    [Fact]
    public void Ratio_Wide_TicksAtPowersOfTwo_AndTwiceAsFastIsAsLongAsTwiceAsSlow()
    {
        var s = NumberAxis.Ratio().Culture(Inv).Fit(0.2, 3);
        Assert.Equal(["0.125×", "0.25×", "0.5×", "1×", "2×", "4×", "8×"], Labels(s));
        double one = s.Fraction(1);
        Assert.Equal(one - s.Fraction(0.5), s.Fraction(2) - one, 9);
        Assert.Equal(0.5, one, 9);
    }

    [Fact]
    public void Log_TicksAtDecades_AndAt2And5WhenTheRangeIsThreeDecadesOrFewer()
    {
        Assert.Equal(["10", "100", "1,000", "10,000", "100,000"],
            Labels(NumberAxis.Log().Culture(Inv).Fit(10, 50_000)));
        Assert.Equal(["1", "2", "5", "10", "20", "50", "100", "200", "500", "1,000"],
            Labels(NumberAxis.Log().Culture(Inv).Fit(1, 500)));
    }

    [Fact]
    public void ALogarithmicDuration_LabelsEachDecadeInItsOwnUnit_AndUnderADecadeInOne()
    {
        var d = NumberAxis.Duration().Culture(Inv).Title("Median").Logarithmic();
        Assert.True(d.IsLog);
        Assert.Equal("Median", d.TitleText);
        Assert.Equal(["100 ns", "1 µs", "10 µs", "100 µs", "1 ms", "10 ms", "100 ms"], Labels(d.Fit(200, 36e6)));
        // Under a decade the ticks are linear steps, in the one unit the range calls for.
        Assert.Equal(["1.0 µs", "1.2 µs", "1.4 µs", "1.6 µs", "1.8 µs", "2.0 µs"], Labels(d.Fit(1_000, 2_000)));
        var ratio = NumberAxis.Ratio();
        Assert.Same(ratio, ratio.Logarithmic());
    }

    [Fact]
    public void LogFraction_PutsTheGeometricMeanInTheMiddle_AndPositionRunsEitherWay()
    {
        var s = NumberAxis.Log().Fit(10, 1000);
        Assert.Equal(0, s.Fraction(s.Min), 9);
        Assert.Equal(1, s.Fraction(s.Max), 9);
        Assert.Equal(0.5, s.Fraction(100), 9);
        Assert.Equal(100f, s.Position(10, 100, 0), 3);
        Assert.Equal(0f, s.Position(1000, 100, 0), 3);
        Assert.Equal(100, s.ValueAt(0.5), 6);
    }

    [Fact]
    public void FormatValue_UsesTheValuesOwnUnit_ToThreeSignificantDigits_AndTheErrorInIt()
    {
        var d = NumberAxis.Duration().Culture(Inv);
        Assert.Equal("1.24 µs", d.FormatValue(1240));
        Assert.Equal("850 ns", d.FormatValue(850));
        Assert.Equal("1.50 ms", d.FormatValue(1.5e6));
        Assert.Equal("1.24 µs ± 0.03 µs", d.FormatValue(1240, 30));
        Assert.Equal("2.00 KB", NumberAxis.Bytes().Culture(Inv).FormatValue(2048));
        Assert.Equal("1.08×", NumberAxis.Ratio().Culture(Inv).FormatValue(1.0834));
        Assert.Equal("12,346", NumberAxis.Linear().Culture(Inv).FormatValue(12345.6));
    }

    [Fact]
    public void Labels_FollowTheCulture()
    {
        var sv = CultureInfo.GetCultureInfo("sv-SE");
        Assert.Equal("1,24 µs", NumberAxis.Duration().Culture(sv).FormatValue(1240));
        Assert.Equal("0,25 µs", NumberAxis.Duration().Culture(sv).Fit(0, 1240, includeZero: true).Ticks[1].Label);
    }

    [Fact]
    public void CustomFormat_LabelsEveryTick()
    {
        var s = NumberAxis.Linear(v => $"<{v}>").Fit(0, 4);
        Assert.All(s.Ticks, t => Assert.Equal($"<{t.Value}>", t.Label));
    }

    // ── Time ──

    private static TimeAxis Utc => TimeAxis.Auto().InZone(TimeZoneInfo.Utc).Culture(Inv);

    private static double At(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) =>
        TimeAxis.ToValue(new DateTime(y, mo, d, h, mi, s, DateTimeKind.Utc));

    [Fact]
    public void Time_TenMinutes_TicksEveryTwoMinutes()
    {
        var s = Utc.Fit(At(2026, 12, 19, 10, 3, 20), At(2026, 12, 19, 10, 13, 10));
        Assert.Equal(["10:04", "10:06", "10:08", "10:10", "10:12"], Labels(s));
        // A time axis is the data's own range, not padded to whole steps.
        Assert.Equal(At(2026, 12, 19, 10, 3, 20), s.Min);
        Assert.Equal(At(2026, 12, 19, 10, 13, 10), s.Max);
    }

    [Fact]
    public void Time_ThreeWeeks_TicksOnMondays()
    {
        var s = Utc.Fit(At(2026, 12, 1), At(2026, 12, 20));
        Assert.Equal(["Dec 7", "Dec 14"], Labels(s));
        Assert.Equal(["Nov 2", "Nov 16", "Nov 30"], Labels(Utc.Fit(At(2026, 11, 2), At(2026, 12, 5), maxTicks: 4)));
    }

    [Fact]
    public void Time_TenMonths_TicksEveryOtherMonth_AndSaysTheYearOnTheFirstAndAtJanuary()
    {
        Assert.Equal(["2026 Mar", "May", "Jul", "Sep", "Nov"], Labels(Utc.Fit(At(2026, 1, 15), At(2026, 11, 1))));
        Assert.Equal(["2026 Sep", "Nov", "2027 Jan", "Mar"], Labels(Utc.Fit(At(2026, 8, 20), At(2027, 4, 1))));
    }

    [Fact]
    public void Time_EightYears_TicksEveryOtherYear()
    {
        var s = Utc.Fit(At(2018, 3, 1), At(2026, 1, 1));
        Assert.Equal(["2020", "2022", "2024", "2026"], Labels(s));
    }

    [Fact]
    public void Time_SecondsApart_TicksInSeconds()
    {
        var s = Utc.Fit(At(2026, 12, 19, 10, 0, 1), At(2026, 12, 19, 10, 0, 9));
        Assert.Equal(["10:00:02", "10:00:04", "10:00:06", "10:00:08"], Labels(s));
    }

    [Fact]
    public void Time_ValuesRoundTrip_AndAnUnspecifiedTimeIsLocal()
    {
        var utc = new DateTime(2026, 12, 19, 21, 33, 25, DateTimeKind.Utc);
        Assert.Equal(utc, TimeAxis.FromValue(TimeAxis.ToValue(utc)));
        var local = new DateTime(2026, 12, 19, 21, 33, 25, DateTimeKind.Unspecified);
        Assert.Equal(DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime(), TimeAxis.FromValue(TimeAxis.ToValue(local)));
        Assert.Equal(utc, TimeAxis.FromValue(TimeAxis.ToValue(new DateTimeOffset(utc))));
    }
}
