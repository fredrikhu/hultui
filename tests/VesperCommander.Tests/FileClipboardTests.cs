using System.Text;
using HultUI.Core.Platform;
using HultUI.Headless;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// Cut, copy and paste of files through the system clipboard. Vesper used to keep its own list and
/// talk to the Windows clipboard alone, so on Linux nothing it copied pasted in GNOME Files or
/// Dolphin and nothing copied there pasted here. It now goes through HultUI's ClipboardFiles; the
/// headless window's clipboard stands in for the desktop's.
/// </summary>
public class FileClipboardTests
{
    private static HeadlessClipboard Board(DiffViewTests.Fixture t) => (HeadlessClipboard)t.Session.Window.Clipboard;

    [Fact]
    public void ACopyHereIsOnTheSystemClipboardForOtherApps()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("report.txt", "x");
        t.Open();
        t.SetField("_active", 'L');
        t.PutCursorOn('L', "report.txt");

        t.Invoke("CopyToClipboard", false);

        var held = Board(t).GetFiles();
        Assert.Equal([Path.Combine(t.Left, "report.txt")], held!.Paths);
        Assert.False(held.Cut);
        if (!OperatingSystem.IsWindows())
            Assert.StartsWith("copy\nfile://", Encoding.UTF8.GetString(Board(t).Data[ClipboardFormats.GnomeCopiedFiles]));
    }

    [Fact]
    public void ACutMadeInAnotherFileManagerPastesHereAsAMove_AndIsConsumed()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("moving.txt", "payload");
        t.Open();
        var source = Path.Combine(t.Left, "moving.txt");
        // Exactly what GNOME Files puts there for a cut; on Windows, what Explorer does.
        Board(t).SetData(OperatingSystem.IsWindows()
            ? new Dictionary<string, byte[]>
            {
                [ClipboardFormats.Uris] = Encoding.UTF8.GetBytes(new Uri(source).AbsoluteUri + "\r\n"),
                [ClipboardFormats.PreferredDropEffect] = BitConverter.GetBytes(2),
            }
            : new Dictionary<string, byte[]>
            {
                [ClipboardFormats.GnomeCopiedFiles] = Encoding.UTF8.GetBytes("cut\n" + new Uri(source).AbsoluteUri),
            });

        t.SetField("_active", 'R');
        t.Invoke("PasteFromClipboard");
        var moved = Path.Combine(t.Right, "moving.txt");
        t.Session.PumpUntil(() => File.Exists(moved) && !File.Exists(source), TimeSpan.FromSeconds(10));

        Assert.Equal("payload", File.ReadAllText(moved));
        Assert.Null(Board(t).GetFiles());          // a cut is consumed by its paste
    }

    [Fact]
    public void EscapeDropsOurCut_ButNotWhatWasCopiedSince()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", "x");
        t.Open();
        t.SetField("_active", 'L');
        t.PutCursorOn('L', "a.txt");

        // Cut here, then Esc: the cut is withdrawn from the clipboard too.
        t.Invoke("CopyToClipboard", true);
        Assert.True(Board(t).GetFiles()!.Cut);
        t.Invoke("CancelCut");
        Assert.Null(Board(t).GetFiles());

        // Cut here, copy some text in another app, then Esc: the text stays.
        t.Invoke("CopyToClipboard", true);
        Board(t).SetText("copied in a browser");
        t.Invoke("CancelCut");
        Assert.Equal("copied in a browser", Board(t).GetText());
        Assert.Empty(t.Field<HashSet<string>>("_cutPending"));
    }
}
