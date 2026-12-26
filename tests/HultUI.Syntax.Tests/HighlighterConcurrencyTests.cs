using HultUI.Core.Rendering;
using HultUI.Syntax;
using Xunit;

namespace HultUI.Syntax.Tests;

/// <summary>
/// Tokenizing is meant to run in the background so the UI can keep drawing. It did not: the
/// tokenize held one global lock for its whole duration, and <see cref="SyntaxHighlighter.CanHighlight"/>
/// — which a file list asks once per visible row per frame — took the same lock. So a
/// "background" parse of a large file stalled the very frame that was meant to show the text
/// already read from disk, for as long as the parse ran (~90ms for 500 lines of C#).
/// </summary>
public class HighlighterConcurrencyTests
{
    private static string CSharp(int lines) =>
        string.Join("\n", Enumerable.Range(0, lines)
            .Select(i => $"    var result{i} = Compute(arg{i}, \"payload {i}\", flag: true);"));

    [Fact]
    public void AskingWhetherAFileCanBeHighlightedDoesNotWaitForARunningTokenize()
    {
        // Warm both the registry and the per-extension answer, so what is asked below is a
        // cache hit — the case the UI actually makes, every row of every frame.
        Assert.True(SyntaxHighlighter.CanHighlight("warm.cs"));

        // The parse stops at its fifth line until the questions are answered: no clock says
        // whether they waited for it. Asked behind it, they would wait until it gives up.
        using var inside = new ManualResetEventSlim();
        using var answered = new ManualResetEventSlim();
        bool answeredMeanwhile = false;
        var tokenize = Task.Run(() => SyntaxHighlighter.TokenizeLines("big.cs", CSharp(10), int.MaxValue,
            CancellationToken.None, SteppingClock.Standing, TokenizeDiffResumeTests.CancelsAfter.Around(0, null, line =>
            {
                if (line != 5) return;
                inside.Set();
                answeredMeanwhile = answered.Wait(TimeSpan.FromSeconds(10));
            })));
        Assert.True(inside.Wait(TimeSpan.FromSeconds(30)), "the parse never ran");

        // The UI thread's question, many times over, while that parse is running.
        for (int i = 0; i < 200; i++)
            Assert.True(SyntaxHighlighter.CanHighlight($"file{i % 7}.cs"));
        answered.Set();

#pragma warning disable xUnit1031 // the point of the test is to observe the parse while it runs
        Assert.True(tokenize.Wait(TimeSpan.FromSeconds(30)));
#pragma warning restore xUnit1031
        Assert.True(answeredMeanwhile, "CanHighlight is queueing behind a running tokenize again");
    }

    /// <summary>A tokenize nobody wants any more stops within a line of being told, and gives
    /// the gate to the next: Meridian stops a large response's tokenize when a newer response
    /// arrives or its tab closes, and the newer one must not wait for the stale one to finish.</summary>
    [Fact]
    public void ACancelledTokenizeStopsAndTheNextOneRuns()
    {
        // Cancelled during its fifth line. Counted in lines, not timed: how long a tokenize runs on
        // after a cancel is mostly the machine's doing.
        using var stop = new CancellationTokenSource();
        int lines = 0;
        Assert.ThrowsAny<OperationCanceledException>(() =>
            SyntaxHighlighter.TokenizeLines("big.cs", CSharp(100), int.MaxValue, stop.Token, SteppingClock.Standing,
                TokenizeDiffResumeTests.CancelsAfter.Around(5, stop, line => lines = line)));
        Assert.Equal(5, lines);

        // The gate is free: another thread's tokenize runs.
        IReadOnlyList<TextSpan>[]? next = null;
        var after = new Thread(() => next = SyntaxHighlighter.TokenizeLines("after.cs", CSharp(10), int.MaxValue, CancellationToken.None))
        {
            IsBackground = true,
        };
        after.Start();
        Assert.True(after.Join(TimeSpan.FromSeconds(30)), "the cancelled tokenize still holds the gate");
        Assert.NotNull(next);

        // And one cancelled before it starts never takes it.
        Assert.ThrowsAny<OperationCanceledException>(() =>
            SyntaxHighlighter.TokenizeLines("never.cs", CSharp(100), int.MaxValue, new CancellationToken(canceled: true)));
    }

    /// <summary>The line cap is the caller's; the two-argument overload keeps the default.</summary>
    [Fact]
    public void TheLineCapIsTheCallers()
    {
        var text = CSharp(30);
        Assert.Null(SyntaxHighlighter.TokenizeLines("a.cs", text, 29, CancellationToken.None));
        Assert.Equal(30, SyntaxHighlighter.TokenizeLines("a.cs", text, 30, CancellationToken.None)!.Length);

        var overDefault = string.Join("\n", Enumerable.Repeat("1,", SyntaxHighlighter.DefaultMaxLines + 1));
        Assert.Null(SyntaxHighlighter.TokenizeLines("a.json", overDefault));
        Assert.Equal(SyntaxHighlighter.DefaultMaxLines + 1,
            SyntaxHighlighter.TokenizeLines("a.json", overDefault, SyntaxHighlighter.DefaultMaxLines + 1, CancellationToken.None)!.Length);
    }

    /// <summary>On a clock that stands still, so that what differs is the gate's doing and not
    /// a budget running out on a busy machine.</summary>
    [Fact]
    public void ConcurrentTokenizesStillProduceTheSameSpans()
    {
        var text = CSharp(200);
        int Spans(string path) => SyntaxHighlighter.TokenizeLines(path, text, int.MaxValue, CancellationToken.None,
            SteppingClock.Standing)!.Sum(line => line.Count);
        int expected = Spans("a.cs");

        var counts = new int[8];
        Parallel.For(0, counts.Length, i => counts[i] = Spans($"a{i}.cs"));

        Assert.All(counts, c => Assert.Equal(expected, c));
    }
}
