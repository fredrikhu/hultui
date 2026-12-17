using System.Collections.Concurrent;
using System.Diagnostics;
using Tmds.DBus.Protocol;

namespace VesperCommander;

/// <summary>
/// Windows file shares on a Linux desktop: what <c>\\server</c> is in Explorer, as
/// <c>smb://server</c>. A server is listed for its shares, and a share is mounted when it is
/// opened, then browsed as the folder the desktop mounted it on.
///
/// <para><b>Why a mount.</b> Linux has no <c>\\server\share</c> the filesystem answers for: a share
/// is files only once something has mounted it. The desktop already does that for its own file
/// manager — KDE through kio-fuse (<c>/run/user/…/kio-fuse-…/smb/server/share</c>), GNOME through
/// gvfs (<c>/run/user/…/gvfs/smb-share:server=…,share=…</c>) — and asks for a password in its own
/// dialog when a share wants one. So Vesper asks the desktop, rather than mounting with root.</para>
///
/// <para><b>Listing a server</b> is <c>smbclient -L</c> as a guest, which needs nothing mounted,
/// then GNOME's <c>gio list</c> where Samba's client is not installed. A server that lists its shares
/// only to a known user says so (Denied).</para>
///
/// <para>Paths are written <c>smb://server/share/folder</c>; <c>//server/share</c> and
/// <c>\\server\share</c> are read the same way.</para>
/// </summary>
internal static class SmbShares
{
    public const string Scheme = "smb://";

    // ── Paths ────────────────────────────────────────────────────────────

    /// <summary>A server, a share on it, and the folder inside the share ("" for its root).</summary>
    public sealed record Location(string Host, string? Share, string Rest)
    {
        /// <summary>The server's own path: <c>smb://server</c>.</summary>
        public string ServerPath => Scheme + Host;

        /// <summary>The share's path, without the folder inside it.</summary>
        public string? SharePath => Share is null ? null : $"{Scheme}{Host}/{Share}";

        public override string ToString() =>
            Share is null ? ServerPath : Rest.Length == 0 ? SharePath! : $"{SharePath}/{Rest}";
    }

    /// <summary>The share location <paramref name="path"/> names — <c>smb://server/share/folder</c>,
    /// <c>//server/share</c> or <c>\\server\share</c> — or null for any other path.</summary>
    public static Location? Parse(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim();
        string rest;
        if (p.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) rest = p[Scheme.Length..];
        else if (p.StartsWith("//", StringComparison.Ordinal) || p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // "\\?\" and "\\.\" are Windows' device prefixes, not servers.
            if (p.Length > 2 && p[2] is '?' or '.' && (p.Length == 3 || p[3] is '\\' or '/')) return null;
            rest = p[2..];
        }
        else return null;

        var parts = rest.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        return new Location(parts[0], parts.Length > 1 ? parts[1] : null, string.Join('/', parts.Skip(2)));
    }

    // ── Listing a server ─────────────────────────────────────────────────

    /// <summary>Stands in for the programs, so every outcome can be tested without a server: the
    /// program, its arguments, and the answer (exit code, output, errors). Null in shipped paths.</summary>
    internal static Func<string, string[], (int Exit, string Out, string Err)?>? RunOverride;

    /// <summary>The disk shares <paramref name="host"/> offers a guest. Blocking — call it off the UI
    /// thread, after the host has been dialled (<see cref="PathProbe.ReachableAsync"/>).</summary>
    public static ShareListing List(string host, CancellationToken ct = default)
    {
        if (Run("smbclient", ["-g", "-N", "-L", "//" + host], TimeSpan.FromSeconds(15), ct) is { } smb)
            return ParseSmbclient(smb.Exit, smb.Out, smb.Err);
        if (Run("gio", ["list", Scheme + host], TimeSpan.FromSeconds(15), ct) is { } gio)
            return ParseGioList(gio.Exit, gio.Out, gio.Err);
        return ShareListing.None;
    }

