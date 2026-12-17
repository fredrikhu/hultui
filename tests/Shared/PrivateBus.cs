using System.Diagnostics;
using Tmds.DBus.Protocol;

namespace HultUI.Testing;

/// <summary>A D-Bus daemon of the test's own, with no service folders: nothing is started on
/// it by name, so asking for a service that is not there (a file manager, a notification server)
/// cannot start a real one.</summary>
internal sealed class PrivateBus : IDisposable
{
    private readonly Process _daemon;
    private readonly string _config;
    private readonly List<DBusConnection> _served = [];
    public string Address { get; }

    private PrivateBus(Process daemon, string config, string address) => (_daemon, _config, Address) = (daemon, config, address);

    /// <summary>Null where there is no dbus-daemon to run.</summary>
    public static PrivateBus? Start()
    {
        if (!File.Exists("/usr/bin/dbus-daemon")) return null;
        var config = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hultui-bus-{Guid.NewGuid():N}.conf");
        File.WriteAllText(config, """
            <!DOCTYPE busconfig PUBLIC "-//freedesktop//DTD D-Bus Bus Configuration 1.0//EN"
             "http://www.freedesktop.org/standards/dbus/1.0/busconfig.dtd">
            <busconfig>
              <type>session</type>
              <listen>unix:tmpdir=/tmp</listen>
              <auth>EXTERNAL</auth>
              <policy context="default">
                <allow send_destination="*" eavesdrop="true"/>
                <allow eavesdrop="true"/>
                <allow own="*"/>
              </policy>
            </busconfig>
            """);
        var psi = new ProcessStartInfo("/usr/bin/dbus-daemon")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "--config-file=" + config, "--nofork", "--nopidfile", "--print-address=1" })
            psi.ArgumentList.Add(arg);
        var daemon = Process.Start(psi)!;
        var address = daemon.StandardOutput.ReadLine();
        if (string.IsNullOrEmpty(address))
        {
            daemon.Kill();
            File.Delete(config);
            return null;
        }
        return new PrivateBus(daemon, config, address.Trim());
    }

    /// <summary>Puts <paramref name="handler"/> on the bus under <paramref name="name"/>.</summary>
    public T Serve<T>(string name, T handler) where T : IPathMethodHandler
    {
        var connection = new DBusConnection(Address);
        _served.Add(connection);
        Task.Run(async () =>
        {
            await connection.ConnectAsync();
            connection.AddMethodHandler(handler);
            await connection.RequestNameAsync(name);
        }).GetAwaiter().GetResult();
        return handler;
    }

    public void Dispose()
    {
        foreach (var c in _served) c.Dispose();
        try { _daemon.Kill(); _daemon.WaitForExit(5000); } catch (InvalidOperationException) { }
        _daemon.Dispose();
        File.Delete(_config);
    }
}
