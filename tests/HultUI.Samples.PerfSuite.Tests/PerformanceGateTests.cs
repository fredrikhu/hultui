using PerfSuite;
using Xunit;

namespace HultUI.Samples.PerfSuite.Tests;

/// <summary>
/// The performance gate: every scenario of the performance suite does the work <c>counts.json</c>
/// says it does. It compares counts, never times: bytes allocated on the UI thread, strings handed to
/// the text shaper, component builds, elements made, frames drawn, and what the scenario itself
/// counts (rows made, accessibility trees built, passes of the loop). A shared CI runner is too noisy to time anything,
/// and these come out the same on any machine, once each is told it has as many processors
/// (<c>counts.runsettings</c>).
///
/// <para>Doing less than recorded fails too: a gain nobody records can be lost again unseen. Either
/// way, when the change is meant, <c>HULTUI_UPDATE_COUNTS=1</c> writes the new counts, and the diff
/// of <c>counts.json</c> shows what a pull request does to each scenario.</para>
///
/// <para>The tests of one frame that allocates nothing (<c>FrameAllocationTests</c> and its like)
/// hold single paths to zero. This holds the whole breadth to what it costs today.</para>
/// </summary>
public class PerformanceGateTests(CountsFile file) : IClassFixture<CountsFile>
{
    /// <summary>The least bytes that count as a change, over the four steps: less than one 40-byte
    /// object a step, the smallest regression worth finding (a boxed enumerator).</summary>
    private const long SmallestBytes = 128;

    /// <summary>The share of a scenario's bytes that counts as a change: 0.5 %, room for a .NET
    /// update, as the scenarios repeat to the byte. All but one. Which of the 5,000-block document's
    /// texts the pipeline has seen before it looks up by their hashes (<c>TextPipeline.SeenBefore</c>),
    /// which .NET seeds anew in each process: 1 % apart over eight of them.</summary>
    private static double SmallestShare(string scenario) => scenario == "richtext/open 5,000 blocks" ? 0.03 : 0.005;

    /// <summary>Every scenario but those of Windows' UI Automation, so that one file serves every machine.</summary>
    internal static IEnumerable<Scenario> Gated => Scenarios.All().Where(s => !s.Name.EndsWith(", UIA", StringComparison.Ordinal));

    public static TheoryData<string> Names => [.. Gated.Select(s => s.Name)];

    [ReleaseTheory]
    [MemberData(nameof(Names))]
    public void AScenario_DoesTheWorkRecorded(string scenario)
    {
        var recorded = file.Recorded.GetValueOrDefault(scenario);
        long tolerance = recorded is null ? 0 : Math.Max(SmallestBytes, (long)(recorded.Bytes * SmallestShare(scenario)));
        var counted = Runner.Count(Gated.Single(s => s.Name == scenario),
            enough: file.Updating ? null : recorded?.Bytes + tolerance, out var failures);

        Assert.True(failures.Count == 0, string.Join('\n', failures));
        if (file.Updating)
        {
            // Within the tolerance it is the same: rewriting it would only make a diff.
            bool same = recorded is not null && Changes(recorded, counted, tolerance).Count == 0;
            file.Record(scenario, same ? recorded! : counted);
            return;
        }

        string how = $"Set {CountsFile.UpdateVariable}=1 and run this test again to record it (docs/CI.md, The performance gate).";
        Assert.True(recorded is not null, $"{scenario}: no counts in {CountsFile.Name}. {how}");
        var changes = Changes(recorded!, counted, tolerance);
        // The whole name again: xUnit cuts it to 50 characters in the test's.
        Assert.True(changes.Count == 0,
            $"{scenario}: {string.Join(", ", changes)} over {Runner.CountedSteps} steps.\n" +
            $"If that is meant, more or less: {how}\n" +
            $"Recorded on .NET {file.Runtime} with {CountsFile.Processors} processors, " +
            $"counted on .NET {Environment.Version} with {Environment.ProcessorCount}.");
    }

    /// <summary>Some of .NET's collections allocate for each processor, so counts from a run without
    /// <c>counts.runsettings</c> are the machine's own.</summary>
    [Fact]
    public void TheProcessors_AreThoseTheCountsAreRecordedWith()
    {
        Assert.True(Environment.ProcessorCount == CountsFile.Processors,
            $"The tests ran with {Environment.ProcessorCount} processors, not {CountsFile.Processors}. `dotnet test` on the project " +
            "sets them from counts.runsettings; another runner, or another --settings file, has to.");
    }

    [Fact]
    public void EveryScenarioRecorded_IsStillInTheSuite()
    {
        if (file.Updating) return;   // the file is written without them
        Assert.Empty(file.Recorded.Keys.Except(Gated.Select(s => s.Name)));
    }

    /// <summary>What moved, in words: "shaper calls 0 → 1,200".</summary>
    private static List<string> Changes(Counts from, Counts to, long tolerance)
    {
        var changes = new List<string>();
        if (Math.Abs(to.Bytes - from.Bytes) > tolerance)
            changes.Add($"bytes allocated {from.Bytes:N0} → {to.Bytes:N0}" + (from.Bytes == 0 ? "" : $" ({to.Bytes / (double)from.Bytes - 1:+0.0 %;-0.0 %})"));
        if (to.Shaped != from.Shaped) changes.Add($"shaper calls {from.Shaped:N0} → {to.Shaped:N0}");
        if (to.Builds != from.Builds) changes.Add($"component builds {from.Builds:N0} → {to.Builds:N0}");
        if (to.Elements != from.Elements) changes.Add($"elements made {from.Elements:N0} → {to.Elements:N0}");
        if (to.Frames != from.Frames) changes.Add($"frames drawn {from.Frames:N0} → {to.Frames:N0}");
        if (to.Figure != from.Figure) changes.Add($"{to.FigureUnit ?? from.FigureUnit} {from.Figure:0.####} → {to.Figure:0.####} on average");
        return changes;
    }
}

/// <summary>Skips in a Debug build, whose own checks allocate and whose code is not optimized.</summary>
public sealed class ReleaseTheoryAttribute : TheoryAttribute
{
    public ReleaseTheoryAttribute()
    {
#if DEBUG
        Skip = "Counts are those of a Release build: run with -c Release.";
#endif
    }
}
