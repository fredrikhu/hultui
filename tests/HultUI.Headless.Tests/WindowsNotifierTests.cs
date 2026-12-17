using System.Diagnostics;
using System.Runtime.Versioning;
using HultUI.Core.Platform;
using HultUI.WindowsToasts;
using Microsoft.Win32;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Windows' toasts (docs/design/NOTIFICATIONS.md §3): the XML and the activator's CLSID everywhere, and
/// on Windows the real thing under a test app id, with pop-ups suppressed so nothing appears on screen
/// and every key and toast removed afterwards. A click comes from another process through COM, as the
/// shell sends it.
/// </summary>
[Collection(nameof(WindowsNotifierTests))]   // the activator is one per process
public sealed class WindowsNotifierTests
{
    [Fact]
    public void TheToastXml_EscapesTheText_AndCarriesTheTagAsItsLaunchArgument()
    {
        var xml = WindowsNotifier.Xml(new("tag \"<1>\" & co", "Fish & chips", "<b>not bold</b>"));

        Assert.Equal(
            "<toast launch=\"tag &quot;&lt;1&gt;&quot; &amp; co\"><visual><binding template=\"ToastGeneric\">" +
            "<text>Fish &amp; chips</text><text>&lt;b&gt;not bold&lt;/b&gt;</text></binding></visual></toast>", xml);
    }

    [Fact]
    public void TheToastXml_HasAnActionPerButton_AfterTheVisual_Escaped()
    {
        var xml = WindowsNotifier.Xml(new SystemNotification("task:42:2026-12-14", "Water the plants", "Due now")
        {
            Buttons =
            [
                new("done", "Done & \"dusted\" <now>"),
                new("open", "Open") { OpensApp = true },
            ],
        });

        Assert.Equal(
            "<toast launch=\"task:42:2026-12-14\"><visual><binding template=\"ToastGeneric\">" +
            "<text>Water the plants</text><text>Due now</text></binding></visual><actions>" +
            "<action content=\"Done &amp; &quot;dusted&quot; &lt;now&gt;\" arguments=\"hultui-button:b:done:task:42:2026-12-14\" activationType=\"background\"/>" +
            "<action content=\"Open\" arguments=\"hultui-button:f:open:task:42:2026-12-14\" activationType=\"foreground\"/>" +
            "</actions></toast>", xml);
        // No buttons, no actions: the XML of a toast scheduled before buttons existed.
        Assert.DoesNotContain("<actions>", WindowsNotifier.Xml(new("t", "a", "b")));
    }

    [Fact]
    public void AButtonsArguments_ReadBack_WithATagThatHoldsColons()
    {
        var tag = "task:42:snooze:1765700000";
        foreach (var button in new NotificationButton[] { new("done", "Done"), new("in-bed.now_2", "In bed") { OpensApp = true } })
        {
            var arguments = WindowsNotifier.ButtonArguments(tag, button);
            Assert.Equal((new NotificationButtonPress(tag, button.Id), button.OpensApp), WindowsNotifier.ParseButtonArguments(arguments));
        }

        // A tap's arguments are the tag; what starts like a press but isn't one reads as nothing.
        Assert.Null(WindowsNotifier.ParseButtonArguments(tag));
        Assert.Null(WindowsNotifier.ParseButtonArguments("hultui-button:"));
        Assert.Null(WindowsNotifier.ParseButtonArguments("hultui-button:x:done:tag"));
        Assert.Null(WindowsNotifier.ParseButtonArguments("hultui-button:b:done"));
        Assert.Null(WindowsNotifier.ParseButtonArguments("hultui-button:b::tag"));
        Assert.Null(WindowsNotifier.ParseButtonArguments("hultui-button:b:done:"));
    }

    [Fact]
    public void TheActivatorClsid_IsAVersion5Uuid_OfTheAppId_TheSameOnEveryMachine()
    {
        var clsid = WindowsNotifier.ActivatorClsid("org.hultui.Junction");

        // Python's uuid.uuid5 with HultUI's namespace gives the same: pinned, because an installed app's
        // registry key is named by it.
        Assert.Equal(new Guid("ea5c8d77-34ff-5df6-9c20-c225ab280e69"), clsid);
        Assert.NotEqual(clsid, WindowsNotifier.ActivatorClsid("org.hultui.Reel"));
    }

    [Fact]
    public void Show_Schedule_Cancel_ReachWindows_AndTheAppIsRegistered()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var app = new TestApp();
        var notifier = app.Notifier;

        notifier.Show(new("shown", "HultUI test", "shown now"));
        notifier.Schedule(new("later-1", "HultUI test", "later"), DateTimeOffset.Now.AddHours(1));
        notifier.Schedule(new("later-2", "HultUI test", "later"), DateTimeOffset.Now.AddHours(2));

        Assert.Equal(["shown"], notifier.ShownTags());
        Assert.Equal(["later-1", "later-2"], notifier.ScheduledTags().Order());

