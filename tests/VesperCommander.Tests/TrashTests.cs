using System.Globalization;
using System.Reflection;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// Delete with "Delete to Trash" on. On Linux this used to be a permanent, recursive delete behind
/// a confirmation that said "Items are sent to the Recycle Bin". It now goes to the freedesktop.org
/// Trash — the one GNOME Files and Dolphin restore from — and the confirmation says what happens.
///
/// <para>Every test points the home trash at a scratch folder, so none of them can put anything in
/// the developer's own Trash.</para>
/// </summary>
public sealed class TrashTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vesper-trash-").FullName;
    private string HomeTrash => Path.Combine(_root, "Trash");
    private string Files => Path.Combine(HomeTrash, "files");
    private string Info => Path.Combine(HomeTrash, "info");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best-effort temp cleanup */ }
    }

    private FreedesktopTrash NewTrash(string? mountInfo = null) =>
        new(HomeTrash, 1000, () => mountInfo ?? File.ReadAllText("/proc/self/mountinfo"));

    private string Make(string relative, string content = "x")
    {
        var path = Path.Combine(_root, "work", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [LinuxFact("the freedesktop.org Trash")]
    public void AFileMovesToFiles_WithATrashinfoSayingWhereItCameFromAndWhen()
    {
        var path = Make("quarterly report.pdf", "numbers");
        var before = DateTime.Now.AddSeconds(-1);

        NewTrash().Trash(path);

        Assert.False(File.Exists(path));
        Assert.Equal("numbers", File.ReadAllText(Path.Combine(Files, "quarterly report.pdf")));
        var info = File.ReadAllText(Path.Combine(Info, "quarterly report.pdf.trashinfo"));
        var lines = info.Split('\n');
        Assert.Equal("[Trash Info]", lines[0]);
        // Absolute, URL-escaped, with the temp folder's symlinks (if any) resolved.
        Assert.StartsWith("Path=/", lines[1]);
        Assert.EndsWith("/work/quarterly%20report.pdf", lines[1]);
        // Local time, no zone, and always with colons whatever the culture.
        Assert.Matches(@"^DeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d$", lines[2]);
        var when = DateTime.ParseExact(lines[2]["DeletionDate=".Length..], "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        Assert.InRange(when, before, DateTime.Now.AddSeconds(1));
    }

    [LinuxFact("the freedesktop.org Trash")]
    public void TheDateIsWrittenTheSameInACultureWhoseTimeSeparatorIsNotAColon()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            var dotted = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            dotted.DateTimeFormat.TimeSeparator = ".";
            CultureInfo.CurrentCulture = dotted;
            NewTrash().Trash(Make("a.txt"));
        }
        finally { CultureInfo.CurrentCulture = saved; }

        Assert.Matches(@"\nDeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\n$", File.ReadAllText(Path.Combine(Info, "a.txt.trashinfo")));
    }

    [LinuxFact("the freedesktop.org Trash")]
    public void ASecondItemOfTheSameNameGetsANameOfItsOwn_AndAFolderGoesWhole()
    {
        var trash = NewTrash();
        trash.Trash(Make("a/notes.txt", "one"));
        trash.Trash(Make("b/notes.txt", "two"));
        Make("project/src/main.c", "int main;");
        trash.Trash(Path.Combine(_root, "work", "project"));

        Assert.Equal("one", File.ReadAllText(Path.Combine(Files, "notes.txt")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(Files, "notes.2.txt")));
        Assert.True(File.Exists(Path.Combine(Info, "notes.2.txt.trashinfo")));
        Assert.Equal("int main;", File.ReadAllText(Path.Combine(Files, "project", "src", "main.c")));
        Assert.True(File.Exists(Path.Combine(Info, "project.trashinfo")));
        Assert.False(Directory.Exists(Path.Combine(_root, "work", "project")));
    }

    [LinuxFact("the freedesktop.org Trash")]
    public void AnOrphanInFilesIsNeverOverwritten()
    {
        // A file in files/ without its .trashinfo — left by a crashed file manager, say. rename(2)
        // would replace it without a word; the name must be skipped instead.
        Directory.CreateDirectory(Files);
        File.WriteAllText(Path.Combine(Files, "data.csv"), "orphan");

        NewTrash().Trash(Make("data.csv", "new"));

        Assert.Equal("orphan", File.ReadAllText(Path.Combine(Files, "data.csv")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Files, "data.2.csv")));
    }

    [LinuxFact("the freedesktop.org Trash")]
    public void ASymlinkIsTrashedAsTheLink_NotWhatItPointsAt()
    {
        var target = Make("real.txt", "keep me");
        var link = Path.Combine(_root, "work", "link.txt");
        File.CreateSymbolicLink(link, target);

        NewTrash().Trash(link);

        Assert.Equal("keep me", File.ReadAllText(target));
        Assert.NotNull(new FileInfo(Path.Combine(Files, "link.txt")).LinkTarget);
    }

    [LinuxFact("the freedesktop.org Trash")]
    public void APathThatIsGoneIsRefused_AndLeavesNoTrashinfo()
    {
        Assert.Throws<FileNotFoundException>(() => NewTrash().Trash(Path.Combine(_root, "work", "nothing.txt")));
        Assert.False(Directory.Exists(Info) && Directory.EnumerateFiles(Info).Any());
    }

    [LinuxFact("the freedesktop.org Trash")]
    public void TheTrashItselfAndWhatHoldsItAreRefused()
    {
        var trash = NewTrash();
        trash.Trash(Make("x.txt"));
        Assert.Throws<IOException>(() => trash.Trash(Path.Combine(Files, "x.txt")));
        Assert.Throws<IOException>(() => trash.Trash(HomeTrash));
        Assert.Throws<IOException>(() => trash.Trash(_root));      // the folder the Trash is in
        Assert.True(File.Exists(Path.Combine(Files, "x.txt")));
    }

    [Fact]
    public void ALongNameIsShortenedSoItsTrashinfoStillFitsAFileName()
    {
        string name = new string('é', 200) + ".tar.gz";                // 400+ bytes of UTF-8
        string first = FreedesktopTrash.Candidate(name, isDir: false, 1);
        string tenth = FreedesktopTrash.Candidate(name, isDir: false, 10);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(first + ".trashinfo") <= 255);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(tenth + ".trashinfo") <= 255);
        Assert.EndsWith(".gz", first);
        Assert.EndsWith(".10.gz", tenth);

        Assert.Equal(".bashrc", FreedesktopTrash.Candidate(".bashrc", isDir: false, 1));
        Assert.Equal(".bashrc.2", FreedesktopTrash.Candidate(".bashrc", isDir: false, 2));
        Assert.Equal("photos.2023.2", FreedesktopTrash.Candidate("photos.2023", isDir: true, 2));
    }

    [Fact]
    public void TheMountPointIsTheLongestOneThatHoldsThePath()
    {
        const string mountInfo =
            "22 1 0:21 / / rw,relatime shared:1 - btrfs /dev/nvme0n1p3 rw\n"
            + "40 22 0:21 /home /home rw,relatime shared:2 - btrfs /dev/nvme0n1p3 rw\n"
            + "41 22 8:17 / /run/media/me/My\\040Disk rw - vfat /dev/sdb1 rw\n"
            + "42 22 8:33 / /mnt/data rw - ext4 /dev/sdc1 rw\n";

        Assert.Equal("/home", FreedesktopTrash.MountPointOf("/home/me/a.txt", mountInfo));
        Assert.Equal("/", FreedesktopTrash.MountPointOf("/opt/thing", mountInfo));
        Assert.Equal("/run/media/me/My Disk", FreedesktopTrash.MountPointOf("/run/media/me/My Disk/x", mountInfo));
        Assert.Equal("/mnt/data", FreedesktopTrash.MountPointOf("/mnt/data", mountInfo));
        // A sibling whose name merely starts the same is not inside it.
        Assert.Equal("/", FreedesktopTrash.MountPointOf("/mnt/data2/x", mountInfo));
        Assert.Null(FreedesktopTrash.MountPointOf("/x", null));
    }

    [LinuxFact("Unix file modes")]
    public void OnAnotherVolume_ThePerUserTrashIsMadePrivate()
    {
        var topdir = Directory.CreateDirectory(Path.Combine(_root, "volume")).FullName;

        var dir = NewTrash().TopdirTrash(topdir);

        Assert.Equal(Path.Combine(topdir, ".Trash-1000"), dir);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(dir!));
    }

    [LinuxFact("Unix file modes")]
    public void OnAnotherVolume_ASharedTrashIsUsedOnlyWhenItIsSticky()
    {
        var topdir = Directory.CreateDirectory(Path.Combine(_root, "volume")).FullName;
        var shared = Directory.CreateDirectory(Path.Combine(topdir, ".Trash")).FullName;

        // Not sticky: anyone could have made it, so it is passed over.
        File.SetUnixFileMode(shared, (UnixFileMode)0b111_111_111);
        Assert.Equal(Path.Combine(topdir, ".Trash-1000"), NewTrash().TopdirTrash(topdir));

        File.SetUnixFileMode(shared, (UnixFileMode)0b111_111_111 | UnixFileMode.StickyBit);
        Assert.Equal(Path.Combine(shared, "1000"), NewTrash().TopdirTrash(topdir));
    }

    [LinuxFact("Unix symlinks")]
    public void OnAnotherVolume_APlantedSymlinkIsNotATrash()
    {
        var topdir = Directory.CreateDirectory(Path.Combine(_root, "volume")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(_root, "attacker")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(topdir, ".Trash-1000"), elsewhere);

        Assert.Null(NewTrash().TopdirTrash(topdir));
    }

    /// <summary>The real thing: a file on another mount than the home trash is renamed into the
    /// trash at the top of its own mount, never copied across. Needs two mounts the test can write
    /// to; /dev/shm is a tmpfs of its own on Fedora and on the Ubuntu CI runners.</summary>
    [CrossMountFact]
    public void AFileOnAnotherMountGoesToThatMountsTrash_WithAPathRelativeToIt()
    {
        string shm = "/dev/shm";
        string uid = CrossMountFactAttribute.Uid();
        string volumeTrash = Path.Combine(shm, ".Trash-" + uid);
        bool hadTrash = Directory.Exists(volumeTrash);
        var dir = Directory.CreateTempSubdirectory("vesper-trash-xdev-").FullName;   // under /tmp, a mount of its own here
        var work = Directory.CreateDirectory(Path.Combine(shm, "vesper-trash-" + Guid.NewGuid().ToString("N"))).FullName;
        string? trashedName = null;
        try
        {
            var path = Path.Combine(work, "big file.bin");
            File.WriteAllText(path, "payload");
            var trash = new FreedesktopTrash(Path.Combine(dir, "Trash"), uint.Parse(uid, CultureInfo.InvariantCulture),
                () => File.ReadAllText("/proc/self/mountinfo"));

            trash.Trash(path);

            Assert.False(File.Exists(path));
            Assert.False(Directory.Exists(Path.Combine(dir, "Trash", "files"))
                && Directory.EnumerateFileSystemEntries(Path.Combine(dir, "Trash", "files")).Any());   // not copied home
            var info = Directory.EnumerateFiles(Path.Combine(volumeTrash, "info"))
                .Single(f => File.ReadAllText(f).Contains("Path=" + Path.GetFileName(work) + "/big%20file.bin\n"));
            trashedName = Path.GetFileName(info)[..^".trashinfo".Length];
            Assert.Equal("payload", File.ReadAllText(Path.Combine(volumeTrash, "files", trashedName)));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
            try { Directory.Delete(dir, true); } catch { }
            if (trashedName != null)
            {
                try { File.Delete(Path.Combine(volumeTrash, "files", trashedName)); } catch { }
                try { File.Delete(Path.Combine(volumeTrash, "info", trashedName + ".trashinfo")); } catch { }
            }
            if (!hadTrash) try { Directory.Delete(volumeTrash, true); } catch { }
        }
    }

    // ── What the app says and does ───────────────────────────────────────

    [LinuxFact("the freedesktop.org Trash")]
    public void TheConfirmationSaysTheTrash_AndTheDeleteGoesThere()
    {
        var savedXdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", _root);       // so the home trash is HomeTrash
        try
        {
            using var t = new DiffViewTests.Fixture();
            t.WriteLeft("draft.txt", "words");
            t.Open();
            t.Field<Settings>("_settings").Recycle = true;
            t.Field<Settings>("_settings").ConfirmDelete = true;

            t.PutCursorOn('L', "draft.txt");
            t.Invoke("StartDelete");
            Assert.EndsWith("\nItems are moved to the Trash.", ConfirmMessage(t));

            var entry = t.Rows('L').Single(e => e.Name == "draft.txt");
            t.Invoke("DoDelete", 'L', new List<FileEntry> { entry });

            Assert.False(File.Exists(Path.Combine(t.Left, "draft.txt")));
            Assert.Equal("words", File.ReadAllText(Path.Combine(Files, "draft.txt")));
        }
        finally { Environment.SetEnvironmentVariable("XDG_DATA_HOME", savedXdg); }
    }

    [Fact]
    public void WithTheOptionOff_TheConfirmationSaysPermanent()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("draft.txt", "words");
        t.Open();
        t.Field<Settings>("_settings").Recycle = false;
        t.Field<Settings>("_settings").ConfirmDelete = true;

        t.PutCursorOn('L', "draft.txt");
        t.Invoke("StartDelete");

        Assert.EndsWith("\nItems are permanently deleted.", ConfirmMessage(t));
        Assert.True(File.Exists(Path.Combine(t.Left, "draft.txt")));   // only asked, not done
    }

    [LinuxFact("pkexec runs the worker as root, with root's home")]
    public void TheElevatedWorkerRefusesToTrash_ForItWouldBeRootsTrash()
    {
        var doomed = Make("locked.txt");
        var jobPath = Path.Combine(_root, "job.json");
        File.WriteAllText(jobPath, System.Text.Json.JsonSerializer.Serialize(new ElevatedJob
        {
            Verb = "delete", Recycle = true,
            Items = [new ElevatedItem { Source = doomed }],
        }));

        Elevation.RunWorker(jobPath);

        var result = System.Text.Json.JsonSerializer.Deserialize<ElevatedResult>(File.ReadAllText(jobPath + ".result"))!;
        Assert.Equal(1, result.Failed);
        Assert.True(File.Exists(doomed));
    }

    private static string ConfirmMessage(DiffViewTests.Fixture t)
    {
        var confirm = t.Field<object?>("_confirm");
        Assert.NotNull(confirm);
        return (string)confirm!.GetType().GetProperty("Message", BindingFlags.Public | BindingFlags.Instance)!.GetValue(confirm)!;
    }
}

/// <summary>Runs where <c>/dev/shm</c> is writable and on another mount than the temp folder, so a
/// rename between them really does fail with EXDEV.</summary>
public sealed class CrossMountFactAttribute : FactAttribute
{
    public CrossMountFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) { Skip = "Linux-only: mounts and the freedesktop.org Trash"; return; }
        try
        {
            var mounts = File.ReadAllText("/proc/self/mountinfo");
            var tmp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('/');
            if (!Directory.Exists("/dev/shm")
                || FreedesktopTrash.MountPointOf("/dev/shm", mounts) == FreedesktopTrash.MountPointOf(tmp, mounts))
                Skip = "needs /dev/shm on another mount than the temp folder";
        }
        catch { Skip = "can't read the mount table"; }
    }

    /// <summary>This user's numeric id, as <c>id -u</c> prints it.</summary>
    public static string Uid()
    {
        // /proc/self/status: "Uid:\t<real>\t<effective>\t…"
        var line = File.ReadLines("/proc/self/status").First(l => l.StartsWith("Uid:", StringComparison.Ordinal));
        return line.Split('\t', StringSplitOptions.RemoveEmptyEntries)[1];
    }
}
