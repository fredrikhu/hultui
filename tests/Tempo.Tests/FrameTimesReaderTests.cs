using System.Globalization;
using System.Text;
using Tempo.Core;
using Tempo.Core.Reading;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// HultUI's <c>HULTUI_FRAME_TIMES</c> CSV (docs/ENVIRONMENT.md): a real one, Tempo itself driven
/// by an input script (Data/Profiles/README.md), and hand-made ones for the edges.
/// </summary>
public sealed class FrameTimesReaderTests : IDisposable
{
    private readonly Scratch _scratch = new();

    public void Dispose() => _scratch.Dispose();

    private static string Real => BenchmarkDotNetReaderTests.Data("FrameTimes", "tempo-frames.csv");

    [Fact]
    public void ARealFile_ReadsEveryRow_WithItsStep()
    {
        var log = FrameTimesReader.ReadFile(Real);
        Assert.Equal(23, log.Rows.Count);
        Assert.Equal(2, log.Frames.Count);
        Assert.Equal([1], log.Windows);

        var first = log.Rows[0];
        Assert.Equal((FrameRowKind.Input, 16.7, 1, "key:Down*3/120", "key-down"), (first.Kind, first.At, first.Window, first.Step, first.Event));
        Assert.Null(first.Passes);
        Assert.True(first.Bytes > 0);

        var frame = log.Frames[0];
        Assert.Equal("", frame.Event);
        var passes = frame.Passes!.Value;
        Assert.True(passes.Layout > 0 && passes.Render > 0);
        Assert.Equal(["style", "layout", "render", "flush", "present", "overlay", "other"], passes.Named().Select(p => p.Name));
        Assert.True(passes.Named().Sum(p => p.Ms) <= frame.Total + 0.01, "the passes are parts of the frame");

        // The step with quotes in it, written quoted, reads back as the script had it.
        Assert.Equal(8, log.Rows.Count(r => r.Step == "type:say \"hi\"/20" && r.Event == "text"));
        var step = Assert.Single(log.Rows, r => r.Kind == FrameRowKind.Step);
        Assert.Equal("dump:boxes.txt", step.Step);

        Assert.Equal(["key:Down*3/120", "wheel:400:300:-2*2/100", "dump:boxes.txt", "type:say \"hi\"/20", "key:Ctrl+Tab/50"],
            log.Steps.Select(s => s.Step));
        var down = log.Steps[0];
        Assert.Equal((16.7, 283.3, 2, 6), (down.Start, down.End, down.Frames, down.Inputs));
        Assert.Equal(log.Frames.Max(f => f.Total), down.SlowestFrame);
        Assert.Equal(log.Rows[^1].At - log.Rows[0].At, log.Duration);
    }

    private FrameTimeLog Made(string csv, string name = "frames.csv")
    {
        string path = Path.Combine(_scratch.Folder(), name);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(csv));
        return FrameTimesReader.ReadFile(path);
    }

    private const string Header = "kind,ms,window,step,event,total,style,layout,render,flush,present,overlay,other,bytes";

    [Fact]
    public void Percentiles_AreNearestRank_AndFramesOverABudget_Count()
    {
        var sb = new StringBuilder(Header).Append('\n');
        for (int i = 1; i <= 100; i++) sb.Append(CultureInfo.InvariantCulture, $"F,{i * 16.7:0.0},1,,,{i:0.000},0,0,{i:0.000},0,0,0,0,0\n");
        var log = Made(sb.ToString());
        Assert.Equal(100, log.Frames.Count);
        Assert.Equal(50, log.FramePercentile(50));
        Assert.Equal(99, log.FramePercentile(99));
        Assert.Equal(100, log.FramePercentile(100));
        Assert.Equal(1, log.FramePercentile(0));
        Assert.Equal(83, log.FramesOver(17));
        Assert.Empty(log.Steps);
        Assert.Null(Made(Header + "\n").FramePercentile(50));
    }

    [Fact]
    public void QuotesCommasAndLineBreaks_InAStep_ReadBack_AndColumnsGoByName()
    {
        // A BOM, CRLF line ends, a column added after bytes, a step with a comma, a quote and a
        // line break, a step that comes back later, two windows.
        var log = Made("\uFEFF" + Header + ",later\r\n"
            + "F,10.0,1,\"a, \"\"b\"\"\",,4.000,1,1,1,0,0,0,1,100,x\r\n"
            + "I,11.0,2,\"a, \"\"b\"\"\",wheel,0.500,,,,,,,,8,\r\n"
            + "S,12.0,1,\"two\nlines\",,2.000,,,,,,,,0,\r\n"
            + "F,13.0,1,\"a, \"\"b\"\"\",,6.000,1,1,1,0,0,0,3,0,\r\n"
            + "\r\n");
        Assert.Equal(4, log.Rows.Count);
        Assert.Equal("a, \"b\"", log.Rows[0].Step);
        Assert.Equal("two\nlines", log.Rows[2].Step);
        Assert.Equal([1, 2], log.Windows);
        Assert.Equal(100, log.Rows[0].Bytes);
        Assert.Equal(["a, \"b\"", "two\nlines", "a, \"b\""], log.Steps.Select(s => s.Step));
        Assert.Equal((1, 1, 4.0), (log.Steps[0].Frames, log.Steps[0].Inputs, log.Steps[0].SlowestFrame));
    }

    [Theory]
    [InlineData("kind,ms\nF,1\n", "frames.csv is not a frame-times file: its first line is not \"kind,ms,window,step,event,total,…\".")]
    [InlineData(Header + "\nX,1.0,1,,,1,,,,,,,,0\n", "frames.csv line 2 has kind \"X\"; frame-times rows are F, I or S.")]
    [InlineData(Header + "\nF,soon,1,,,1,,,,,,,,0\n", "frames.csv line 2 has no time (\"soon\").")]
    public void AFileThatIsNotFrameTimes_SaysWhy(string csv, string message) =>
        Assert.Equal(message, Assert.Throws<RunReadException>(() => Made(csv)).Message);

    [Fact]
    public void OpenedThroughRunReader_FrameTimesAndProfilesComeBackBesideTheRuns()
    {
        string dir = _scratch.Folder();
        File.Copy(Real, Path.Combine(dir, "tempo-frames.csv"));
        File.WriteAllText(Path.Combine(dir, "results.csv"), "Method,Mean\nHot,1 ns\n");   // not frame times: left alone
        File.Copy(ProfileReaderTests.Data("Profiles", "fixture.speedscope.json"), Path.Combine(dir, "fixture.speedscope.json"));
        File.Copy(ProfileReaderTests.Data("Profiles", "fixture.nettrace"), Path.Combine(dir, "fixture.nettrace"));   // traces open one by one
        File.Copy(PerfSuiteReaderTests.Capture("2026-12-18-f6fce114-a11y-reader-fixes-before"), Path.Combine(dir, "capture.json"));

        var result = RunReader.Read(dir);
        Assert.Single(result.Runs);
        Assert.Equal(Path.Combine(dir, "tempo-frames.csv"), Assert.Single(result.FrameTimes).Source);
        Assert.Equal(Path.Combine(dir, "fixture.speedscope.json"), Assert.Single(result.Profiles).Source);
        Assert.Empty(result.Problems);

        // A CSV opened by itself is read whatever it is, so one that is not frame times says so.
        var notFrames = RunReader.Read(Path.Combine(dir, "results.csv"));
        Assert.StartsWith("results.csv is neither a JSON object nor a frame-times file", Assert.Single(notFrames.Problems).Message);
    }
}
