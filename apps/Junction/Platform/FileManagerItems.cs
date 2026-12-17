using Tmds.DBus.Protocol;

namespace Junction.Platform;

/// <summary>
/// Asks the desktop's file manager to show files selected in their folder: the freedesktop.org
/// <c>org.freedesktop.FileManager1</c> interface, <c>ShowItems</c>. Dolphin, Nautilus, Nemo, Caja and
/// Thunar answer it, and D-Bus starts the one installed when none is running. Its second argument,
/// the startup id, is the launch's activation token, so the file manager's window can come forward
/// on Wayland.
/// </summary>
internal static class FileManagerItems
{
    internal const string Service = "org.freedesktop.FileManager1";
    private const string ObjectPath = "/org/freedesktop/FileManager1";

    /// <summary>How long a file manager that D-Bus is still starting is waited for. Past it the
    /// request still stands, so it is taken as asked: opening the folder as well would show it twice.</summary>
    internal static TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Shows <paramref name="paths"/> selected in a file manager window. Null when one was
    /// asked to, else why not: no session bus, no file manager that offers the interface, or a path
    /// that is not absolute. Blocks while the bus answers, up to <see cref="Patience"/>; call it off
    /// the UI thread. <paramref name="busAddress"/> and <paramref name="service"/> are for tests.</summary>
    public static string? Show(IReadOnlyList<string> paths, string? activationToken,
        string? busAddress = null, string service = Service)
    {
        var uris = new List<string>(paths.Count);
        foreach (var path in paths)
        {
            if (ToUri(path) is not { } uri) return $"Not a path on this computer: {path}";
            uris.Add(uri);
        }
        busAddress ??= DBusAddress.Session;
        if (string.IsNullOrEmpty(busAddress)) return "No desktop session to ask";

        // On a pool thread: a connection made from a thread with a synchronization context reads its
        // replies there, and a wait on that thread would never see them.
        var call = Task.Run(async () =>
        {
            using var bus = new DBusConnection(busAddress);
            await bus.ConnectAsync();
            await bus.CallMethodAsync(Build(bus, service, uris, activationToken ?? ""));
        });
        try
        {
            call.Wait(Patience);
            return null;
        }
        catch (AggregateException e) when (e.InnerException is DBusErrorReplyException reply)
        {
            return reply.ErrorName == "org.freedesktop.DBus.Error.ServiceUnknown"
                ? "No file manager here shows a file in its folder"
                : reply.Message;
        }
        catch (AggregateException e) when (e.InnerException is DBusConnectionException or IOException
            or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            return e.InnerException!.Message;
        }
    }

    /// <summary>A <c>file:</c> URI with everything a URI cannot hold escaped (<c>#</c>, <c>%</c>,
    /// spaces, non-ASCII), or null for a path that is not absolute.</summary>
    internal static string? ToUri(string path) =>
        Path.IsPathFullyQualified(path) && Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile
            ? uri.AbsoluteUri
            : null;

    private static MessageBuffer Build(DBusConnection bus, string service, List<string> uris, string startupId)
    {
        var writer = bus.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(destination: service, path: ObjectPath, @interface: Service,
                member: "ShowItems", signature: "ass");
            writer.WriteArray(uris);
            writer.WriteString(startupId);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }
}
