using System.Diagnostics;
using HultUI.Core.Elements;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// The mode, owner and link target the preview shows on Linux in place of the Windows
/// attribute letters: how they are spelled, what <c>statx</c> reads for real files, and
/// that the preview puts them on screen.
/// </summary>
public class UnixPermissionsTests
{
    // ── Spelling: pure, so it runs everywhere ────────────────────────────
    [Theory]
    [InlineData('-', 0b110_100_100, "-rw-r--r--")]
    [InlineData('d', 0b111_101_101, "drwxr-xr-x")]
    [InlineData('-', 0, "----------")]
    // The special bits take the execute slot: lower case with execute, upper case without,
    // so a setuid bit on a file nobody may run is still visible.
    [InlineData('-', 0b100_111_101_101, "-rwsr-xr-x")]
    [InlineData('-', 0b100_110_100_100, "-rwSr--r--")]
    [InlineData('-', 0b010_111_101_000, "-rwxr-s---")]
    [InlineData('d', 0b001_111_111_111, "drwxrwxrwt")]
    [InlineData('d', 0b001_111_111_110, "drwxrwxrwT")]
    [InlineData('l', 0b111_111_111, "lrwxrwxrwx")]
    public void TheModeIsSpelledTheWayLsSpellsIt(char type, int mode, string expected) =>
        Assert.Equal(expected, UnixPermissions.Symbolic(type, (UnixFileMode)mode));

    [Theory]
    [InlineData(0b110_100_100, "644")]
    [InlineData(0b111_101_101, "755")]
    [InlineData(0b000_000_111, "007")]
    [InlineData(0, "000")]
    // A fourth digit only when there is something to put in it, the way chmod writes it.
    [InlineData(0b001_111_111_111, "1777")]
    [InlineData(0b100_111_101_101, "4755")]
    public void TheOctalFormIsWhatChmodTakes(int mode, string expected) =>
        Assert.Equal(expected, UnixPermissions.Octal((UnixFileMode)mode));

    [Theory]
    [InlineData(0x8000, '-')]
    [InlineData(0x4000, 'd')]
    [InlineData(0xA000, 'l')]
    [InlineData(0x2000, 'c')]
    [InlineData(0x6000, 'b')]
    [InlineData(0x1000, 'p')]
    [InlineData(0xC000, 's')]
    public void TheTypeBitsGiveLsTypeLetter(int mode, char expected) =>
        Assert.Equal(expected, UnixPermissions.TypeLetter(mode | 0x1A4));

    // ── Reading real files ───────────────────────────────────────────────
    [LinuxFact("statx and the name service")]
    public void AFileReadsBackItsModeOwnerAndGroup()
    {
        using var dir = new TempDir();
        var path = dir.File("a.txt");
        Chmod(path, (UnixFileMode)0b110_100_000);

        var info = UnixPermissions.Read(path);

        Assert.NotNull(info);
        Assert.Equal('-', info.Type);
        Assert.Equal("-rw-r----- · 640", info.ModeLabel);
        Assert.Equal(Environment.UserName, info.Owner);
        Assert.Equal(Id("-gn"), info.Group);
        Assert.Null(info.LinkTarget);
    }

    [LinuxFact("statx")]
    public void AFolderIsADirectory()
    {
        using var dir = new TempDir();

        Assert.Equal('d', UnixPermissions.Read(dir.Path)?.Type);
    }

    // The link itself, not what it points at, the way ls -l describes it: a link to a 640
    // file must not read as 640.
    [LinuxFact("symbolic links")]
    public void ALinkIsDescribedItselfAndSaysWhereItPoints()
    {
        using var dir = new TempDir();
        Chmod(dir.File("target.txt"), (UnixFileMode)0b110_100_000);
        var link = Path.Combine(dir.Path, "link");
        File.CreateSymbolicLink(link, "target.txt");

        var info = UnixPermissions.Read(link);

        Assert.NotNull(info);
        Assert.Equal("lrwxrwxrwx", UnixPermissions.Symbolic(info.Type, info.Mode));
        Assert.Equal("target.txt", info.LinkTarget);
    }

