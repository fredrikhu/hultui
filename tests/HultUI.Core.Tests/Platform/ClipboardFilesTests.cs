using System.Text;
using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Core.Tests.Platform;

/// <summary>
/// Files on the clipboard, in the formats each desktop's file manager writes and reads. The byte
/// shapes are fixed here because the other end is not ours: GNOME Files, Dolphin and Explorer read
/// exactly these, and write exactly the ones the decode tests feed in.
/// </summary>
public class ClipboardFilesTests
{
    // Absolute on the OS running the test: the URI conversion is the real one.
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\data" : "/data";
    private static string P(string name) => Path.Combine(Root, name);
    private static string U(string name) => new Uri(P(name)).AbsoluteUri;

    private static string Text(Dictionary<string, byte[]> data, string mime) => Encoding.UTF8.GetString(data[mime]);

    [Fact]
    public void OnLinux_ACopyIsOfferedTheGnomeWay_AsAUriList_AndAsText()
    {
        var data = ClipboardFiles.Encode([P("a b.txt"), P("c#1.txt")], cut: false, windows: false);

        Assert.Equal($"copy\n{U("a b.txt")}\n{U("c#1.txt")}", Text(data, ClipboardFormats.GnomeCopiedFiles));
        Assert.Equal($"{U("a b.txt")}\r\n{U("c#1.txt")}\r\n", Text(data, ClipboardFormats.Uris));
        Assert.Equal($"{P("a b.txt")}\n{P("c#1.txt")}", Text(data, ClipboardFormats.PlainText));
        Assert.False(data.ContainsKey(ClipboardFormats.KdeCutSelection));     // a copy has no cut mark
        Assert.False(data.ContainsKey(ClipboardFormats.PreferredDropEffect)); // Explorer's, not offered here
        Assert.Contains("%20", U("a b.txt"));
        Assert.Contains("%23", U("c#1.txt"));
    }

    [Fact]
    public void OnLinux_ACutIsMarkedForGnomeAndForKde()
    {
        var data = ClipboardFiles.Encode([P("x.txt")], cut: true, windows: false);

        Assert.StartsWith("cut\n", Text(data, ClipboardFormats.GnomeCopiedFiles));
        Assert.Equal("1", Text(data, ClipboardFormats.KdeCutSelection));
    }

    [Fact]
    public void OnWindows_TheListGoesWithExplorersDropEffect_AndNothingElse()
    {
        var copy = ClipboardFiles.Encode([P("x.txt")], cut: false, windows: true);
        var cut = ClipboardFiles.Encode([P("x.txt")], cut: true, windows: true);

        Assert.Equal([ClipboardFormats.PreferredDropEffect, ClipboardFormats.Uris], copy.Keys.Order());
        Assert.Equal(1, BitConverter.ToInt32(copy[ClipboardFormats.PreferredDropEffect]));
        Assert.Equal(2, BitConverter.ToInt32(cut[ClipboardFormats.PreferredDropEffect]));
    }

    /// <summary>With this platform's formats, as SetFiles and GetFiles use them: the paths are this
    /// platform's too, and Linux's decoding of a Windows path (or the other way) is not a case.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsWrittenReadsBack(bool cut)
    {
        bool windows = OperatingSystem.IsWindows();
        string[] paths = [P("Résumé 100%.pdf"), P("a b#c?.txt"), P("日本語")];
        var data = ClipboardFiles.Encode(paths, cut, windows);

        var read = ClipboardFiles.Decode(m => data.GetValueOrDefault(m), windows);

        Assert.NotNull(read);
        Assert.Equal(paths, read.Paths);
        Assert.Equal(cut, read.Cut);
    }

    [Fact]
    public void ACutFromGnomeFilesIsACut()
    {
        if (OperatingSystem.IsWindows()) return;   // GNOME's paths are Linux paths
        var read = ClipboardFiles.Decode(Formats((ClipboardFormats.GnomeCopiedFiles, $"cut\n{U("a.txt")}\n{U("b.txt")}")), windows: false);
        Assert.Equal([P("a.txt"), P("b.txt")], read!.Paths);
        Assert.True(read.Cut);
    }

    [Fact]
    public void ACutFromDolphinIsACut_AndItsListWithoutTheMarkIsACopy()
    {
        var list = $"{U("a.txt")}\r\n";
        Assert.True(ClipboardFiles.Decode(Formats((ClipboardFormats.Uris, list), (ClipboardFormats.KdeCutSelection, "1")), windows: false)!.Cut);
        Assert.False(ClipboardFiles.Decode(Formats((ClipboardFormats.Uris, list)), windows: false)!.Cut);
    }

    [Fact]
    public void ACutFromExplorerIsACut_AndCopyOrLinkIsNot()
    {
        var list = $"{U("a.txt")}\r\n";
        ClipboardFileList? Read(int effect) =>
            ClipboardFiles.Decode(m => m == ClipboardFormats.Uris ? Encoding.UTF8.GetBytes(list)
                : m == ClipboardFormats.PreferredDropEffect ? BitConverter.GetBytes(effect) : null, windows: true);

        Assert.True(Read(2)!.Cut);
        Assert.False(Read(5)!.Cut);    // Explorer's copy: DROPEFFECT_COPY | DROPEFFECT_LINK
        Assert.False(Read(3)!.Cut);    // copy or move: the paster's choice, so not a promise to move
    }

    [Fact]
    public void LocalhostIsThisMachine_AnotherHostAndOtherSchemesAreNot()
    {
        if (OperatingSystem.IsWindows()) return;   // there a host is a server: file://server/share is \\server\share
        var read = ClipboardFiles.Decode(Formats((ClipboardFormats.Uris,
            "# a comment\r\nfile://localhost/data/x%20y.txt\r\nfile://otherbox/data/z.txt\r\nhttps://example.com/a\r\nfile:///data/w.txt\r\n")), windows: false);

        Assert.Equal(["/data/x y.txt", "/data/w.txt"], read!.Paths);
    }

    [Fact]
    public void TextIsNotFiles()
    {
        Assert.Null(ClipboardFiles.Decode(Formats((ClipboardFormats.PlainText, "/data/a.txt")), windows: false));
        Assert.Null(ClipboardFiles.Decode(Formats((ClipboardFormats.Uris, "https://example.com/\r\n")), windows: false));
        Assert.Null(ClipboardFiles.Decode(Formats((ClipboardFormats.GnomeCopiedFiles, "copy\n")), windows: false));
    }

    [Fact]
    public void ThroughAClipboard_SetFilesThenGetFiles()
    {
        var clipboard = new MemoryClipboard();
        clipboard.SetFiles([P("a.txt")], cut: true);

        var read = clipboard.GetFiles();

        Assert.Equal([P("a.txt")], read!.Paths);
        Assert.True(read.Cut);
        clipboard.SetText("words");
        Assert.Null(clipboard.GetFiles());
    }

    private static Func<string, byte[]?> Formats(params (string Mime, string Value)[] formats) =>
        mime => formats.Where(f => f.Mime == mime).Select(f => Encoding.UTF8.GetBytes(f.Value)).FirstOrDefault();

    private sealed class MemoryClipboard : IClipboard
    {
        private Dictionary<string, byte[]> _data = new();
        public string? GetText() => _data.TryGetValue(ClipboardFormats.PlainText, out var b) ? Encoding.UTF8.GetString(b) : null;
        public void SetText(string text) => _data = new() { [ClipboardFormats.PlainText] = Encoding.UTF8.GetBytes(text) };
        public bool HasFormat(string mimeType) => _data.ContainsKey(mimeType);
        public byte[]? GetData(string mimeType) => _data.GetValueOrDefault(mimeType);
        public void SetData(IReadOnlyDictionary<string, byte[]> data) => _data = new(data);
        public void Clear() => _data = new();
    }
}
