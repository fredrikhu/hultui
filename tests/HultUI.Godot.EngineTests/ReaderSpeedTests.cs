using System.Diagnostics;
using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;

namespace HultUI.Godot.EngineTests;

using Button = HultUI.Core.Builders.Button;
using Text = HultUI.Core.Builders.Text;

/// <summary>What a screen reader costs a frame: the same page with nobody listening and with a client of UI Automation.
/// Prints and checks nothing, and runs only when asked for: <c>run.py --filter ReaderSpeed --window</c>.</summary>
public partial class ReaderSpeedTests : Stage
{
    [EngineTest(Alone = true, Window = true)]
    public async Task What_a_reader_costs()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var status = Text.New("Nothing done yet");
        var levels = VirtualListElement<string>.New().ItemHeight(20).Height(200)
            .RenderWith(t => Flex.Row().Children(Text.New(t))).Items(Enumerable.Range(0, 5000).Select(i => $"level {i}").ToList());
        var few = VirtualListElement<string>.New().ItemHeight(20).Height(200)
            .RenderWith(t => Flex.Row().Children(Text.New(t))).Items(Enumerable.Range(0, 180).Select(i => $"save {i}").ToList());
        var notes = TextArea.New(string.Join('\n', Enumerable.Range(0, 2000).Select(i => $"line {i} of the notes"))).Height(200);
        var many = Flex.Column();
        for (int i = 0; i < 1000; i++)
            many.AddChild(Flex.Row(gap: 4).FlexShrink(0).Children(Text.New($"row {i}"), Button.New($"use {i}")));
        var box = Box.New().Children(status, levels, few, notes, ScrollView.New().Height(200).Children(many));
        var ui = await Show(() => box, new Rect2(0, 0, 900, 900));
        await Still(ui);
        int step = 0;
        BoxElement? extra = null;
        var changes = new (string Name, Action Change)[]
        {
            ("one line of text", () => status.Content = $"Applied {step} times"),
            ("5,000 items scroll", () => levels.ScrollOffsetY = 1000 + Math.Abs(step % 600 - 300) * 3),
            ("180 items scroll", () => few.ScrollOffsetY = Math.Abs(step % 600 - 300) * 3),
            ("a key in 2,000 lines", () => { notes.Focus(); Push(new InputEventKey { Pressed = true, Unicode = 'x' }); }),
            ("a button comes or goes", () =>
            {
                if (extra is null) box.AddChild(extra = Button.New("extra"));
                else { box.RemoveChild(extra); extra = null; }
            }),
        };
        var alone = new List<double>();
        foreach (var (_, change) in changes) alone.Add(await Cost(change));

        using var reader = new Reader((nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle));
        var asked = reader.Tree();
        double longest = 0;
        int after = 0;
        for (long last = Stopwatch.GetTimestamp(); after < 60;)
        {
            await Frames(1);
            long now = Stopwatch.GetTimestamp();
            longest = Math.Max(longest, Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now;
            if (asked.IsCompleted) after++;
        }
        GD.Print($"TESTS the longest frame as a reader comes to {(await reader.Tree()).Count(c => c == '\n')} elements: {longest:0.0} ms");
        int at = 0;
        foreach (var (name, change) in changes)
            GD.Print($"TESTS {name}: {alone[at++]:0.00} ms a frame alone, {await Cost(change):0.00} with a reader");
        Engine.MaxFps = 120;

        async Task<double> Cost(Action change)
        {
            for (int i = 0; i < 60; i++) { step++; change(); await Frames(1); }
            List<double> idle = [], busy = [];
            for (int round = 0; round < 5; round++)
            {
                await Frames(30);
                await Time(idle, null);
                await Time(busy, change);
            }
            // The mean of all but the slowest tenth: Godot tells readers in some frames, not in each.
            return Mean(busy) - Mean(idle);
        }

        async Task Time(List<double> into, Action? change)
        {
            for (int i = 0; i < 100; i++)
            {
                long from = Stopwatch.GetTimestamp();
                step++;
                change?.Invoke();
                await Frames(1);
                into.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            }
        }

        static double Mean(List<double> took) => took.Order().Take(took.Count * 9 / 10).Average();
    }
}