    [LinuxFact("symbolic links")]
    public void ALinkToNothingStillReads()
    {
        using var dir = new TempDir();
        var link = Path.Combine(dir.Path, "dangling");
        File.CreateSymbolicLink(link, "nowhere");

        var info = UnixPermissions.Read(link);

        Assert.Equal('l', info?.Type);
        Assert.Equal("nowhere", info?.LinkTarget);
    }

    [LinuxFact("/tmp is world-writable with the sticky bit on every Linux")]
    public void TheStickyBitOfTmpShows() =>
        Assert.Equal("drwxrwxrwt · 1777", UnixPermissions.Read("/tmp")?.ModeLabel);

    [LinuxFact("/dev/null is a character device")]
    public void ADeviceGetsItsTypeLetter() =>
        Assert.Equal('c', UnixPermissions.Read("/dev/null")?.Type);

    [LinuxFact("statx")]
    public void AFileThatIsNotThereReadsAsNothing()
    {
        using var dir = new TempDir();

        Assert.Null(UnixPermissions.Read(Path.Combine(dir.Path, "missing")));
    }

    // ── The preview ──────────────────────────────────────────────────────
    [LinuxFact("the preview shows Unix metadata on Linux")]
    public void ThePreviewShowsModeAndOwnerInsteadOfAttributeLetters()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("aaa-placeholder.txt", "x\n");
        t.WriteLeft("script.sh", "echo hi\n");
        Chmod(Path.Combine(t.Left, "script.sh"), (UnixFileMode)0b111_101_000);
        t.Open();
        t.Field<Settings>("_settings").PreviewPane = true;
        t.PutCursorOn('L', "aaa-placeholder.txt");
        t.Session.PumpFrames(2);

        t.PutCursorOn('L', "script.sh");
        string owner = Environment.UserName + ":" + Id("-gn");
        t.Session.PumpUntil(() => Texts(t).Contains(owner), TimeSpan.FromSeconds(10));

        var texts = Texts(t);
        Assert.Contains("-rwxr-x--- · 750", texts);
        Assert.Contains("Mode", texts);
        Assert.Contains("Owner", texts);
        Assert.DoesNotContain("Attrs", texts);
    }

    [LinuxFact("the preview shows Unix metadata on Linux")]
    public void ThePreviewSaysWhereALinkPoints()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("aaa-placeholder.txt", "x\n");
        t.WriteLeft("real.txt", "x\n");
        File.CreateSymbolicLink(Path.Combine(t.Left, "zz-link.txt"), "real.txt");
        t.Open();
        t.Field<Settings>("_settings").PreviewPane = true;
        t.PutCursorOn('L', "aaa-placeholder.txt");
        t.Session.PumpFrames(2);

        t.PutCursorOn('L', "zz-link.txt");
        t.Session.PumpUntil(() => Texts(t).Contains("Target"), TimeSpan.FromSeconds(10));

        Assert.Contains("real.txt", Texts(t));
        Assert.Contains("lrwxrwxrwx · 777", Texts(t));
    }

    private static List<string> Texts(DiffViewTests.Fixture t) =>
        HultUI.Headless.LayoutProbe.Descendants<TextElement>(t.Root).Select(e => e.Content).ToList();

    /// <summary>The guard tells the platform analyzer what the Linux-only attribute on each
    /// test already ensures.</summary>
    private static void Chmod(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, mode);
    }

    private static string Id(string flag)
    {
        using var p = Process.Start(new ProcessStartInfo("id", flag) { RedirectStandardOutput = true })!;
        var output = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        return output;
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("vperm-").FullName;

        public string File(string name)
        {
            var path = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllText(path, "x");
            return path;
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
