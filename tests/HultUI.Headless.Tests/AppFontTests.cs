using System.Text;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Rendering;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <see cref="Application.RegisterFont"/>: a font an app ships is found by its family name in
/// every window's text, open or made later, without being installed; pinned windows (golden
/// images) keep to their own faces. The font is DejaVu Sans Mono from HultUI.Headless with
/// "DejaVu" renamed "HultUI" in its name table, so its family, "HultUI Sans Mono", is installed
/// nowhere: on Linux CI DejaVu itself is, and would pass these without registering anything.
/// </summary>
public class AppFontTests
{
    private const string Family = "HultUI Sans Mono";

    private static TextElement Label() => Text.New("MMMMMMMMMM").FontFamily(Family).FontSize(20);

    private static IMeasureContext MeasureContextOf(HeadlessWindow window) =>
        window.Window.PlatformWindow.Surface.MeasureContext;

    private static string FaceOf(HeadlessWindow window, TextElement label) =>
        MeasureContextOf(window).MeasureFont(label.ResolvedInherited).FamilyName;

    // Ten characters of the monospace face: ten of its cells.
    private static float MonoWidth(HeadlessWindow window, TextElement label) =>
        10 * MeasureContextOf(window).MeasureFont(label.ResolvedInherited).CharacterWidth;

    private static MemoryStream RenamedFont()
    {
        using var stream = typeof(HeadlessOptions).Assembly.GetManifestResourceStream("HultUI.Headless.Fonts.DejaVuSansMono.ttf")!;
        var font = new byte[stream.Length];
        stream.ReadExactly(font);

        // The table directory: 12 bytes of header, then 16 a table (tag, checksum, offset, length).
        int tables = font[4] << 8 | font[5];
        for (int i = 0; i < tables; i++)
        {
            int record = 12 + 16 * i;
            if (Encoding.ASCII.GetString(font, record, 4) != "name") continue;
            var name = font.AsSpan(ReadInt(font, record + 8), ReadInt(font, record + 12));
            // Same length, so no offset in the table moves. Its checksum goes stale; nothing
            // that reads it here checks.
            Replace(name, Encoding.ASCII.GetBytes("DejaVu"), Encoding.ASCII.GetBytes("HultUI"));
            Replace(name, Encoding.BigEndianUnicode.GetBytes("DejaVu"), Encoding.BigEndianUnicode.GetBytes("HultUI"));
        }
        return new MemoryStream(font);

        static int ReadInt(byte[] b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];

        static void Replace(Span<byte> span, byte[] from, byte[] to)
        {
            for (int at; (at = span.IndexOf(from)) >= 0; span = span[(at + from.Length)..])
                to.CopyTo(span[at..]);
        }
    }

    [Fact]
    public void A_registered_font_is_used_by_an_open_windows_text_by_its_family_name()
    {
        using var session = HeadlessSession.Create(400, 100);
        var label = Label();
        session.Window.SetRoot(Flex.Row().Children(label));
        session.PumpFrame();
        float before = label.Layout.BorderBox.Width;
        Assert.NotEqual(Family, FaceOf(session.Window, label));

        session.Application.RegisterFont(RenamedFont());
        session.PumpFrame();

        Assert.Equal(Family, FaceOf(session.Window, label));
        // Laid out again in it: the label's measurement and the pipeline's layouts were of the
        // face the name found before.
        Assert.Equal(MonoWidth(session.Window, label), label.Layout.BorderBox.Width, 0.5f);
        Assert.NotEqual(before, label.Layout.BorderBox.Width, 0.5f);
    }

    [Fact]
    public void A_window_made_after_registering_uses_the_font()
    {
        using var session = HeadlessSession.Create(400, 100);
        session.Application.RegisterFont(RenamedFont());

        var second = session.CreateWindow("second", 400, 100);
        var label = Label();
        second.SetRoot(Flex.Row().Children(label));
        session.PumpFrame();

        Assert.Equal(Family, FaceOf(second, label));
        Assert.Equal(MonoWidth(second, label), label.Layout.BorderBox.Width, 0.5f);
    }

    [Fact]
    public void A_pinned_window_does_not_take_the_font()
    {
        using var session = HeadlessSession.Create(400, 100, options: HeadlessOptions.Golden());
        var label = Label();
        session.Window.SetRoot(Flex.Row().Children(label));
        session.PumpFrame();
        float before = label.Layout.BorderBox.Width;

        session.Application.RegisterFont(RenamedFont());
        var second = session.CreateWindow("second", 400, 100);
        var other = Label();
        second.SetRoot(Flex.Row().Children(other));
        session.PumpFrame();

        // Every name a pinned collection does not know is its proportional face.
        Assert.Equal("DejaVu Sans", FaceOf(session.Window, label));
        Assert.Equal(before, label.Layout.BorderBox.Width);
        Assert.Equal("DejaVu Sans", FaceOf(second, other));
    }
}
