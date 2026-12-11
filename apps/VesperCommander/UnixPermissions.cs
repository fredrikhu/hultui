using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace VesperCommander;

/// <summary>What <c>ls -l</c> says about one file: its type, permission bits, owner and
/// group, and where it points if it is a symbolic link. The preview shows it on Linux in
/// place of the Windows attribute letters, which say next to nothing there. .NET makes up a
/// "hidden" flag from a leading dot and a "read-only" one from the write bits.</summary>
/// <param name="Path">The file this was read from. The preview loads it off the UI thread
/// and checks this against the file under the cursor, so a cursor that moved on never shows
/// the last file's owner against the new file's name.</param>
/// <param name="Type">The type letter <c>ls</c> starts the mode with: <c>-</c> file,
/// <c>d</c> folder, <c>l</c> link, <c>c</c>/<c>b</c> device, <c>p</c> pipe, <c>s</c> socket.</param>
/// <param name="Mode">The permission bits, setuid, setgid and sticky included.</param>
/// <param name="Owner">The owner's user name, or the number when no user has it.</param>
/// <param name="Group">The group's name, or the number when no group has it.</param>
/// <param name="LinkTarget">What a link points at, as it is stored: possibly relative,
/// possibly to nothing. Null for anything that is not a link.</param>
internal sealed record UnixFileInfo(
    string Path, char Type, UnixFileMode Mode, string Owner, string Group, string? LinkTarget)
{
    /// <summary><c>-rwxr-xr-x · 755</c>: the form everyone reads, then the one <c>chmod</c> takes.</summary>
    public string ModeLabel => UnixPermissions.Symbolic(Type, Mode) + " · " + UnixPermissions.Octal(Mode);

    /// <summary><c>user:group</c>, the way <c>chown</c> takes them.</summary>
    public string OwnerLabel => Owner + ":" + Group;
}

/// <summary>Reads <see cref="UnixFileInfo"/> on Linux, through <c>statx</c> and the name
/// service. Everything here may block (a hung network mount, a directory server behind the
/// name lookup), so it is for a background thread, never the UI's.</summary>
internal static partial class UnixPermissions
{
    public static bool IsSupported => OperatingSystem.IsLinux();

    /// <summary>The file's mode, owner and link target, or null when it can't be read:
    /// gone, not a local path, or not on Linux. Never throws. A link is described itself,
    /// not the file it points at, the way <c>ls -l</c> does it.</summary>
    public static UnixFileInfo? Read(string path)
    {
        if (!IsSupported) return null;
        try
        {
            if (Stat(path) is not { } st) return null;
            var (mode, uid, gid) = st;
            char type = TypeLetter(mode);
            string? target = null;
            if (type == 'l')
            {
                try { target = new FileInfo(path).LinkTarget; }
                catch { /* unreadable link: show it without a target */ }
            }
            return new UnixFileInfo(path, type, (UnixFileMode)(mode & 0xFFF),
                UserName(uid), GroupName(gid), target);
        }
        catch { return null; }   // no libc statx (glibc before 2.28): leave the rows out
    }

    /// <summary><c>ls</c>'s ten letters. The execute slot carries the special bits:
    /// <c>s</c> for setuid/setgid with execute and <c>S</c> without, <c>t</c>/<c>T</c> the same
    /// for sticky, so a setuid bit on a file nobody can run still shows.</summary>
    public static string Symbolic(char type, UnixFileMode m)
    {
        Span<char> s = stackalloc char[10];
        s[0] = type;
        s[1] = Has(m, UnixFileMode.UserRead, 'r');
        s[2] = Has(m, UnixFileMode.UserWrite, 'w');
        s[3] = Exec(m, UnixFileMode.UserExecute, UnixFileMode.SetUser, 's');
        s[4] = Has(m, UnixFileMode.GroupRead, 'r');
        s[5] = Has(m, UnixFileMode.GroupWrite, 'w');
        s[6] = Exec(m, UnixFileMode.GroupExecute, UnixFileMode.SetGroup, 's');
        s[7] = Has(m, UnixFileMode.OtherRead, 'r');
        s[8] = Has(m, UnixFileMode.OtherWrite, 'w');
        s[9] = Exec(m, UnixFileMode.OtherExecute, UnixFileMode.StickyBit, 't');
        return new string(s);

        static char Has(UnixFileMode m, UnixFileMode bit, char c) => (m & bit) != 0 ? c : '-';
        static char Exec(UnixFileMode m, UnixFileMode x, UnixFileMode special, char c) =>
            (m & special) == 0 ? Has(m, x, 'x')
            : (m & x) != 0 ? c : char.ToUpperInvariant(c);
    }

