using System.Runtime.InteropServices;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using HbFace = HarfBuzzSharp.Face;

namespace HultUI.Rendering.Skia;

/// <summary>
/// A copy of a font file with only the glyphs a PDF page draws in it, cut by HarfBuzz.
///
/// <para>Skia embeds the fonts of a PDF, and cuts them down only when it is built with HarfBuzz.
/// SkiaSharp's is not, so each face went in whole: one line of DejaVu Sans made a file of 390 KB,
/// and a Chinese or Japanese face is 5 to 15 MB. HarfBuzzSharp's library has HarfBuzz's subsetter
/// but does not bind it, so its functions are called through function pointers, as
/// <see cref="GlyphOutlines"/> calls the draw API; HarfBuzz never removes or changes a released
/// function. Glyphs keep their numbers (<c>HB_SUBSET_FLAGS_RETAIN_GIDS</c>), so text shaped with
/// the whole face is drawn with the copy as it is.</para>
/// </summary>
internal static unsafe class FontSubset
{
    internal static readonly string[] Exports =
    [
        "hb_subset_input_create_or_fail", "hb_subset_input_destroy", "hb_subset_input_glyph_set",
        "hb_subset_input_set_flags", "hb_subset_or_fail", "hb_set_add", "hb_face_reference_blob",
        "hb_face_destroy", "hb_blob_get_data", "hb_blob_destroy",
    ];

    /// <summary>Why the exports could not be used, or null when all of them were found. Without
    /// them the fonts go into the file whole.</summary>
    internal static readonly string? Missing;

    // HB_SUBSET_FLAGS_RETAIN_GIDS | HB_SUBSET_FLAGS_NOTDEF_OUTLINE | HB_SUBSET_FLAGS_NO_LAYOUT_CLOSURE:
    // the glyphs asked for and no others that a font feature could turn them into.
    private const uint Flags = 0x2 | 0x40 | 0x200;

    private static readonly delegate* unmanaged<nint> s_createInput;
    private static readonly delegate* unmanaged<nint, void> s_destroyInput;
    private static readonly delegate* unmanaged<nint, nint> s_glyphSet;
    private static readonly delegate* unmanaged<nint, uint, void> s_setFlags;
    private static readonly delegate* unmanaged<nint, nint, nint> s_subset;
    private static readonly delegate* unmanaged<nint, uint, void> s_add;
    private static readonly delegate* unmanaged<nint, nint> s_faceBlob;
    private static readonly delegate* unmanaged<nint, void> s_destroyFace;
    private static readonly delegate* unmanaged<nint, uint*, nint> s_blobData;
    private static readonly delegate* unmanaged<nint, void> s_destroyBlob;

    static FontSubset()
    {
        if (!NativeLibrary.TryLoad(GlyphOutlines.Library, typeof(HbFace).Assembly, null, out nint library))
        {
            Missing = $"{GlyphOutlines.Library} could not be loaded for HarfBuzzSharp's assembly";
            return;
        }
        if (NativeTextBlob.Absent(library, Exports) is { Count: > 0 } absent)
        {
            Missing = $"{GlyphOutlines.Library} does not export {string.Join(", ", absent)}";
            return;
        }
        // hb_subset_input_t* hb_subset_input_create_or_fail(void)
        s_createInput = (delegate* unmanaged<nint>)NativeLibrary.GetExport(library, Exports[0]);
        // void hb_subset_input_destroy(hb_subset_input_t*)
        s_destroyInput = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(library, Exports[1]);
        // hb_set_t* hb_subset_input_glyph_set(hb_subset_input_t*), the input's own
        s_glyphSet = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(library, Exports[2]);
        // void hb_subset_input_set_flags(hb_subset_input_t*, unsigned)
        s_setFlags = (delegate* unmanaged<nint, uint, void>)NativeLibrary.GetExport(library, Exports[3]);
        // hb_face_t* hb_subset_or_fail(hb_face_t*, const hb_subset_input_t*)
        s_subset = (delegate* unmanaged<nint, nint, nint>)NativeLibrary.GetExport(library, Exports[4]);
        // void hb_set_add(hb_set_t*, hb_codepoint_t)
        s_add = (delegate* unmanaged<nint, uint, void>)NativeLibrary.GetExport(library, Exports[5]);
        // hb_blob_t* hb_face_reference_blob(hb_face_t*)
        s_faceBlob = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(library, Exports[6]);
        // void hb_face_destroy(hb_face_t*)
        s_destroyFace = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(library, Exports[7]);
        // const char* hb_blob_get_data(hb_blob_t*, unsigned* length)
        s_blobData = (delegate* unmanaged<nint, uint*, nint>)NativeLibrary.GetExport(library, Exports[8]);
        // void hb_blob_destroy(hb_blob_t*)
        s_destroyBlob = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(library, Exports[9]);
    }