        // The registration: name, and the class a click starts the app through.
        var (appKey, clsidKey) = WindowsNotifier.RegistryKeys(app.Setup.AppId);
        using (var key = Registry.CurrentUser.OpenSubKey(appKey)!)
        {
            Assert.Equal("HultUI notification tests", key.GetValue("DisplayName"));
            Assert.Equal(WindowsNotifier.ActivatorClsid(app.Setup.AppId).ToString("B"), key.GetValue("CustomActivator"));
        }
        using (var server = Registry.CurrentUser.OpenSubKey(clsidKey + @"\LocalServer32")!)
            Assert.Equal($"\"{Environment.ProcessPath}\" -HultUINotification", server.GetValue(""));

        // Scheduling a tag takes down what it shows; showing it drops what it had scheduled.
        notifier.Schedule(new("shown", "HultUI test", "snoozed"), DateTimeOffset.Now.AddHours(1));
        Assert.Empty(notifier.ShownTags());
        Assert.Equal(["later-1", "later-2", "shown"], notifier.ScheduledTags().Order());
        notifier.Show(new("later-1", "HultUI test", "early"));
        Assert.Equal(["later-1"], notifier.ShownTags());
        Assert.Equal(["later-2", "shown"], notifier.ScheduledTags().Order());

        notifier.Cancel("later-1");
        notifier.Cancel("later-2");
        Assert.Empty(notifier.ShownTags());
        Assert.Equal(["shown"], notifier.ScheduledTags());