    /// <summary>The mode as <c>chmod</c> takes it: three digits, or four when setuid,
    /// setgid or sticky is set (<c>1777</c> for <c>/tmp</c>).</summary>
    public static string Octal(UnixFileMode m)
    {
        int bits = (int)m & 0xFFF;
        return Convert.ToString(bits, 8).PadLeft(bits > 0x1FF ? 4 : 3, '0');
    }

    /// <summary>The letter for the file-type bits of <c>st_mode</c>.</summary>
    internal static char TypeLetter(int mode) => (mode & 0xF000) switch
    {
        0x4000 => 'd',
        0xA000 => 'l',
        0x2000 => 'c',
        0x6000 => 'b',
        0x1000 => 'p',
        0xC000 => 's',
        _ => '-',
    };

    // ── Changing ─────────────────────────────────────────────────────────
    /// <summary>Applies <paramref name="change"/> to each path and, when it says so, to
    /// everything inside the folders among them. Links are never followed: a link's own
    /// permissions mean nothing on Linux, so it is only ever given a new owner or group, and a
    /// link to a folder is not walked into. Blocking (a big tree, a slow mount): for a
    /// background thread.
    ///
    /// <para><b>By descriptor, not by name.</b> This runs as root when the user retries a
    /// refused change, possibly over a tree other users can write to. Looking a name up, then
    /// changing that name, leaves a gap in which someone can swap the entry for a link to
    /// <c>/etc/shadow</c>, and root would change that instead. So each entry is opened once,
    /// <c>O_PATH | O_NOFOLLOW</c> relative to its folder's descriptor (a link opens as itself),
    /// and everything after goes to that descriptor: its type and mode from <c>statx</c> on it,
    /// the mode through <c>/proc/self/fd</c> (how glibc does <c>fchmodat</c> without following),
    /// the owner through <c>fchownat</c> with <c>AT_EMPTY_PATH</c>, a folder's entries listed
    /// through it. What remains is a hard link planted to someone else's file, which the
    /// kernel's <c>protected_hardlinks</c> (on by default) refuses to let anyone make.</para></summary>
    public static PermissionOutcome Apply(IEnumerable<string> paths, PermissionChange change)
    {
        var outcome = new PermissionOutcome();
        foreach (var path in paths)
        {
            int fd = OpenNoFollow(AtFdCwd, path);
            if (fd < 0) { Failed(outcome, path); continue; }
            try { Walk(fd, path, change, inside: false, outcome); }
            finally { close(fd); }
        }
        return outcome;
    }

    private static void Walk(int fd, string path, PermissionChange change, bool inside, PermissionOutcome outcome)
    {
        if (FStat(fd) is not { } s) { Failed(outcome, path); return; }

        char type = TypeLetter(s.Mode);
        if (type != 'd' || !change.Recursive) { ApplyOne(fd, path, s, type, change, inside, outcome); return; }

        // A folder whose new mode shuts this user out is changed after what is inside it, or
        // the walk would lock itself out halfway; any other folder first, so one this user can't
        // yet enter is opened before the walk goes in.
        var old = (UnixFileMode)(s.Mode & 0xFFF);
        var lost = old & ~change.ModeFor(old, isDir: true, inside);
        bool locksOut = (lost & (UnixFileMode.UserRead | UnixFileMode.UserExecute)) != 0;
        if (!locksOut) ApplyOne(fd, path, s, type, change, inside, outcome);
        List<string> names = [];
        try
        {
            // Listed through the descriptor, so it is this folder's entries whatever its name
            // now leads to; read whole before going in, so one level holds one handle at a time.
            foreach (var entry in Directory.EnumerateFileSystemEntries(FdPath(fd)))
                names.Add(Path.GetFileName(entry));
        }
        catch (UnauthorizedAccessException) { outcome.Fail(path, "can't look inside it: permission denied", denied: true); }
        catch (Exception ex) when (ex is IOException) { outcome.Fail(path, "can't look inside it: " + ex.Message, denied: false); }
        foreach (var name in names)
        {
            var childPath = Path.Combine(path, name);
            int child = OpenNoFollow(fd, name);
            if (child < 0) { Failed(outcome, childPath); continue; }
            try { Walk(child, childPath, change, inside: true, outcome); }
            finally { close(child); }
        }
        if (locksOut) ApplyOne(fd, path, s, type, change, inside, outcome);
    }

