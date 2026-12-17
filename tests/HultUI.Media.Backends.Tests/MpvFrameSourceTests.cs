using HultUI.Media.Mpv;
using HultUI.Media.Testing;
using Xunit;

namespace HultUI.Media.Backends.Tests;

/// <summary>
/// Reel's scrubber stills come from a second, silent mpv that is opened again for every file the
/// user plays. It must be one mpv, not one a file: each one left behind kept its threads, its
/// demuxer's read-ahead and its file open until the app closed (plan 17, round 22: 20 threads and
/// about 20 MB a file on an HEVC clip, and a watched episode that could not be moved or deleted).
///
/// <para>What is checked is whether the files are still open in this process, which is the leak
/// as a user meets it and does not depend on how many threads a libmpv build starts.</para>
/// </summary>
public class MpvFrameSourceTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    private readonly string[] _clips =
        [.. Enumerable.Range(0, 3).Select(_ => TestClip.WriteTempY4m(64, 36, fps: 10, frames: 20))];

    public void Dispose()
    {
        foreach (var clip in _clips)
        {
            try { File.Delete(clip); }
            catch (IOException) { }
        }
    }

    [MpvFact]
    public async Task OpeningTheNextFileLetsGoOfTheOneBefore()
    {
        if (!CanTell) return;
        var source = new MpvFrameSource();
        try
        {
            foreach (var clip in _clips)
                Assert.True(await source.OpenAsync(clip, CancellationToken.None));

            Assert.False(IsOpen(_clips[0]), "the first file is still open after two more were");
            Assert.False(IsOpen(_clips[1]), "the second file is still open after the third was");
            Assert.True(IsOpen(_clips[2]), "the file open now should be held, or this test proves nothing");
        }
        finally { source.Dispose(); }
        WaitUntilClosed(_clips[2]);
    }

    /// <summary>Disposing lets go of the file open last, once: a second Dispose and an open after
    /// it do nothing, and nothing is held afterwards.</summary>
    [MpvFact]
    public async Task DisposingLetsGoOfTheOpenFile()
    {
        if (!CanTell) return;
        var source = new MpvFrameSource();
        Assert.True(await source.OpenAsync(_clips[0], CancellationToken.None));
        Assert.True(IsOpen(_clips[0]));

        source.Dispose();
        source.Dispose();
        Assert.False(await source.OpenAsync(_clips[1], CancellationToken.None));

        WaitUntilClosed(_clips[0]);
        Assert.False(IsOpen(_clips[1]));
    }

    /// <summary>Dispose hands the close to a thread of its own, so it is waited for.</summary>
    private static void WaitUntilClosed(string path)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (IsOpen(path) && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Assert.False(IsOpen(path), "the file is still open after the source was disposed");
    }

    private static bool CanTell => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>Whether this process has the file open. Windows: an open that shares nothing fails
    /// while any other handle has it. Linux: one of the process's descriptors points at it (a
    /// lock there is advisory, so the Windows check would always pass).</summary>
    private static bool IsOpen(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsLinux())
        {
            foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
            {
                try { if (new FileInfo(fd).LinkTarget == full) return true; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return false;
        }

        try
        {
            using var exclusive = File.Open(full, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
    }
}
