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

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int statx(int dirfd, string path, int flags, uint mask, byte* buf);

    [LibraryImport("libc")]
    private static unsafe partial int getpwuid_r(uint uid, byte* pwd, byte* buf, nuint buflen, IntPtr* result);

    [LibraryImport("libc")]
    private static unsafe partial int getgrgid_r(uint gid, byte* grp, byte* buf, nuint buflen, IntPtr* result);
}
