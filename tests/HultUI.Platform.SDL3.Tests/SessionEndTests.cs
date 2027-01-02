using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// The system's words for the end of the session on their way to the app: Windows' two messages, sent here
/// as Windows sends them, and SIGTERM on Linux. That Windows really asks this window, waits for it and shows
/// its reason was seen in a virtual machine (docs/design/SESSION-END.md).
/// </summary>
public sealed class SessionEndTests
{
    private sealed class App : ISessionEndFollower
    {
        public readonly BlockingCollection<(string What, SessionEndAsk? Ask)> Told = [];
        public void SessionEndAsked(SessionEndAsk ask) => Told.Add(("asked", ask));
        public void SessionStays() => Told.Add(("stays", null));
        public void SessionEnds(SessionEndAsk ask) => Told.Add(("ends", ask));

        public SessionEndAsk? Next(string what)
        {
            Assert.True(Told.TryTake(out var told, 10_000), $"never told: {what}");
            Assert.Equal(what, told.What);
            return told.Ask;
        }
    }

    private const uint WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016;
    private const uint CloseApp = 1, Critical = 0x40000000, LogOff = 0x80000000;

    private static Task<nint> Send(nint window, uint message, nint wParam, uint flags) =>
        Task.Factory.StartNew(() => SendMessageW(window, message, wParam, unchecked((nint)(int)flags)), TaskCreationOptions.LongRunning);

    [SupportedOSPlatform("windows")]
    private static (WindowsSessionEnd Watch, App App, nint Window) Start()
    {
        var app = new App();
        var watch = new WindowsSessionEnd(app);
        Assert.True(SpinWait.SpinUntil(() => watch.Window != 0, 10_000));
        return (watch, app, watch.Window);
    }

    [Theory]
    [InlineData(0u, SessionEndReason.ShutDown)]
    [InlineData(LogOff, SessionEndReason.SignOut)]
    [InlineData(CloseApp, SessionEndReason.CloseApp)]
    public async Task Windows_TheAnswerIsTheApps_AndWindowsWaitsForIt(uint flags, SessionEndReason reason)
    {
        if (!OperatingSystem.IsWindows()) return;
        var (watch, app, window) = Start();
        using var _ = watch;
        Assert.Equal(0, GetParent(window));   // top level: Windows asks no other
        Assert.False(IsWindowVisible(window));

        var sent = Send(window, WM_QUERYENDSESSION, 0, flags);
        var ask = app.Next("asked")!;
        Assert.Equal((reason, true), (ask.Reason, ask.CanBlock));
        ask.Wait("Saving Report.txt.");
        await Task.Delay(100);
        Assert.False(sent.IsCompleted);
        Assert.Equal("Saving Report.txt.", ShownReason(window));
        ask.Agree();
        Assert.Equal(1, await sent);
        Assert.Null(ShownReason(window));

        // The next time it blocks: the reason stays up for Windows' screen, until the user turns back.
        sent = Send(window, WM_QUERYENDSESSION, 0, flags);
        app.Next("asked")!.Block("Report.txt is not saved.");
        Assert.Equal(0, await sent);
        Assert.Equal("Report.txt is not saved.", ShownReason(window));
        await Send(window, WM_ENDSESSION, 0, flags);
        app.Next("stays");
        Assert.Null(ShownReason(window));
    }

