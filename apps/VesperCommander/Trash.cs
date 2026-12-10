using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace VesperCommander;

/// <summary>
/// The freedesktop.org trash (Trash spec 1.0): the bin GNOME Files, Dolphin and the other Linux
/// file managers show, and restore from. A trashed path is renamed into <c>files/</c> under a name
/// free there, and <c>info/&lt;name&gt;.trashinfo</c> records where it came from and when.
///
/// <para><b>Which trash.</b> The home trash (<c>$XDG_DATA_HOME/Trash</c>) when the path is on the
/// same file system; otherwise the trash at the top of the path's own mount — <c>$topdir/.Trash/$uid</c>
/// when the administrator made a shared <c>.Trash</c> (a directory, sticky, not a link), else
/// <c>$topdir/.Trash-$uid</c>, made on first use. Which file system a path is on is the kernel's call:
/// the home trash is tried first, and a rename that answers <c>EXDEV</c> sends the path to its mount's
/// trash. That gets btrfs subvolumes and bind mounts right, which comparing device numbers or paths
/// would not.</para>
///
/// <para><b>Never a copy.</b> Every move is a <c>rename(2)</c>, so trashing is instant and a file is never
/// half in the bin. <c>File.Move</c> is not used: on Unix it falls back to copy-and-delete across file
/// systems, which for a large file on a USB stick would quietly fill the home disk. When no trash on
/// the path's own file system can be used (a read-only mount, a root-owned one), the delete is refused
/// with a reason, and the path is left where it was.</para>
///
/// <para><b>Never over something.</b> A name is claimed by creating its <c>.trashinfo</c> exclusively, and
/// the move itself is <c>renameat2(RENAME_NOREPLACE)</c>: plain <c>rename</c> replaces an existing target,
/// so another program trashing a same-named file in between would otherwise be overwritten.</para>
/// </summary>
internal sealed partial class FreedesktopTrash
{
    private readonly string _homeTrash;
    private readonly uint _uid;
    private readonly Func<string?> _mountInfo;

    /// <param name="homeTrash">The home trash directory (holds <c>files/</c> and <c>info/</c>).</param>
    /// <param name="uid">The numeric user id that names this user's trash on other volumes.</param>
    /// <param name="mountInfo">The text of <c>/proc/self/mountinfo</c>, or null when unreadable.
    /// Read only when a path turns out to be on another file system than the home trash.</param>
    internal FreedesktopTrash(string homeTrash, uint uid, Func<string?> mountInfo)
    {
        _homeTrash = Path.GetFullPath(homeTrash).TrimEnd('/');
        _uid = uid;
        _mountInfo = mountInfo;
    }

    /// <summary>This user's trash: the home trash, real uid, the live mount table.</summary>
    public static FreedesktopTrash ForCurrentUser() => new(HomeTrashDir(), getuid(), ReadMountInfo);

