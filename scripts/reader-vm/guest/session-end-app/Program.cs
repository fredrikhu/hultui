using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Layout;

// An app to sign out and shut down with, in the reader VM: it writes what it is told, and when, to a log on the
// disk, which is there after the session.
//
//   SessionEndApp.exe <log> [say-nothing | block | wait:<seconds> | fail] [hidden] [slow-exit:<seconds>]
//
//   block           has unsaved work until the user shuts down anyway
//   wait:<seconds>  has the session wait for a save that takes so long
//   fail            as wait:1, and the save fails
//   hidden          its window is hidden in the tray, as an app that lives there
//   slow-exit       works so long after Application.Run, when its windows are gone
//
// A second, plain window on a thread of its own logs Windows' two messages as they come.
static class App
{
    private static StreamWriter s_log = null!;

    internal static void Log(string what)
    {
        lock (s_log) s_log.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {what}");
    }

    private static int Option(string[] args, string name) =>
        args.FirstOrDefault(a => a.StartsWith(name + ":")) is { } a ? int.Parse(a[(name.Length + 1)..]) : 0;

    [STAThread]
    static void Main(string[] args)
    {
        s_log = new StreamWriter(new FileStream(args[0], FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        int wait = args.Contains("fail") ? 1 : Option(args, "wait"), slowExit = Option(args, "slow-exit");
        Log($"start {string.Join(' ', args[1..])}");
        new Thread(PlainWindow.Run) { IsBackground = true }.Start();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Log("process exits");

        using (var app = new Application("Session end sample", 700, 400) { ExitMode = ExitMode.OnQuit })
        {
            var window = app.PrimaryWindow;
            window.SetRoot(Flex.Column().Padding(30).Gap(20).AlignItems(AlignItems.FlexStart).Children(
                Text.New(string.Join(' ', args[1..])), Button.New("Save")));
            window.Closed += () => { Log("window closed"); app.Quit(); };
            app.Terminating += () => Log("terminating");
            app.SessionEndCancelled += () => Log("session end cancelled");
            app.SessionEnding += request =>
            {
                Log($"session ending: {request.Reason}, can block: {request.CanBlock}");
                if (args.Contains("block"))
                {
                    if (request.CanBlock) request.Block("Report.txt has changes that are not saved.");
                    else Log("draft saved");
                }
                if (wait > 0) request.WaitFor(Save(), "Saving Report.txt.");
            };
            async Task Save()
            {
                await Task.Delay(wait * 1000);
                if (args.Contains("fail")) throw new IOException("disk full");
                Log("save done");
            }
            app.UnhandledException += report => { Log($"failed: {report.Exception.Message}"); report.Handled = true; };
            if (args.Contains("hidden")) window.Hide();
            app.Run();
            Log("run returned");
        }
        for (int i = 1; i <= slowExit; i++)
        {
            Thread.Sleep(1000);
            Log($"{i} s after run");
        }
    }

}

static unsafe class PlainWindow
{
    public static void Run()
    {
        nint window = CreateWindowExW(0, "STATIC", "plain", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
        SetWindowSubclass(window, &Proc, 1, 0);
        byte* message = stackalloc byte[48];
        while (GetMessageW(message, 0, 0, 0) > 0) DispatchMessageW(message);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Proc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == 0x0011) App.Log($"  plain window: WM_QUERYENDSESSION 0x{(uint)lParam:X8}");
        if (message == 0x0016) App.Log($"  plain window: WM_ENDSESSION {wParam} 0x{(uint)lParam:X8}");
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32")] private static extern int GetMessageW(byte* message, nint hwnd, uint first, uint last);
    [DllImport("user32")] private static extern nint DispatchMessageW(byte* message);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint hwnd, delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
}