    private static void ApplyOne(int fd, string path, (int Mode, uint Uid, uint Gid) s, char type,
        PermissionChange change, bool inside, PermissionOutcome outcome)
    {
        bool changed = false;
        if (type != 'l')
        {
            var old = (UnixFileMode)(s.Mode & 0xFFF);
            var mode = change.ModeFor(old, type == 'd', inside);
            if (mode != old)
            {
                // fchmod refuses an O_PATH descriptor; its /proc link reaches the same inode.
                if (chmod(FdPath(fd), (uint)mode) != 0) { Failed(outcome, path); return; }
                changed = true;
            }
        }
        uint uid = change.Uid ?? s.Uid, gid = change.Gid ?? s.Gid;
        if (uid != s.Uid || gid != s.Gid)
        {
            // The descriptor's own inode: a link is given to the new owner itself.
            if (fchownat(fd, "", change.Uid ?? uint.MaxValue, change.Gid ?? uint.MaxValue, AtEmptyPath) != 0)
            { Failed(outcome, path); return; }
            changed = true;
        }
        if (changed) outcome.Changed++;
    }

    private static void Failed(PermissionOutcome outcome, string path)
    {
        int errno = Marshal.GetLastPInvokeError();
        outcome.Fail(path, Error(errno), Denied(errno));
    }

    private static string FdPath(int fd) =>
        "/proc/self/fd/" + fd.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // O_NOFOLLOW is one of the flags whose value differs by architecture: 0400000 on most
    // (x64, RISC-V), 0100000 on ARM. O_PATH and O_CLOEXEC are the same everywhere.
    private const int OPath = 0x200000, OCloexec = 0x80000;
    private static readonly int ONoFollow =
        RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm ? 0x8000 : 0x20000;
    private const int AtEmptyPath = 0x1000;

    private static int OpenNoFollow(int dirfd, string name) =>
        openat(dirfd, name, OPath | ONoFollow | OCloexec, 0);

    private static bool Denied(int errno) => errno is 1 or 13;   // EPERM, EACCES

    private static string Error(int errno) => errno switch
    {
        1 => "operation not permitted",
        13 => "permission denied",
        2 => "it is not there any more",
        30 => "the file system is read-only",
        _ => Marshal.GetPInvokeErrorMessage(errno),
    };

    /// <summary>The user with this name (or number), or null when there is none.</summary>
    public static uint? UserId(string name) => IdOf(name, user: true);

    /// <summary>The group with this name (or number), or null when there is none.</summary>
    public static uint? GroupId(string name) => IdOf(name, user: false);

    /// <summary>The names of the groups this user is in, their primary group first: the
    /// groups a file they own can be given without root.</summary>
    public static IReadOnlyList<string> OwnGroups()
    {
        if (!IsSupported) return [];
        try
        {
            int n = getgroups(0, null);
            var ids = new uint[Math.Max(n, 0)];
            n = getgroups(ids.Length, ids);
            uint primary = getgid();
            return ids.Take(Math.Max(n, 0)).Prepend(primary).Distinct()
                .Select(GroupName).ToList();
        }
        catch { return []; }
    }

