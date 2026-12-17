using Meridian.Core;
using Xunit;

namespace Meridian.Tests;

/// <summary>The freedesktop.org trash, pointed at a temp folder: it runs the same on every OS
/// (the Windows Recycle Bin is the shell's, and a test would fill the real one).</summary>
public class TrashTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("meridian-trash-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Make(string relative, string content = "x")
    {
        var path = Path.Combine(_dir, "collection", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void AFileMovesToFilesWithATrashinfoSayingWhereItCameFrom()
    {
        var trash = new FreedesktopTrash(Path.Combine(_dir, "Trash"));
        var path = Make("get charge.req", "GET /x\n");

        Assert.Equal("Trash", trash.Name);
        Assert.Null(trash.Delete(path));

        Assert.False(File.Exists(path));
        Assert.Equal("GET /x\n", File.ReadAllText(Path.Combine(_dir, "Trash", "files", "get charge.req")));
        var info = File.ReadAllText(Path.Combine(_dir, "Trash", "info", "get charge.req.trashinfo"));
        Assert.StartsWith("[Trash Info]\nPath=", info);
        Assert.Contains("get%20charge.req\n", info);   // escaped as a URL path
        Assert.Matches(@"\nDeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\n$", info);
    }

    [Fact]
    public void ASecondFileOfTheSameNameGetsANameOfItsOwn_AndAFolderGoesWhole()
    {
        var trash = new FreedesktopTrash(Path.Combine(_dir, "Trash"));
        Assert.Null(trash.Delete(Make("a/health.req", "one")));
        Assert.Null(trash.Delete(Make("b/health.req", "two")));
        Make("orders/_folder.req");
        Make("orders/list.req");
        Assert.Null(trash.Delete(Path.Combine(_dir, "collection", "orders")));

        var files = Path.Combine(_dir, "Trash", "files");
        Assert.Equal("one", File.ReadAllText(Path.Combine(files, "health.req")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(files, "health.2.req")));
        Assert.True(File.Exists(Path.Combine(_dir, "Trash", "info", "health.2.req.trashinfo")));
        Assert.True(File.Exists(Path.Combine(files, "orders", "_folder.req")));
        Assert.True(File.Exists(Path.Combine(_dir, "Trash", "info", "orders.trashinfo")));
        Assert.False(Directory.Exists(Path.Combine(_dir, "collection", "orders")));
    }

    [Fact]
    public void APathThatIsGoneIsRefusedAndLeavesNoTrashinfo()
    {
        var trash = new FreedesktopTrash(Path.Combine(_dir, "Trash"));
        Assert.NotNull(trash.Delete(Path.Combine(_dir, "collection", "nothing.req")));
        Assert.False(Directory.Exists(Path.Combine(_dir, "Trash", "info"))
            && Directory.EnumerateFiles(Path.Combine(_dir, "Trash", "info")).Any());
    }

    [Fact]
    public void TheDeletionDateHasColonsInACultureWhoseTimeSeparatorIsNot()
    {
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var dotted = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            dotted.DateTimeFormat.TimeSeparator = ".";
            System.Globalization.CultureInfo.CurrentCulture = dotted;
            Assert.Null(new FreedesktopTrash(Path.Combine(_dir, "Trash")).Delete(Make("a.req")));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }

        Assert.Matches(@"\nDeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\n$",
            File.ReadAllText(Path.Combine(_dir, "Trash", "info", "a.req.trashinfo")));
    }

    /// <summary>A file on another file system than the trash is refused, not copied over: the
    /// refusal is what makes the app offer to delete it for good. File.Move copied it instead.</summary>
    [CrossMountFact]
    public void AFileOnAnotherFileSystemIsRefused_NotCopiedIntoTheTrash()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine("/dev/shm", "meridian-trash-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var path = Path.Combine(elsewhere, "big.req");
            File.WriteAllText(path, "GET /x\n");

            var refused = new FreedesktopTrash(Path.Combine(_dir, "Trash")).Delete(path);

            Assert.NotNull(refused);
            Assert.Equal("GET /x\n", File.ReadAllText(path));
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_dir, "Trash", "files")));
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_dir, "Trash", "info")));
        }
        finally { Directory.Delete(elsewhere, recursive: true); }
    }

    [Fact]
    public void WithoutABinADeleteIsPermanent()
    {
        var trash = new NoTrash();
        var path = Make("x.req");
        Assert.Null(trash.Name);
        Assert.Null(trash.Delete(path));
        Assert.False(File.Exists(path));
    }
}

/// <summary>Runs where a rename from <c>/dev/shm</c> to the temp folder crosses file systems — found
/// out by trying one, since that refusal is the thing under test. A tmpfs of its own on Fedora and on
/// the Ubuntu CI runners; skipped elsewhere, with the reason.</summary>
public sealed class CrossMountFactAttribute : FactAttribute
{
    public CrossMountFactAttribute()
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/dev/shm")) { Skip = "needs Linux's /dev/shm"; return; }
        string probe = Path.Combine("/dev/shm", "meridian-probe-" + Guid.NewGuid().ToString("N"));
        string target = Path.Combine(Path.GetTempPath(), Path.GetFileName(probe));
        try
        {
            File.WriteAllText(probe, "");
            Directory.Move(probe, target);
            File.Delete(target);
            Skip = "/dev/shm and the temp folder are on one file system here";
        }
        catch (IOException e) when (e.HResult == 18) { /* EXDEV: the case under test */ }
        catch (Exception e) { Skip = "can't write to /dev/shm: " + e.Message; }
        finally { try { File.Delete(probe); } catch { } }
    }
}