    /// <summary><c>$XDG_DATA_HOME/Trash</c>, or <c>~/.local/share/Trash</c> when that is unset or
    /// relative (the XDG spec says a relative value is to be ignored).</summary>
    public static string HomeTrashDir()
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(dataHome) || !Path.IsPathRooted(dataHome))
            dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(dataHome, "Trash");
    }

    private static string? ReadMountInfo()
    {
        try { return File.ReadAllText("/proc/self/mountinfo"); }
        catch { return null; }
    }

    /// <summary>Move <paramref name="path"/> — a file, a folder with everything in it, or a symlink
    /// (the link, not what it points at) — to the trash. Throws on failure, with the path left where it
    /// was: <see cref="UnauthorizedAccessException"/> when the rights are lacking, otherwise an
    /// <see cref="IOException"/> whose HResult is the errno when there is one.</summary>
    public void Trash(string path)
    {
        string full = Path.GetFullPath(path).TrimEnd('/');
        if (full.Length == 0) throw new IOException("the root folder can't be moved to the Trash");
        string name = Path.GetFileName(full);
        // The parent made real, so the recorded origin is where the item actually lives (restore
        // goes back there) and the mount lookup compares like with like. The item itself is not
        // resolved: trashing a symlink trashes the link.
        string parent = RealPath(Path.GetDirectoryName(full)!);
        string original = parent == "/" ? "/" + name : parent + "/" + name;

        var info = new FileInfo(original);
        bool isLink = info.LinkTarget != null;
        bool isDir = !isLink && Directory.Exists(original);
        if (!isLink && !isDir && !info.Exists) throw new FileNotFoundException("it is not there any more", original);

        string homeTrash = Directory.Exists(_homeTrash) ? RealPath(_homeTrash) : _homeTrash;
        RefuseTrashItself(original, homeTrash);

        if (MoveInto(homeTrash, original, name, isDir, recordedPath: original)) return;

        // Another file system than the home trash: use the trash at the top of the path's own mount.
        string topdir = MountPointOf(parent, _mountInfo())
            ?? throw new IOException("it is on another drive, and which one couldn't be told");
        string trashDir = TopdirTrash(topdir)
            ?? throw new IOException($"the drive it is on ({topdir}) has no Trash this account can use");
        RefuseTrashItself(original, trashDir);

        // Relative to the top directory, as the spec has it for a trash there: the volume may be
        // mounted somewhere else next time.
        string relative = Path.GetRelativePath(topdir, original);
        if (!MoveInto(trashDir, original, name, isDir, recordedPath: relative))
            throw new IOException($"it couldn't be moved into the Trash on {topdir}");
    }

    private static void RefuseTrashItself(string original, string trashDir)
    {
        if (Within(original, trashDir)) throw new IOException("it is already in the Trash");
        if (Within(trashDir, original)) throw new IOException("the Trash itself is inside it");
    }

    /// <summary>Rename <paramref name="original"/> into <paramref name="trashDir"/>. True when it
    /// moved; false when the trash is on another file system than the item (<c>EXDEV</c>, the one
    /// failure the caller recovers from); throws on anything else.</summary>
    private static bool MoveInto(string trashDir, string original, string name, bool isDir, string recordedPath)
    {
        string files = Path.Combine(trashDir, "files"), info = Path.Combine(trashDir, "info");
        const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(files, Private);
        Directory.CreateDirectory(info, Private);

        byte[] record = Encoding.UTF8.GetBytes(
            "[Trash Info]\n"
            + "Path=" + EscapePath(recordedPath) + "\n"
            + "DeletionDate=" + DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "\n");

        for (int n = 1; n <= 10_000; n++)
        {
            string candidate = Candidate(name, isDir, n);
            string target = Path.Combine(files, candidate);
            if (Path.Exists(target) || new FileInfo(target).LinkTarget != null) continue;

            // Claim the name: CreateNew fails if a .trashinfo by that name is already there, which
            // is how two programs trashing a same-named file at once end up with a name each.
            string infoFile = Path.Combine(info, candidate + ".trashinfo");
            try
            {
                using var stream = new FileStream(infoFile, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                });
                stream.Write(record);
            }
            catch (IOException) when (File.Exists(infoFile)) { continue; }

            int errno = RenameNoReplace(original, target);
            if (errno == 0) return true;
            try { File.Delete(infoFile); } catch { /* an orphan .trashinfo is harmless; file managers skip it */ }
            if (errno == EEXIST) continue;       // taken between the check and the move
            if (errno == EXDEV) return false;
            throw ErrnoException(errno);
        }
        throw new IOException("the Trash has no free name left for it");
    }

    /// <summary>The trash to use on the volume mounted at <paramref name="topdir"/>, or null when
    /// there is none this account can use. A shared <c>$topdir/.Trash</c> counts only when it is a
    /// real directory with the sticky bit set (the spec's guard against another user planting it);
    /// the per-user directory must be ours, which a successful <c>chmod 700</c> proves — only the owner
    /// may change a directory's mode — and also restores the mode the spec asks for.</summary>
    internal string? TopdirTrash(string topdir)
    {
        string shared = Path.Combine(topdir, ".Trash");
        if (IsRealDirectory(shared) && File.GetUnixFileMode(shared).HasFlag(UnixFileMode.StickyBit)
            && OwnPrivateDirectory(Path.Combine(shared, _uid.ToString(CultureInfo.InvariantCulture))) is { } inShared)
            return inShared;
        return OwnPrivateDirectory(Path.Combine(topdir, ".Trash-" + _uid.ToString(CultureInfo.InvariantCulture)));
    }

    private static string? OwnPrivateDirectory(string dir)
    {
        try
        {
            if (!Path.Exists(dir) && new FileInfo(dir).LinkTarget == null)
                Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            if (!IsRealDirectory(dir)) return null;
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return dir;
        }
        catch { return null; }   // read-only, root-owned, someone else's: no trash here
    }

    private static bool IsRealDirectory(string path)
    {
        try { return Directory.Exists(path) && new DirectoryInfo(path).LinkTarget == null; }
        catch { return false; }
    }

    /// <summary>The mount point holding <paramref name="realPath"/> (already free of symlinks): the
    /// longest mount point in <paramref name="mountInfo"/> that is it or one of its ancestors.</summary>
    internal static string? MountPointOf(string realPath, string? mountInfo)
    {
        if (mountInfo == null) return null;
        string? best = null;
        foreach (var line in mountInfo.Split('\n'))
        {
            // id parent major:minor root MOUNT-POINT options ... — field 5, octal-escaped.
            var fields = line.Split(' ');
            if (fields.Length < 5) continue;
            string mp = UnescapeMountField(fields[4]);
            if (!Within(realPath, mp)) continue;
            if (best == null || mp.Length > best.Length) best = mp;
        }
        return best;
    }

    /// <summary>The kernel writes space, tab, newline and backslash in mountinfo as <c>\ooo</c>.</summary>
    private static string UnescapeMountField(string s)
    {
        if (!s.Contains('\\')) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 3 < s.Length
                && IsOctal(s[i + 1]) && IsOctal(s[i + 2]) && IsOctal(s[i + 3]))
            {
                sb.Append((char)((s[i + 1] - '0') * 64 + (s[i + 2] - '0') * 8 + (s[i + 3] - '0')));
                i += 3;
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();

        static bool IsOctal(char c) => c is >= '0' and <= '7';
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="dir"/> or inside it.</summary>
    private static bool Within(string path, string dir) =>
        dir == "/" || path == dir || path.StartsWith(dir + "/", StringComparison.Ordinal);

    /// <summary>The name to file the item under on the <paramref name="n"/>th try: the name itself,
    /// then <c>report.2.pdf</c>, <c>report.3.pdf</c>… The stem is shortened when needed so that
    /// <c>&lt;name&gt;.trashinfo</c> still fits in a file name (255 bytes on every Linux file system).</summary>
    internal static string Candidate(string name, bool isDir, int n)
    {
        string ext = isDir ? "" : Path.GetExtension(name);
        string stem = name[..^ext.Length];
        if (stem.Length == 0) { stem = name; ext = ""; }      // ".bashrc" is all stem, not all extension
        string suffix = n == 1 ? "" : "." + n.ToString(CultureInfo.InvariantCulture);
        int budget = 255 - ".trashinfo".Length - Encoding.UTF8.GetByteCount(suffix + ext);
        if (budget < 16) { stem = name; ext = ""; budget = 255 - ".trashinfo".Length - suffix.Length; }
        while (stem.Length > 1 && Encoding.UTF8.GetByteCount(stem) > budget)
            stem = stem[..^(stem.Length >= 2 && char.IsLowSurrogate(stem[^1]) ? 2 : 1)];
        return stem + suffix + ext;
    }

    /// <summary>The spec's <c>Path=</c> value: percent-escaped as a URL path is, slashes kept.</summary>
    internal static string EscapePath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    // ── libc ─────────────────────────────────────────────────────────────

    private const int EEXIST = 17, EXDEV = 18, EINVAL = 22, ENOSYS = 38;
    private const int AT_FDCWD = -100;
    private const uint RENAME_NOREPLACE = 1;

    /// <summary>Rename without replacing; 0 or the errno. Falls back to check-then-<c>rename</c>
    /// where the file system (or an old kernel or libc) can't do <c>RENAME_NOREPLACE</c>.</summary>
    private static int RenameNoReplace(string from, string to)
    {
        try
        {
            if (renameat2(AT_FDCWD, from, AT_FDCWD, to, RENAME_NOREPLACE) == 0) return 0;
            int errno = Marshal.GetLastPInvokeError();
            if (errno is not (EINVAL or ENOSYS)) return errno;
        }
        catch (EntryPointNotFoundException) { /* libc older than 2.28 */ }

        if (Path.Exists(to) || new FileInfo(to).LinkTarget != null) return EEXIST;
        return rename(from, to) == 0 ? 0 : Marshal.GetLastPInvokeError();
    }

    /// <summary><paramref name="path"/> with every symlink and <c>..</c> resolved.</summary>
    private static string RealPath(string path)
    {
        IntPtr resolved = realpath(path, IntPtr.Zero);
        if (resolved == IntPtr.Zero) throw ErrnoException(Marshal.GetLastPInvokeError());
        try { return Marshal.PtrToStringUTF8(resolved)!; }
        finally { free(resolved); }
    }

    /// <summary>The exception FileOps' error tagging understands: EACCES / EPERM as an access
    /// failure (it offers elevation), anything else as an IOException carrying the errno.</summary>
    private static Exception ErrnoException(int errno)
    {
        string message = Marshal.GetPInvokeErrorMessage(errno);
        return errno switch
        {
            1 or 13 => new UnauthorizedAccessException(message),          // EPERM, EACCES
            2 => new FileNotFoundException("it is not there any more"),   // ENOENT: gone, folder and all
            _ => new IOException(message, errno),
        };
    }

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int renameat2(int olddirfd, string oldpath, int newdirfd, string newpath, uint flags);

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int rename(string oldpath, string newpath);

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr realpath(string path, IntPtr resolved);

    [LibraryImport("libc")]
    private static partial void free(IntPtr ptr);

    [LibraryImport("libc")]
    private static partial uint getuid();
}
