using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Platform.SDL3;
using HultUI.WinForms.Input;
using Xunit;
using Forms = System.Windows.Forms;

namespace HultUI.UiTests;

/// <summary>
/// A pen through Windows itself (docs/design/PEN.md), made up by <see cref="SyntheticPen"/>: into a window
/// of ours, and into a WinForms control. What only Windows can say: how a contact with the barrel's button
/// held is told, that the points gathered while the app was busy are all heard, and that no mouse comes
/// with them.
/// </summary>
[Collection("ui")] // one Application per process, and SDL is process-global
public sealed class PenInputUiTests
{
    private const int StrokePoints = 24;

    [UiForegroundFact]
    public void AWindow_HearsThePen_PointByPoint()
    {
        var heard = new List<(string What, PointerType Type, Point At, PenState? Pen)>();
        var paper = Box.New().FlexGrow(1).Background(new Color(40, 80, 120));
        void Note(string what, PointerEvent e) => heard.Add((what, e.PointerType, e.Position, e.Pen));
        paper.OnPointerDown(e => { e.CapturePointer(); Note($"down {e.Button}", e); });
        paper.OnPointerUp(e => Note($"up {e.Button}", e)).OnPointerCancel(e => Note("cancel", e));
        paper.OnPointerEnter(e => Note("enter", e)).OnPointerLeave(e => Note("leave", e));
        paper.On<PointerMoveEvent>(e => Note("move", e));

        using var app = new Application(new SdlWindowingPlatform(), "pen", 480, 320);
        app.SetRoot(paper);
        app.RunFrame(TimeSpan.FromMilliseconds(16));   // the first frame shows it
        var hwnd = app.PrimaryWindow.NativeHandle;
        float scale = app.PrimaryWindow.DisplayScale;
        void Pump() => app.RunFrame(TimeSpan.FromMilliseconds(16));

        foreach (bool mouseInside in (bool[])[false, true])
        {
            Play(hwnd, mouseInside, Pump, () => heard.Select(h => h.What).ToList(), heard.Clear);

            Check([.. heard.Select(h => (h.What, h.Pen, h.At.X * scale))]);
            // The mouse, which lies still, says nothing.
            Assert.True(heard.All(h => h.Type == PointerType.Pen), string.Join("\n", heard));
        }
    }

