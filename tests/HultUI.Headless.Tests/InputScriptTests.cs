using System.Globalization;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// The input script (<c>HULTUI_INPUT_SCRIPT</c>, <c>Application.StartInputScript</c>) and the
/// per-frame log (<c>HULTUI_FRAME_TIMES</c>): input sent through the window's own path on the loop's
/// clock, for measuring a real window that does not have the focus, and a row for each frame, input
/// and step of what it cost. docs/ENVIRONMENT.md has both.
/// </summary>
public class InputScriptTests
{
    private static double Ms(HeadlessSession session) =>
        session.Time.GetTimestamp() * 1000.0 / session.Time.TimestampFrequency;

    // ──── The parser ────

    [Fact]
    public void Parse_ReadsEveryStep()
    {
        var script = InputScript.Parse(
            "key:Ctrl+F*3/80@1000, wheel:700:400:-3*30/16,sweep:700:150:850*60/16,move:5:6,click:10.5:20," +
            @"type:hi/80,dump:C:\tmp\a@b.txt@2000,close,History@4000,row:5,lose-graphics@5000");
        var s = script.Steps;
        Assert.Equal(11, s.Count);
        Assert.Equal((InputScript.Kind.LoseGraphics, 5000L), (s[10].Kind, s[10].AtMs!.Value));

        Assert.Equal(InputScript.Kind.Key, s[0].Kind);
        Assert.Equal(KeyCode.F, s[0].Chord!.Value.Key);
        Assert.Equal(KeyModifiers.Ctrl, s[0].Chord!.Value.Modifiers);
        Assert.Equal((3, 80, 1000L), (s[0].Count, s[0].GapMs, s[0].AtMs!.Value));
        Assert.Equal("key:Ctrl+F*3/80", s[0].Text);

        Assert.Equal(InputScript.Kind.Wheel, s[1].Kind);
        Assert.Equal([700f, 400f, -3f], s[1].Numbers);
        Assert.Equal((30, 16), (s[1].Count, s[1].GapMs));
        Assert.Null(s[1].AtMs);

        Assert.Equal(InputScript.Kind.Sweep, s[2].Kind);
        Assert.Equal([700f, 150f, 850f], s[2].Numbers);
        Assert.Equal(60, s[2].Count);

        Assert.Equal((InputScript.Kind.Move, 1), (s[3].Kind, s[3].Count));
        Assert.Equal([5f, 6f], s[3].Numbers);
        Assert.Equal(InputScript.Kind.Click, s[4].Kind);
        Assert.Equal([10.5f, 20f], s[4].Numbers);

        Assert.Equal(InputScript.Kind.Type, s[5].Kind);
        Assert.Equal(["h", "i"], s[5].Characters);
        Assert.Equal((2, 80), (s[5].Count, s[5].GapMs));

        // A path keeps its colons and an @ that no digits follow.
        Assert.Equal(InputScript.Kind.Dump, s[6].Kind);
        Assert.Equal(@"C:\tmp\a@b.txt", s[6].Arg);
        Assert.Equal(2000L, s[6].AtMs);

        Assert.Equal(InputScript.Kind.Close, s[7].Kind);
        // The application's own steps, as written.
        Assert.Equal((InputScript.Kind.App, "History", 4000L), (s[8].Kind, s[8].Text, s[8].AtMs!.Value));
        Assert.Equal((InputScript.Kind.App, "row:5"), (s[9].Kind, s[9].Text));
    }

