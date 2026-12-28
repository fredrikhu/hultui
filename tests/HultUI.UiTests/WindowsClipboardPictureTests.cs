using System.Drawing;
using HultUI.Core.Platform;
using HultUI.Platform.SDL3;
using Xunit;
using HostClipboard = HultUI.WinForms.Services.WinFormsClipboard;
using WinFormsClipboard = System.Windows.Forms.Clipboard;

namespace HultUI.UiTests;

/// <summary>
/// A picture on the real Windows clipboard that is a bitmap and no PNG, as Print Screen and many programs put
/// one there, reads as a PNG, both in an app's own window and in one hosted by WinForms. What a bitmap can
/// look like is in <c>WindowsBitmapTests</c>. It runs with the opt-in real-window suite, for the reason
/// <see cref="WindowsClipboardFileListTests"/> gives.
/// </summary>
[Collection("ui")]
public sealed class WindowsClipboardPictureTests
{
    [UiFact]
    public void ABitmap_ReadsAsAPng() => WindowsClipboardFileListTests.OnClipboard(hwnd =>
    {
        using (var screenshot = new Bitmap(3, 2))
        {
            for (int i = 0; i < 6; i++) screenshot.SetPixel(i % 3, i / 3, ColorOf(i));
            WinFormsClipboard.SetImage(screenshot);
        }

        Assert.True(WindowsClipboard.HasFormat(ClipboardFormats.Png));
        IsTheScreenshot(WindowsClipboard.TryGetData(hwnd, ClipboardFormats.Png));
        Assert.False(WindowsClipboard.HasFormat(ClipboardFormats.Jpeg));

        var host = new HostClipboard();
        Assert.True(host.HasFormat(ClipboardFormats.Png));
        IsTheScreenshot(host.GetData(ClipboardFormats.Png));

        WinFormsClipboard.SetText("no picture");
        Assert.False(WindowsClipboard.HasFormat(ClipboardFormats.Png));
        Assert.Null(WindowsClipboard.TryGetData(hwnd, ClipboardFormats.Png));
        Assert.False(host.HasFormat(ClipboardFormats.Png));
        Assert.Null(host.GetData(ClipboardFormats.Png));
    });

    private static Color ColorOf(int i) => Color.FromArgb(255, 40 * i, 255 - 40 * i, 7);

    private static void IsTheScreenshot(byte[]? png)
    {
        Assert.NotNull(png);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        using var picture = new Bitmap(new MemoryStream(png));
        Assert.Equal((3, 2), (picture.Width, picture.Height));
        for (int i = 0; i < 6; i++) Assert.Equal(ColorOf(i), picture.GetPixel(i % 3, i / 3));
    }
}