    /// <summary>
    /// <paramref name="typeface"/> with only <paramref name="glyphs"/> in it, or null where the
    /// face itself is to be drawn with: Skia writes a variable, a colour and a bitmap face glyph by
    /// glyph and embeds no file, a face can forbid being cut, and one the copy does not draw the
    /// same as (a slant or a weight the system makes up is not in the file) is left as it is.
    /// </summary>
    public static SKTypeface? Of(SKTypeface typeface, IReadOnlyCollection<ushort> glyphs)
    {
        if (Missing is not null || !MayBeCut(typeface) || Cut(typeface, glyphs) is not { } data) return null;
        using (data)
        {
            var subset = SKTypeface.FromData(data);
            if (subset is null || DrawsTheSame(typeface, subset, glyphs)) return subset;
            subset.Dispose();
            return null;
        }
    }

    private static bool MayBeCut(SKTypeface typeface)
    {
        if (!Has("glyf") && !Has("CFF ")) return false;
        foreach (var table in (ReadOnlySpan<string>)["fvar", "COLR", "CBDT", "sbix", "SVG ", "EBDT"])
            if (Has(table)) return false;
        // OS/2's fsType, bit 8: "No subsetting".
        return !typeface.TryGetTableData(Tag("OS/2"), out var os2) || os2.Length < 10 || (os2[8] & 1) == 0;

        bool Has(string table) => typeface.GetTableSize(Tag(table)) > 0;
        static uint Tag(string t) => (uint)(t[0] << 24 | t[1] << 16 | t[2] << 8 | t[3]);
    }

    private static SKData? Cut(SKTypeface typeface, IReadOnlyCollection<ushort> glyphs)
    {
        using var stream = typeface.OpenStream(out int index);
        if (stream is null) return null;
        using var file = stream.ToHarfBuzzBlob();
        using var face = new HbFace(file, index);
        nint input = s_createInput();
        if (input == 0) return null;
        nint subset = 0, blob = 0;
        try
        {
            s_setFlags(input, Flags);
            nint set = s_glyphSet(input);
            foreach (ushort glyph in glyphs) s_add(set, glyph);
            subset = s_subset(face.Handle, input);
            if (subset == 0) return null;
            blob = s_faceBlob(subset);
            uint length;
            nint data = s_blobData(blob, &length);
            return length == 0 ? null : SKData.CreateCopy(data, (int)length);
        }
        finally
        {
            if (blob != 0) s_destroyBlob(blob);
            if (subset != 0) s_destroyFace(subset);
            s_destroyInput(input);
            GC.KeepAlive(face);
        }
    }

    // Every glyph drawn has the advance and the bounds it had, at 2048 units to the em.
    private static bool DrawsTheSame(SKTypeface whole, SKTypeface subset, IReadOnlyCollection<ushort> glyphs)
    {
        ushort[] ids = [.. glyphs];
        var (widths, bounds) = Measure(whole);
        var (subsetWidths, subsetBounds) = Measure(subset);
        for (int i = 0; i < ids.Length; i++)
            if (!Near(widths[i], subsetWidths[i])
                || !Near(bounds[i].Left, subsetBounds[i].Left) || !Near(bounds[i].Top, subsetBounds[i].Top)
                || !Near(bounds[i].Right, subsetBounds[i].Right) || !Near(bounds[i].Bottom, subsetBounds[i].Bottom))
                return false;
        return true;

        (float[], SKRect[]) Measure(SKTypeface typeface)
        {
            using var font = new SKFont(typeface, 2048) { LinearMetrics = true, Hinting = SKFontHinting.None };
            var w = new float[ids.Length];
            var b = new SKRect[ids.Length];
            font.GetGlyphWidths(ids, w, b);
            return (w, b);
        }

        static bool Near(float a, float b) => MathF.Abs(a - b) <= 1f;
    }
}