    [Fact]
    public void Parse_Type_KeepsASlashNoDigitsFollow_AndWholeSurrogatePairs()
    {
        var plain = InputScript.Parse("type:a/b").Steps[0];
        Assert.Equal("a/b", plain.Arg);
        Assert.Equal((3, 0), (plain.Count, plain.GapMs));

        var emoji = InputScript.Parse("type:😀x/5").Steps[0];
        Assert.Equal(["😀", "x"], emoji.Characters);
        Assert.Equal((2, 5), (emoji.Count, emoji.GapMs));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" , ")]
    [InlineData("key:Nope")]
    [InlineData("key:Down*0")]
    [InlineData("wheel:1:2")]
    [InlineData("sweep:1:2:x")]
    [InlineData("click:1:NaN")]
    [InlineData("move:1:2*3")]
    [InlineData("type:")]
    [InlineData("dump:")]
    [InlineData("key:Down/99999999999")]
    public void Parse_RefusesWhatItCannotRead(string script)
    {
        var ex = Assert.Throws<FormatException>(() => InputScript.Parse(script));
        if (script.Trim(' ', ',').Length > 0) Assert.Contains(script, ex.Message);
    }

    // ──── Running ────

    [Fact]
    public void KeySteps_ArriveSpaced_OnTheLoopsClock_AndWakeAnIdleLoop()
    {
        using var session = HeadlessSession.Create(300, 200);
        var downs = new List<(KeyCode Key, KeyModifiers Modifiers, double At)>();
        session.Window.SetRoot(Flex.Column().OnKeyDown(e => downs.Add((e.Key, e.Modifiers, Ms(session)))));
        session.PumpFrame();

        session.Application.StartInputScript("key:Down*3/100@50,key:Ctrl+F");
        // The real loop, which parks when nothing is drawn: only the script's deadline wakes it.
        session.RunLoop(() => downs.Count == 4, limit: TimeSpan.FromSeconds(5));

        Assert.Equal([KeyCode.Down, KeyCode.Down, KeyCode.Down, KeyCode.F], downs.Select(d => d.Key));
        Assert.Equal(KeyModifiers.Ctrl, downs[3].Modifiers);
        // At 50 ms since the application was made (time 0 here), then 100 ms apart, and the next
        // step a gap after the last repetition.
        // A wait is whole milliseconds, rounded up, so each may land up to one late.
        Assert.InRange(downs[0].At, 49.999, 51);
        for (int i = 1; i < 4; i++)
            Assert.InRange(downs[i].At - downs[i - 1].At, 99.999, 101);
    }

    [Fact]
    public void RepetitionsWithNoGap_GoInOnePass()
    {
        using var session = HeadlessSession.Create(300, 200);
        int downs = 0;
        session.Window.SetRoot(Flex.Column().OnKeyDown(_ => downs++));
        session.PumpFrame();

        session.Application.StartInputScript("key:Down*5");
        session.PumpFrame();

        Assert.Equal(5, downs);
    }

    [Fact]
    public void WheelClickAndType_GoThroughTheWindowsInputPath()
    {
        using var session = HeadlessSession.Create(300, 200);
        var rows = Enumerable.Range(0, 50).Select(i => (Element)Text.New($"row {i}").Height(Dimension.Px(30))).ToArray();
        var scroll = ScrollView.New().Height(Dimension.Px(120)).Children(Flex.Column().Children(rows));
        var input = TextInput.New("").Width(Dimension.Px(200));
        session.Window.SetRoot(Flex.Column().Children(input, scroll));
        session.PumpFrame();
        var inputBox = input.WindowBorderBox;
        var scrollBox = scroll.WindowBorderBox;

        string at(Rect r) => string.Create(CultureInfo.InvariantCulture, $"{r.X + r.Width / 2}:{r.Y + r.Height / 2}");
        session.Application.StartInputScript(
            $"wheel:{at(scrollBox)}:-3*2/20,click:{at(inputBox)},type:héllo/10");
        session.PumpFrames(30);

        Assert.True(scroll.ScrollOffsetY > 0, $"scrolled to {scroll.ScrollOffsetY}");
        Assert.Equal("héllo", input.Text);
    }

    [Fact]
    public void Sweep_MovesThePointerAlongTheLine()
    {
        using var session = HeadlessSession.Create(300, 200);
        var ys = new List<float>();
        var root = Flex.Column().FlexGrow(1);
        root.On<PointerMoveEvent>(e => ys.Add(e.Position.Y));
        session.Window.SetRoot(root);
        session.PumpFrame();

        session.Application.StartInputScript("sweep:10:0:100*5");
        session.PumpFrame();

        Assert.Equal([0f, 25f, 50f, 75f, 100f], ys);
    }

    [Fact]
    public void TheApplicationsOwnSteps_GoToInputScriptSteps_AndCloseClosesTheWindow()
    {
        using var session = HeadlessSession.Create(300, 200);
        session.Window.SetRoot(Box.New());
        session.PumpFrame();
        var window = session.Window.Window;
        var got = new List<string>();
        session.Application.InputScriptSteps = got.Add;

        session.Application.StartInputScript("History@0,row:5@100,close@200");
        session.PumpFrames(3);
        Assert.Equal(["History"], got);
        session.PumpFrames(20);

        Assert.Equal(["History", "row:5"], got);
        Assert.False(window.IsOpen);
    }

    [Fact]
    public void AnApplicationStep_WithNothingToTakeIt_StopsTheRunWhenTheScriptBegins()
    {
        using var session = HeadlessSession.Create(300, 200);
        session.Window.SetRoot(Box.New());
        session.PumpFrame();

        session.Application.StartInputScript("key:Down,History@5000");

        var ex = Assert.Throws<InvalidOperationException>(() => session.PumpFrame());
        Assert.Contains("History", ex.Message);
    }

    [Fact]
    public void ASecondScript_IsRefused_WhileOneRuns()
    {
        using var session = HeadlessSession.Create(300, 200);
        session.Window.SetRoot(Box.New());
        session.Application.StartInputScript("key:Down@1000");

        Assert.Throws<InvalidOperationException>(() => session.Application.StartInputScript("key:Up"));
    }

    [Fact]
    public void Dump_WritesTheKeyedAndLargeBoxes_WithTheirBounds()
    {
        using var session = HeadlessSession.Create(300, 200);
        var target = Box.New().Width(Dimension.Px(20)).Height(Dimension.Px(10)).Margin(new Thickness(5));
        target.Key = "target";
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(target));
        session.PumpFrame();
        var path = Path.Combine(Path.GetTempPath(), $"hultui-dump-{Guid.NewGuid():N}", "boxes.txt");

        try
        {
            session.Application.StartInputScript($"dump:{path}");
            session.PumpFrame();

            var lines = File.ReadAllLines(path);
            Assert.StartsWith("BoxElement key= name= [0,0 300x200]", lines[0]);
            Assert.Contains(lines, l => l.Contains("key=target") && l.Contains("[5,5 20x10]"));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    // ──── The per-frame log ────

    [Fact]
    public void FrameTimes_WritesAFrameRow_AnInputRow_AndAStepRow_EachWithTheStepRunning()
    {
        using var session = HeadlessSession.Create(300, 200);
        Assert.Null(session.Application.FrameTimes);   // off unless asked for
        int keys = 0;
        var label = Text.New("0");
        session.Window.SetRoot(Flex.Column().Children(label).OnKeyDown(_ => label.Content = (++keys).ToString()));
        session.PumpFrame();
        var log = new StringWriter();
        session.Application.StartFrameTimes(log);
        session.Application.InputScriptSteps = _ => label.Content = "app";
        int frames = 0;
        session.Window.Window.FrameRendered += () => frames++;

        session.Application.StartInputScript("say \"hi\"@0,key:Down@50");
        session.PumpFrames(10);
        var second = session.CreateWindow("second", 100, 100);
        second.Window.FrameRendered += () => frames++;
        second.Window.SetRoot(Box.New());
        session.PumpFrame();

        var rows = log.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Fields).ToList();
        Assert.Equal(FrameTimes.Header, string.Join(',', rows[0]));
        Assert.All(rows, r => Assert.Equal(14, r.Count));
        var data = rows.Skip(1).ToList();

        // A step's own work: the application's step, its quotes doubled in the file.
        var step = Assert.Single(data, r => r[0] == "S");
        Assert.Equal("say \"hi\"", step[3]);
        Assert.Contains("\"say \"\"hi\"\"\"", log.ToString());

        // The key, down and up, each with its handling time, tagged with its step.
        var inputs = data.Where(r => r[0] == "I").ToList();
        Assert.Equal(["key-down", "key-up"], inputs.Select(r => r[4]));
        Assert.All(inputs, r => Assert.Equal("key:Down", r[3]));
        Assert.All(inputs, r => Assert.True(double.Parse(r[1], CultureInfo.InvariantCulture) >= 50));

        // A row per frame drawn, every pass column a number, the window by its number.
        var frameRows = data.Where(r => r[0] == "F").ToList();
        Assert.Equal(frames, frameRows.Count);
        Assert.All(frameRows, r =>
        {
            for (int c = 5; c < 14; c++)
                Assert.True(double.TryParse(r[c], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0,
                    $"column {c} of {string.Join(',', r)}");
        });
        Assert.Equal("2", frameRows[^1][2]);
        Assert.All(frameRows.SkipLast(1), r => Assert.Equal("1", r[2]));
    }

    /// <summary>A CSV line's fields, quoted ones unquoted.</summary>
    private static List<string> Fields(string line)
    {
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(field.ToString()); field.Clear(); }
            else if (c != '\r') field.Append(c);
        }
        fields.Add(field.ToString());
        return fields;
    }
}