    /// <summary>"Shut down anyway": no answer is waited for, since Windows ends an app that takes over a
    /// second to give one.</summary>
    [Fact]
    public async Task Windows_AForcedEnd_IsAgreedToAtOnce()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (watch, app, window) = Start();
        using var _ = watch;
        Assert.Equal(1, await Send(window, WM_QUERYENDSESSION, 0, Critical));
        Assert.False(app.Next("asked")!.CanBlock);
    }

    /// <summary>The end is held until the app has saved and closed, and then a little for the process to
    /// go by itself. It may come while the question is still open.</summary>
    [Fact]
    public async Task Windows_TheEnd_IsHeldUntilTheAppHasClosed()
    {
        if (!OperatingSystem.IsWindows()) return;
        int before = WindowsSessionEnd.ExitMs;
        WindowsSessionEnd.ExitMs = 300;
        try
        {
            var (watch, app, window) = Start();
            var question = Send(window, WM_QUERYENDSESSION, 0, 0);
            app.Next("asked");
            var end = Send(window, WM_ENDSESSION, 1, Critical);
            var ask = app.Next("ends")!;
            Assert.False(ask.CanBlock);
            await Task.Delay(100);
            Assert.False(end.IsCompleted);

            long closed = Environment.TickCount64;
            ask.Agree();
            watch.Dispose();   // as the app does on its way out
            await end;
            Assert.True(Environment.TickCount64 - closed >= 250, "the process got no time to go by itself");
            Assert.Equal(1, await question);
            Assert.True(SpinWait.SpinUntil(() => !IsWindow(window), 10_000));
        }
        finally { WindowsSessionEnd.ExitMs = before; }
    }

    /// <summary>A question held for over five seconds ends badly: Windows kills the app at its answer, and an
    /// installer has stopped listening. So the answer is yes in time, and the end waits for the work with
    /// the reason up.</summary>
    [Fact]
    public async Task Windows_LongWork_IsAgreedToInTime_AndWaitedForInTheEnd()
    {
        if (!OperatingSystem.IsWindows()) return;
        int answer = WindowsSessionEnd.AnswerMs, exit = WindowsSessionEnd.ExitMs;
        (WindowsSessionEnd.AnswerMs, WindowsSessionEnd.ExitMs) = (300, 100);
        try
        {
            var (watch, app, window) = Start();
            using var _ = watch;
            var question = Send(window, WM_QUERYENDSESSION, 0, 0);
            app.Next("asked")!.Wait("Saving Report.txt.");
            Assert.Equal(1, await question);
            Assert.Equal("Saving Report.txt.", ShownReason(window));

            var end = Send(window, WM_ENDSESSION, 1, 0);
            var ask = app.Next("ends")!;
            await Task.Delay(500);
            Assert.False(end.IsCompleted);
            Assert.Equal("Saving Report.txt.", ShownReason(window));
            ask.Agree();
            await end;
        }
        finally { (WindowsSessionEnd.AnswerMs, WindowsSessionEnd.ExitMs) = (answer, exit); }
    }

    /// <summary>An app that does not hear the question, busy on its UI thread, may have something to lose:
    /// the user decides. Nor is it ended after five seconds once they have.</summary>
    [Fact]
    public async Task Windows_ABusyApp_Blocks_AndItsEndIsHeldWithAReason()
    {
        if (!OperatingSystem.IsWindows()) return;
        int answer = WindowsSessionEnd.AnswerMs, exit = WindowsSessionEnd.ExitMs;
        (WindowsSessionEnd.AnswerMs, WindowsSessionEnd.ExitMs) = (200, 100);
        try
        {
            var (watch, app, window) = Start();
            using var _ = watch;
            Assert.Equal(0, await Send(window, WM_QUERYENDSESSION, 0, 0));
            Assert.Equal("Still working.", ShownReason(window));
            app.Next("asked");
            await Send(window, WM_ENDSESSION, 0, 0);
            app.Next("stays");
            Assert.Null(ShownReason(window));

            var end = Send(window, WM_ENDSESSION, 1, 0);
            var ask = app.Next("ends")!;
            Assert.True(SpinWait.SpinUntil(() => ShownReason(window) == "Still working.", 10_000));
            Assert.False(end.IsCompleted);
            ask.Agree();
            await end;
        }
        finally { (WindowsSessionEnd.AnswerMs, WindowsSessionEnd.ExitMs) = (answer, exit); }
    }

    /// <summary>An application disposed while Windows waits for it does not keep Windows waiting.</summary>
    [Fact]
    public async Task Windows_AnAppThatIsGone_Agrees()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (watch, app, window) = Start();
        var sent = Send(window, WM_QUERYENDSESSION, 0, 0);
        app.Next("asked");
        watch.Dispose();
        Assert.Equal(1, await sent);
        Assert.True(SpinWait.SpinUntil(() => !IsWindow(window), 10_000));
    }

    [Fact]
    public void Linux_SIGTERM_TellsTheAppTheSessionEnds()
    {
        if (!OperatingSystem.IsLinux()) return;
        var app = new App();
        using var signal = new TerminationSignal(app);
        Assert.Equal(0, kill(Environment.ProcessId, 15));
        var ask = app.Next("ends")!;
        Assert.Equal((SessionEndReason.CloseApp, false), (ask.Reason, ask.CanBlock));
    }

    private static unsafe string? ShownReason(nint window)
    {
        uint size = 256;
        char* text = stackalloc char[256];
        return ShutdownBlockReasonQuery(window, text, &size) ? new string(text) : null;
    }

    [DllImport("user32")] private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32")] private static extern nint GetParent(nint window);
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] private static extern bool IsWindow(nint window);
    [DllImport("user32")] private static extern unsafe bool ShutdownBlockReasonQuery(nint window, char* text, uint* size);
    [DllImport("libc")] private static extern int kill(int pid, int signal);
}
