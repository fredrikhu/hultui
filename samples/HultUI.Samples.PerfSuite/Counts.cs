using HultUI.Core.Elements;

namespace PerfSuite;

/// <summary>
/// What <see cref="Runner.CountedSteps"/> steps of a scenario do, in counts rather than time: bytes
/// allocated on the UI thread, strings handed to the text shaper, component builds, elements made,
/// frames drawn (0 for a step that runs the application's loop itself), and the scenario's own
/// <see cref="Op.Figure"/>, averaged over the steps.
/// </summary>
sealed record Counts(long Bytes, long Shaped, long Builds, long Elements, long Frames, double? Figure, string? FigureUnit);

static partial class Runner
{
    /// <summary>The steps <see cref="Count"/> counts, after as many as <see cref="WarmSteps"/>.</summary>
    public const int CountedSteps = 4;

    private const int WarmSteps = 2;
    private const int MostRounds = 5;

    /// <summary>
    /// Counts one scenario's work, for the performance gate (tests/HultUI.Samples.PerfSuite.Tests).
    /// A count is the same on a busy machine and an idle one, where a time is not.
    ///
    /// <para>Text is drawn in the bundled fonts (<c>HeadlessOptions.PinnedText</c>), so the counts do
    /// not depend on what is installed, and frames are painted but not rasterized (<c>RecordOnly</c>),
    /// which only takes time. The bytes are exact only without tiered compilation, which
    /// the caller's process turns off: which allocations the JIT puts on the stack otherwise depends
    /// on how far it has got.</para>
    ///
    /// <para>Each round is a fresh session doing the same steps, and a step's bytes are the least of
    /// the rounds, so what is allocated once in a while does not count (tests/Shared/Allocations.cs).
    /// The rounds end when the bytes are no more than <paramref name="enough"/>, which takes one
    /// usually, or, without it, when a round finds no fewer.</para>
    /// </summary>
    /// <param name="failures">What the scenario's checks found wrong: it did not do what it says.</param>
    public static Counts Count(Scenario s, long? enough, out IReadOnlyList<string> failures)
    {
        Failures.Clear();
        ElementId.SkipTo(1_000_000_000_000);   // no process makes enough elements to reach another digit
        long[] least = [];
        Samples x;
        for (int round = 1; ; round++)
        {
            x = new Samples();
            RunScenario(s, WarmSteps, CountedSteps, x, counting: true);
            long before = round == 1 ? long.MaxValue : least.Sum();
            least = round == 1 ? [.. x.Allocated] : [.. least.Zip(x.Allocated, Math.Min)];
            if (round == MostRounds || (enough is { } goal ? least.Sum() <= goal : least.Sum() == before)) break;
        }

        failures = [.. Failures.Distinct()];
        return new Counts(least.Sum(), x.ShaperCalls, x.Builds, x.ElementsMade, x.Frames,
            x.Figures.Count == 0 ? null : Math.Round(x.Figures.Average(), 4), x.FigureUnit);
    }
}