    /// <summary><c>smbclient -g -L</c>'s answer: one <c>Disk|name|comment</c> line a share. Printers
    /// and IPC$ are not folders. A refusal is Denied; anything else that failed is Offline.</summary>
    internal static ShareListing ParseSmbclient(int exit, string stdout, string stderr)
    {
        var shares = new List<string>();
        foreach (var line in stdout.Split('\n'))
        {
            var fields = line.TrimEnd('\r').Split('|');
            if (fields.Length >= 2 && fields[0] == "Disk" && fields[1].Length > 0) shares.Add(fields[1]);
        }
        if (shares.Count > 0) return new(ShareListStatus.Ok, shares);
        var said = stdout + stderr;
        if (said.Contains("NT_STATUS_ACCESS_DENIED", StringComparison.Ordinal)
            || said.Contains("NT_STATUS_LOGON_FAILURE", StringComparison.Ordinal)
            || said.Contains("NT_STATUS_ACCOUNT_DISABLED", StringComparison.Ordinal))
            return new(ShareListStatus.Denied, []);
        return exit == 0 ? new(ShareListStatus.Empty, []) : new(ShareListStatus.Offline, []);
    }

    /// <summary><c>gio list smb://server</c>'s answer: a share a line.</summary>
    internal static ShareListing ParseGioList(int exit, string stdout, string stderr)
    {
        if (exit != 0)
            return stderr.Contains("denied", StringComparison.OrdinalIgnoreCase)
                || stderr.Contains("password", StringComparison.OrdinalIgnoreCase)
                ? new(ShareListStatus.Denied, []) : new(ShareListStatus.Offline, []);
        var shares = stdout.Split('\n').Select(l => l.Trim().TrimEnd('/')).Where(l => l.Length > 0).ToList();
        return new(shares.Count > 0 ? ShareListStatus.Ok : ShareListStatus.Empty, shares);
    }

    // ── Mounting a share ─────────────────────────────────────────────────

    /// <summary>Stands in for the desktop's mounter in tests: the share's path, and the folder it was
    /// mounted on or why not. Null in shipped paths.</summary>
    internal static Func<string, (string? Path, string? Error)>? MountOverride;

    // Mounted share roots → the share they are, so ".." at one climbs to its server.
    private static readonly ConcurrentDictionary<string, Location> s_mounted = new(StringComparer.Ordinal);

    /// <summary>
    /// The local folder for <paramref name="location"/>, its share mounted by the desktop first:
    /// kio-fuse on KDE (and wherever it is running), else gvfs's <c>gio mount</c>. Blocking, and long
    /// when the desktop asks for a password — call it off the UI thread. The folder, or why not, in
    /// words for the person.
    /// </summary>
    public static (string? Path, string? Error) Mount(Location location)
    {
        if (location.SharePath is not { } share) return (null, "A server has no folder to mount");
        var (root, error) = MountOverride is { } fake ? fake(share) : MountShare(share);
        if (root is null) return (null, error ?? $"Couldn't open {share}");
        s_mounted[root.TrimEnd('/')] = location with { Rest = "" };
        return (location.Rest.Length == 0 ? root : Path.Combine(root, location.Rest), null);
    }

    /// <summary>The mounted share <paramref name="localPath"/> is in — the folder it was mounted on,
    /// and the share — or null for a folder in none.</summary>
    public static (string Root, Location Share)? Under(string localPath)
    {
        foreach (var (root, share) in s_mounted)
            if (localPath == root || localPath.StartsWith(root + "/", StringComparison.Ordinal))
                return (root, share);
        return null;
    }

    /// <summary>The share a mounted folder is the root of (<c>smb://server/share</c>), or null for
    /// any other folder.</summary>
    public static Location? ShareAt(string localPath) =>
        s_mounted.TryGetValue(localPath.TrimEnd('/'), out var location) ? location : null;