        notifier.Show(new("again", "HultUI test", "shown"));
        notifier.CancelAll();
        Assert.Empty(notifier.ShownTags());
        Assert.Empty(notifier.ScheduledTags());
    }

    [Fact]
    public void AClickFromAnotherProcess_ThroughCom_RaisesActivated_OnTheUiThread()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var session = HeadlessSession.Create();
        using var app = new TestApp(() => session.Application);
        var clicks = new List<(string Tag, int Thread)>();
        int uiThread = Environment.CurrentManagedThreadId;
        app.Notifier.Activated += tag => clicks.Add((tag, Environment.CurrentManagedThreadId));
        app.Notifier.Show(new("build:42", "HultUI test", "click me"));   // registers the app and its class

        // What the shell does with a click: create the registered class, out of process, and call Activate
        // with the app id and the toast's launch argument.
        int before = ToastActivator.Delivered;
        Click(WindowsNotifier.ActivatorClsid(app.Setup.AppId), app.Setup.AppId, "build:42");
        Assert.Equal(before + 1, ToastActivator.Delivered);
        Assert.Equal(1, app.Notifier.Activations.HeldCount);

        session.PumpUntil(() => clicks.Count > 0, TimeSpan.FromSeconds(10));
        Assert.Equal([("build:42", uiThread)], clicks);
    }

    [Fact]
    public void ToastsWithButtons_ShownAndScheduled_AreTakenByWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var app = new TestApp();
        NotificationButton[] buttons = [new("done", "Done"), new("snooze", "Snooze 10 min"), new("open", "Open") { OpensApp = true }];

        // Windows reads the XML when the toast is made: one it refused would throw, and Show would
        // write the failure to stderr and show nothing.
        app.Notifier.Show(new("task:1", "HultUI test", "with buttons") { Buttons = buttons });
        app.Notifier.Schedule(new("task:2", "HultUI test", "later, with buttons") { Buttons = buttons }, DateTimeOffset.Now.AddHours(1));

        Assert.Equal(["task:1"], app.Notifier.ShownTags());
        Assert.Equal(["task:2"], app.Notifier.ScheduledTags());
    }

    [Fact]
    public void APressFromAnotherProcess_ThroughCom_RaisesButtonPressed_OnTheUiThread_NotActivated()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var session = HeadlessSession.Create();
        using var app = new TestApp(() => session.Application);
        var presses = new List<(NotificationButtonPress Press, int Thread)>();
        var clicks = new List<string>();
        int uiThread = Environment.CurrentManagedThreadId;
        app.Notifier.ButtonPressed += press => presses.Add((press, Environment.CurrentManagedThreadId));
        app.Notifier.Activated += clicks.Add;
        var window = (HeadlessPlatformWindow)session.Application.PrimaryWindow.PlatformWindow;
        int raised = window.RaiseCount;
        var notification = new SystemNotification("task:42:2026-12-14", "HultUI test", "press me")
        {
            Buttons = [new("done", "Done"), new("open", "Open") { OpensApp = true }],
        };
        app.Notifier.Show(notification);   // registers the app and its class
        var clsid = WindowsNotifier.ActivatorClsid(app.Setup.AppId);

        // A background button: the press, and the window stays where it is.
        Click(clsid, app.Setup.AppId, WindowsNotifier.ButtonArguments(notification.Tag, notification.Buttons[0]));
        session.PumpUntil(() => presses.Count > 0, TimeSpan.FromSeconds(10));
        Assert.Equal([(new NotificationButtonPress("task:42:2026-12-14", "done"), uiThread)], presses);
        Assert.Equal(raised, window.RaiseCount);

        // A button that opens the app brings the window forward first.
        Click(clsid, app.Setup.AppId, WindowsNotifier.ButtonArguments(notification.Tag, notification.Buttons[1]));
        session.PumpUntil(() => presses.Count > 1, TimeSpan.FromSeconds(10));
        Assert.Equal(new NotificationButtonPress("task:42:2026-12-14", "open"), presses[1].Press);
        Assert.Equal(raised + 1, window.RaiseCount);

        // Arguments that start like a press but aren't one reach neither event.
        app.Notifier.Clicked("hultui-button:x:done:tag");
        session.PumpFrames(2);
        Assert.Equal(2, presses.Count);
        Assert.Empty(clicks);
    }

    /// <summary>
    /// Whether Windows delivers a scheduled toast for an app id it has never seen a toast from. Slow (it
    /// waits for the toast's time) and only meaningful outside a packaged host, whose registry writes
    /// Windows never sees: so it runs only with HULTUI_TOAST_DELIVERY=1, from a normal terminal.
    /// </summary>
    [Fact]
    public void AScheduledToast_ForANewAppId_ReachesActionCenter()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("HULTUI_TOAST_DELIVERY") != "1") return;
        using var fresh = new TestApp();
        using var known = new TestApp();
        known.Notifier.Show(new("first", "HultUI test", "seen once"));
        known.Notifier.Cancel("first");

        var at = DateTimeOffset.Now.AddSeconds(4);
        fresh.Notifier.Schedule(new("due", "HultUI test", "never seen"), at);
        known.Notifier.Schedule(new("due", "HultUI test", "seen before"), at);
        Thread.Sleep(TimeSpan.FromSeconds(10));

        var report = $"never seen: [{string.Join(", ", fresh.Notifier.ShownTags())}], " +
                     $"seen before: [{string.Join(", ", known.Notifier.ShownTags())}]";
        Console.WriteLine(report);
        Assert.True(known.Notifier.ShownTags().SequenceEqual(["due"]), report);
        Assert.True(fresh.Notifier.ShownTags().SequenceEqual(["due"]), report);
    }

    /// <summary>Windows PowerShell, a process of its own, creates the class by CLSID as the shell does
    /// (COM finds this process's registered class object) and calls Activate.</summary>
    [SupportedOSPlatform("windows")]
    private static void Click(Guid clsid, string appId, string launch)
    {
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            Add-Type -TypeDefinition @'
            using System;
            using System.Runtime.InteropServices;
            [ComImport, Guid("53E31837-6600-4A81-9395-75CFFE746F94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface INotificationActivationCallback
            {
                void Activate([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                    [MarshalAs(UnmanagedType.LPWStr)] string invokedArgs, IntPtr data, uint count);
            }
            public static class Shell
            {
                public static void Click(Guid clsid, string appId, string launch)
                {
                    var callback = (INotificationActivationCallback)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
                    callback.Activate(appId, launch, IntPtr.Zero, 0);
                }
            }
            '@
            [Shell]::Click([Guid]'{{clsid}}', '{{appId}}', '{{launch}}')
            """;
        var file = Path.Combine(Path.GetTempPath(), $"hultui-click-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(file, script);
        try
        {
            var psi = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", file })
                psi.ArgumentList.Add(arg);
            using var shell = Process.Start(psi)!;
            var output = shell.StandardOutput.ReadToEndAsync();
            var errors = shell.StandardError.ReadToEndAsync();
            Assert.True(shell.WaitForExit(60_000), "PowerShell did not finish");
            Assert.True(shell.ExitCode == 0, $"PowerShell failed ({shell.ExitCode}): {errors.Result} {output.Result}");
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>A notifier under an app id of its own, which takes everything it made away again.</summary>
    [SupportedOSPlatform("windows")]
    private sealed class TestApp : IDisposable
    {
        public NotificationSetup Setup { get; } = new()
        {
            AppId = $"org.hultui.tests.notifications.{Guid.NewGuid():N}"[..48],
            DisplayName = "HultUI notification tests",
        };

        public WindowsNotifier Notifier { get; }

        public TestApp(Func<Application?>? target = null)
        {
            Notifier = new WindowsNotifier(() => Setup, target) { SuppressPopups = true };
        }

        public void Dispose()
        {
            try
            {
                Notifier.CancelAll();
            }
            finally
            {
                ToastActivator.Revoke();
                var (appKey, clsidKey) = WindowsNotifier.RegistryKeys(Setup.AppId);
                Registry.CurrentUser.DeleteSubKeyTree(appKey, throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree(clsidKey, throwOnMissingSubKey: false);
            }
        }
    }
}