    [UiForegroundFact]
    public void AWinFormsControl_HearsThePen_PointByPoint()
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { InAForm(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();

        static void InAForm()
        {
            var heard = new List<InputEvent>();
            using var form = new Forms.Form { ClientSize = new(480, 320), TopMost = true };
            using var control = new PenControl(heard) { Dock = Forms.DockStyle.Fill };
            form.Controls.Add(control);
            form.Show();

            static string What(InputEvent.PenInput p) => p.Phase is PenPhase.Down or PenPhase.Up ? $"{p.Phase} {p.Button}".ToLowerInvariant() : $"{p.Phase}".ToLowerInvariant();
            foreach (bool mouseInside in (bool[])[false, true])
            {
                Play(control.Handle, mouseInside, Forms.Application.DoEvents,
                    () => heard.OfType<InputEvent.PenInput>().Select(What).ToList(), heard.Clear);

                Check([.. heard.OfType<InputEvent.PenInput>().Select(p => (What(p), (PenState?)p.State, p.X))]);
                // Windows made no mouse of it, and the mouse, which lies still, says nothing.
                Assert.True(heard.All(e => e is InputEvent.PenInput), string.Join("\n", heard));
            }
            Assert.True(control.Focused, "a press with the pen focuses the control");
        }
    }

    /// <summary>Reads the pen as <c>HultUIControl</c> does, without its OpenGL.</summary>
    private sealed class PenControl : Forms.Control
    {
        private readonly WinFormsInputTranslator _input;

        public PenControl(List<InputEvent> heard)
        {
            SetStyle(Forms.ControlStyles.Selectable, true);
            _input = new WinFormsInputTranslator(this, () => 1f, heard.Add);
        }

        protected override void WndProc(ref Forms.Message m)
        {
            if (_input is not null && WindowsPen.Handle(Handle, (uint)m.Msg, m.WParam, _input.Pen)) m.Result = 0;
            else base.WndProc(ref m);
        }
    }

    /// <summary>Hovers; draws a stroke with nothing pumped in between; presses with the barrel's button
    /// held, and with the eraser; and is taken away.</summary>
    private static void Play(nint hwnd, bool mouseInside, Action pump, Func<List<string>> what, Action forget)
    {
        SetWindowPos(GetAncestor(hwnd, 2), -1, 200, 200, 0, 0, 0x0001 | 0x0040); // topmost, no size, shown
        POINT origin = default;
        ClientToScreen(hwnd, ref origin);
        SetCursorPos(origin.X + (mouseInside ? 200 : -100), origin.Y + (mouseInside ? 200 : -100));
        for (int i = 0; i < 30; i++) { pump(); Thread.Sleep(10); }
        forget(); // the mouse, on its way there
        int X(int x) => origin.X + x;
        int y = origin.Y + 100;
        int from = 0;
        void Until(string next)
        {
            var clock = Stopwatch.StartNew();
            while (what().IndexOf(next, from) < 0 && clock.Elapsed < TimeSpan.FromSeconds(3)) { pump(); Thread.Sleep(5); }
            from = what().IndexOf(next, from) + 1;
            Assert.True(from > 0, $"waited for {next}, heard {string.Join(", ", what())}");
        }

        using var pen = new SyntheticPen();
        try { Strokes(); }
        catch (Win32Exception ex) { throw new InvalidOperationException($"{ex.Message} ({ex.NativeErrorCode}), heard {string.Join(", ", what())}", ex); }

        void Strokes()
        {
            pen.Hover(X(50), y);
            Until("move");

            pen.Down(X(50), y, 100, tilt: 30);
            for (int i = 1; i <= StrokePoints; i++) pen.Move(X(50 + i * 10), y, (uint)(100 + i * 30), tilt: 30);
            pen.Up(X(50 + StrokePoints * 10), y);
            Until("up 0");

            pen.Hover(X(60), y, SyntheticPen.Barrel);
            pen.Down(X(60), y, 500, SyntheticPen.Barrel);
            pen.Move(X(61), y, 500);                       // let go before the tip lifts
            pen.Up(X(61), y);
            Until("up 2");

            pen.Leave(X(61), y); // Windows does not hear of one turned over within its reach
            Until("leave");
            pen.Hover(X(70), y, SyntheticPen.Inverted);
            pen.Down(X(70), y, 500, SyntheticPen.Inverted | SyntheticPen.Eraser);
            pen.Up(X(70), y, SyntheticPen.Inverted);
            Until("up 0");

            pen.Leave(X(70), y);
            Until("leave");
        }
    }

    private static void Check(List<(string What, PenState? Pen, float X)> heard)
    {
        string all = string.Join("\n", heard.Select(h => $"{h.What} at {h.X}: {h.Pen}"));
        int down = heard.FindIndex(h => h.What == "down 0"), up = heard.FindIndex(h => h.What == "up 0");
        Assert.True(down > 0 && up > down, all);
        var hover = heard[down - 1].Pen!;
        Assert.True(!hover.IsInContact && hover.Pressure == 0, all);

        // Every point, with its own pressure, though the app drew no frame meanwhile.
        var stroke = heard[down..up].DistinctBy(h => h.Pen!.Pressure).ToList();
        Assert.True(stroke.Count == StrokePoints + 1, $"{stroke.Count} of {StrokePoints + 1} points\n{all}");
        for (int i = 0; i <= StrokePoints; i++)
        {
            Assert.Equal((100 + i * 30) / 1024f, stroke[i].Pen!.Pressure, 0.002f);
            Assert.Equal(30, stroke[i].Pen!.TiltX);
            Assert.Equal(50 + i * 10, stroke[i].X, 1.5f);
        }

        int right = heard.FindIndex(h => h.What == "down 2");
        Assert.True(right > up && heard[right].Pen!.Buttons == PenButtons.Barrel, all);
        Assert.Single(heard, h => h.What == "up 2");
        int eraser = heard.FindLastIndex(h => h.What == "down 0");
        Assert.True(eraser > right && heard[eraser].Pen!.IsEraser && !heard[down].Pen!.IsEraser, all);
        Assert.Equal("leave", heard[^1].What);
        Assert.DoesNotContain(heard, h => h.What == "cancel");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref POINT point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
}
