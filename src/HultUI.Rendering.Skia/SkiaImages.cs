using HultUI.Core.Rendering;
using HultUI.Rendering.Skia.Svg;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Reads a picture file whatever it holds, for an app that shows files it did not pick: a picture a user
/// chose, an attachment, an address in a document. What it holds says which source it becomes, not
/// its name.
/// </summary>
public static class SkiaImages
{
    /// <summary>
    /// The picture in the file at <paramref name="path"/>: a <see cref="SkiaSvgImageSource"/> when it is SVG, a
    /// <see cref="SkiaAnimatedImageSource"/> when it has several frames, else a <see cref="SkiaImageSource"/>. On any
    /// thread. The file is free once this returns. Dispose of what you get when it is no longer shown, on the UI
    /// thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is not a picture that can be read.</exception>
    public static IImageSource FromFile(string path, string? alternateText = null)
    {
        return From(File.ReadAllBytes(path), alternateText) ?? throw new InvalidOperationException($"Failed to decode image: {path}");
    }

    /// <summary>The picture in a file in memory: see <see cref="FromFile"/>. The bytes are copied or
    /// decoded before this returns.</summary>
    /// <exception cref="InvalidOperationException">It is not a picture that can be read.</exception>
    public static IImageSource FromBytes(ReadOnlySpan<byte> data, string? alternateText = null)
    {
        return From(data, alternateText) ?? throw new InvalidOperationException("Failed to decode image from bytes.");
    }

    private static IImageSource? From(ReadOnlySpan<byte> bytes, string? alternateText)
    {
        if (SvgDocument.Looks(bytes)) return SkiaSvgImageSource.FromBytes(bytes, alternateText);
        using var data = SKData.CreateCopy(bytes);
        var codec = SKCodec.Create(data);
        if (codec is null) return null;
        if (codec.FrameCount > 1) return SkiaAnimatedImageSource.From(codec, alternateText);
        using (codec)
            return SKBitmap.Decode(codec) is { } bitmap ? new SkiaImageSource(bitmap, alternateText) : null;
    }
}