    private static unsafe uint? IdOf(string name, bool user)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        if (uint.TryParse(name, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var number)) return number;
        if (!IsSupported) return null;
        const int ERANGE = 34;
        // struct passwd and struct group both hold their id right after two pointers (name,
        // password): offset 16 on every 64-bit Linux, glibc or musl.
        const int IdOffset = 16;
        byte* record = stackalloc byte[128];
        for (int size = 1024; size <= 1 << 20; size *= 2)
        {
            var strings = new byte[size];
            fixed (byte* text = strings)
            {
                IntPtr result;
                int err = user
                    ? getpwnam_r(name, record, text, (nuint)size, &result)
                    : getgrnam_r(name, record, text, (nuint)size, &result);
                if (err == ERANGE) continue;
                if (err != 0 || result == IntPtr.Zero) return null;
                return *(uint*)(record + IdOffset);
            }
        }
        return null;
    }

    // ── statx ────────────────────────────────────────────────────────────
    // statx rather than stat: struct stat is laid out differently on every architecture,
    // while struct statx is the same everywhere, so these offsets hold on x64 and arm64.
    private const int AtFdCwd = -100;
    private const int AtSymlinkNoFollow = 0x100;
    private const int AtNoAutomount = 0x800;   // looking must not mount an autofs share
    private const uint StatxType = 0x1, StatxMode = 0x2, StatxUid = 0x8, StatxGid = 0x10;
    private const int StatxSize = 256;
    private const int UidOffset = 20, GidOffset = 24, ModeOffset = 28;

    private static unsafe (int Mode, uint Uid, uint Gid)? Stat(string path)
    {
        byte* buf = stackalloc byte[StatxSize];
        if (statx(AtFdCwd, path, AtSymlinkNoFollow | AtNoAutomount,
                StatxType | StatxMode | StatxUid | StatxGid, buf) != 0)
            return null;
        return (*(ushort*)(buf + ModeOffset), *(uint*)(buf + UidOffset), *(uint*)(buf + GidOffset));
    }

    /// <summary><see cref="Stat"/> of what a descriptor holds, the link itself for a link.</summary>
    private static unsafe (int Mode, uint Uid, uint Gid)? FStat(int fd)
    {
        byte* buf = stackalloc byte[StatxSize];
        if (statx(fd, "", AtEmptyPath | AtSymlinkNoFollow | AtNoAutomount,
                StatxType | StatxMode | StatxUid | StatxGid, buf) != 0)
            return null;
        return (*(ushort*)(buf + ModeOffset), *(uint*)(buf + UidOffset), *(uint*)(buf + GidOffset));
    }

    // ── Names ────────────────────────────────────────────────────────────
    // A folder of a thousand files has one or two owners, and asking the name service can
    // mean asking a directory server, so each id is looked up once per run. An id with no
    // name is remembered as its number, as ls shows it.
    private static readonly ConcurrentDictionary<uint, string> Users = new();
    private static readonly ConcurrentDictionary<uint, string> Groups = new();

    private static string UserName(uint uid) => Users.GetOrAdd(uid, id => LookUp(id, user: true));
    private static string GroupName(uint gid) => Groups.GetOrAdd(gid, id => LookUp(id, user: false));

    /// <summary>getpwuid_r / getgrgid_r. Only the name is read, and it is the first field
    /// of both <c>struct passwd</c> and <c>struct group</c>, so no other part of their
    /// layout matters. ERANGE means the strings didn't fit the buffer; it doubles and asks again.</summary>
    private static unsafe string LookUp(uint id, bool user)
    {
        const int ERANGE = 34;
        byte* record = stackalloc byte[128];   // struct passwd is 48 bytes on 64-bit glibc
        for (int size = 1024; size <= 1 << 20; size *= 2)
        {
            var strings = new byte[size];
            fixed (byte* text = strings)
            {
                IntPtr result;
                int err = user
                    ? getpwuid_r(id, record, text, (nuint)size, &result)
                    : getgrgid_r(id, record, text, (nuint)size, &result);
                if (err == ERANGE) continue;
                if (err != 0 || result == IntPtr.Zero) break;
                if (Marshal.PtrToStringUTF8(*(IntPtr*)record) is { Length: > 0 } name) return name;
                break;
            }
        }
        return id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int statx(int dirfd, string path, int flags, uint mask, byte* buf);

    [LibraryImport("libc")]
    private static unsafe partial int getpwuid_r(uint uid, byte* pwd, byte* buf, nuint buflen, IntPtr* result);

    [LibraryImport("libc")]
    private static unsafe partial int getgrgid_r(uint gid, byte* grp, byte* buf, nuint buflen, IntPtr* result);

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int getpwnam_r(string name, byte* pwd, byte* buf, nuint buflen, IntPtr* result);

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int getgrnam_r(string name, byte* grp, byte* buf, nuint buflen, IntPtr* result);

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int chmod(string path, uint mode);

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int fchownat(int dirfd, string path, uint owner, uint group, int flags);

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int openat(int dirfd, string path, int flags, uint mode);

    [LibraryImport("libc")]
    private static partial int close(int fd);

    [LibraryImport("libc")]
    private static partial int getgroups(int size, uint[]? list);

    [LibraryImport("libc")]
    private static partial uint getgid();
}

/// <summary>What to change about a set of files: permission bits to turn on, bits to turn off,
/// and a new owner or group. Only the bits the user changed are named, so each file keeps the
/// rest of its own mode: marking three files of different modes and taking away "others: write"
/// takes away just that.</summary>
/// <param name="Recursive">Whether folders have everything inside them changed too.</param>
internal sealed record PermissionChange(
    UnixFileMode Set, UnixFileMode Clear, uint? Uid = null, uint? Gid = null, bool Recursive = false)
{
    private const UnixFileMode AnyExecute =
        UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    public bool IsEmpty => Set == 0 && Clear == 0 && Uid is null && Gid is null;

    /// <summary>The mode a file whose mode is <paramref name="old"/> gets. Inside a folder being
    /// changed (<paramref name="inside"/>), execute is added only to folders and to files someone
    /// can already run: chmod's <c>X</c>. Otherwise giving a folder's group "execute", so it can
    /// be entered, would make every document in it a program.</summary>
    public UnixFileMode ModeFor(UnixFileMode old, bool isDir, bool inside)
    {
        var set = Set;
        if (inside && !isDir && (old & AnyExecute) == 0) set &= ~AnyExecute;
        return (old & ~Clear) | set;
    }
}

/// <summary>How a <see cref="PermissionChange"/> went: how many files it changed, and each one
/// it couldn't, with whether that was for want of rights (which root would have).</summary>
internal sealed class PermissionOutcome
{
    public int Changed;
    public readonly List<(string Path, string Error, bool Denied)> Failures = [];

    public bool AnyDenied => Failures.Any(f => f.Denied);

    public void Fail(string path, string error, bool denied) => Failures.Add((path, error, denied));
}