    private static (string? Path, string? Error) MountShare(string share)
    {
        bool kde = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "")
            .Contains("KDE", StringComparison.OrdinalIgnoreCase);
        string? kioError = null;
        if (kde && KioFuse(share, out kioError) is { } path) return (path, null);
        if (GioMount(share, out var gioError) is { } gioPath) return (gioPath, null);
        if (!kde && KioFuse(share, out kioError) is { } late) return (late, null);
        return (null, kioError ?? gioError);
    }

    /// <summary>kio-fuse's <c>mountUrl</c>: the folder the share is at, with KDE asking for any
    /// password in its own dialog.</summary>
    private static string? KioFuse(string url, out string? error)
    {
        error = null;
        if (DBusAddress.Session is not { } address) return null;
        try
        {
            return Task.Run(async () =>
            {
                using var bus = new DBusConnection(address);
                await bus.ConnectAsync().ConfigureAwait(false);
                MessageBuffer message;
                var writer = bus.GetMessageWriter();
                try
                {
                    writer.WriteMethodCallHeader(destination: "org.kde.KIOFuse", path: "/org/kde/KIOFuse",
                        @interface: "org.kde.KIOFuse.VFS", member: "mountUrl", signature: "s");
                    writer.WriteString(url);
                    message = writer.CreateMessage();
                }
                finally { writer.Dispose(); }
                return await bus.CallMethodAsync(message,
                    static (Message m, object? _) => m.GetBodyReader().ReadString(), null).ConfigureAwait(false);
            }).GetAwaiter().GetResult();
        }
        catch (DBusErrorReplyException e) when (e.ErrorName == "org.freedesktop.DBus.Error.ServiceUnknown")
        {
            return null;                        // no kio-fuse here
        }
        catch (DBusErrorReplyException e)
        {
            error = $"Couldn't open {url}: {e.ErrorMessage}";
            return null;
        }
        catch (DBusConnectionException)
        {
            return null;
        }
    }

    /// <summary>gvfs: <c>gio mount</c> the share (a guest's, as nothing can ask for a password
    /// here), then <c>gio info</c> for the folder it is at.</summary>
    private static string? GioMount(string url, out string? error)
    {
        error = null;
        if (Run("gio", ["mount", url], TimeSpan.FromSeconds(30), default) is not { } mount) return null;
        // Mounting what is already mounted fails, and is fine.
        if (mount.Exit != 0 && !mount.Err.Contains("already mounted", StringComparison.OrdinalIgnoreCase))
        {
            error = mount.Err.Contains("password", StringComparison.OrdinalIgnoreCase)
                || mount.Err.Contains("denied", StringComparison.OrdinalIgnoreCase)
                ? $"{url} wants a password: open it once in the desktop's file manager, then here"
                : $"Couldn't open {url}: {FirstLine(mount.Err)}";
            return null;
        }
        if (Run("gio", ["info", url], TimeSpan.FromSeconds(15), default) is not { } info) return null;
        return ParseGioLocalPath(info.Out);
    }

    /// <summary>The <c>local path:</c> line of <c>gio info</c>, or null when it has none.</summary>
    internal static string? ParseGioLocalPath(string info)
    {
        foreach (var raw in info.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("local path:", StringComparison.Ordinal))
                return line["local path:".Length..].Trim() is { Length: > 0 } p ? p : null;
        }
        return null;
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";

    /// <summary>Runs a program and waits up to <paramref name="budget"/>: its exit code and output, or
    /// null when it is not installed. One that runs past its budget is stopped, and reads as failed.</summary>
    private static (int Exit, string Out, string Err)? Run(string program, string[] args, TimeSpan budget, CancellationToken ct)
    {
        if (RunOverride is { } fake) return fake(program, args);
        if (ProgramPath.Resolve(program) is not { } path) return null;
        var psi = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,     // closed at once: nothing here can type a password
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["LC_ALL"] = "C";      // the messages parsed above are the English ones
        try
        {
            using var p = Process.Start(psi)!;
            p.StandardInput.Close();
            var stdout = p.StandardOutput.ReadToEndAsync(ct);
            var stderr = p.StandardError.ReadToEndAsync(ct);
            if (!p.WaitForExit(budget) || ct.IsCancellationRequested)
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return (-1, "", "timed out");
            }
            return (p.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException
                                       or OperationCanceledException)
        {
            return (-1, "", e.Message);
        }
    }
}
