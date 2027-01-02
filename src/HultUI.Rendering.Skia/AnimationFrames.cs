using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// The frames of an animated picture file (a GIF or a WebP), decoded one at a time. Only what the next one
/// needs is kept: a file of 200 frames of 800 × 600 would be 366 MB decoded whole.
///
/// <para>A frame holds what changed since an earlier one, so it is decoded over a copy of that one:
/// mostly the frame before it, sometimes one further back. One thread at a time.</para>
/// </summary>
internal sealed class AnimationFrames : IDisposable
{
    /// <summary>A frame that says it shows for this long or less shows for <see cref="UnstatedMs"/>: files
    /// that say nothing say 0, and the browsers read them so.</summary>
    private const int TooShortMs = 10;
    private const int UnstatedMs = 100;

    private readonly SKCodec _codec;
    private readonly SKImageInfo _info;
    private readonly int[] _needs;     // the frame each is drawn over; -1 for none
    private readonly double[] _seconds;

    // The frames in hand: the last one decoded, and the one the next is drawn over when that is another.
    private (int Index, SKBitmap Pixels)? _last, _under;

    /// <summary>Takes <paramref name="codec"/> over, which is of a picture of two frames or more.</summary>
    public AnimationFrames(SKCodec codec)
    {
        _codec = codec;
        _info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul);
        var frames = codec.FrameInfo;
        _needs = new int[frames.Length];
        _seconds = new double[frames.Length];
        int total = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            _needs[i] = frames[i].RequiredFrame;
            int ms = frames[i].Duration;
            if (ms <= TooShortMs) ms = UnstatedMs;
            _seconds[i] = ms / 1000.0;
            total += ms;
        }
        Total = total / 1000.0;
        // Skia counts the times it is played again.
        Plays = codec.RepetitionCount is >= 0 and var again ? again + 1 : null;
    }

    public int Count => _needs.Length;
    public int Width => _info.Width;
    public int Height => _info.Height;

    /// <summary>How long the frame at <paramref name="index"/> shows.</summary>
    public double Seconds(int index) => _seconds[index];

    /// <summary>How long one play of them all takes.</summary>
    public double Total { get; }

    /// <summary>How many times the file says it plays; null for ever.</summary>
    public int? Plays { get; }

    /// <summary>
    /// The frame at <paramref name="index"/>, whole, for the caller to dispose; null when the file is
    /// damaged there. One cut short shows what there is of it, as a picture cut short does.
    /// </summary>
    public SKBitmap? Decode(int index)
    {
        // The frames it is drawn over, back to one in hand or to one drawn over nothing.
        int from = index;
        while (Held(from) is null && _needs[from] >= 0) from = _needs[from];

        SKBitmap? pixels = Held(from);
        for (int i = from; ; i = NextTowards(index, i))
        {
            if (pixels is null || i != from)
            {
                pixels = DecodeOver(i, pixels);
                if (pixels is null) return null;
                Keep(i, pixels);
            }
            if (i == index) break;
        }

        // The pixels are shared, not copied, and freed with the last bitmap that holds them.
        var shown = new SKBitmap();
        if (pixels.ExtractSubset(shown, _info.Rect)) return shown;
        shown.Dispose();
        return null;
    }

    private SKBitmap? Held(int index) =>
        _last is { } last && last.Index == index ? last.Pixels
        : _under is { } under && under.Index == index ? under.Pixels
        : null;

    /// <summary>The frame after <paramref name="at"/> among those <paramref name="index"/> is drawn over.</summary>
    private int NextTowards(int index, int at)
    {
        while (_needs[index] != at) index = _needs[index];
        return index;
    }

    private SKBitmap? DecodeOver(int index, SKBitmap? under)
    {
        var pixels = new SKBitmap();
        if (!pixels.TryAllocPixels(_info)) { pixels.Dispose(); return null; }
        if (under is null) pixels.Erase(SKColors.Transparent);
        else under.GetPixelSpan().CopyTo(pixels.GetPixelSpan());
        var result = _codec.GetPixels(_info, pixels.GetPixels(), pixels.RowBytes, new SKCodecOptions(index, _needs[index]));
        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput or SKCodecResult.ErrorInInput) return pixels;
        pixels.Dispose();
        return null;
    }

    private void Keep(int index, SKBitmap pixels)
    {
        int next = (index + 1) % Count;
        // What the next is drawn over stays when it is in hand and is not this one.
        var under = _needs[next] != index && Held(_needs[next]) is { } needed ? (_needs[next], needed) : ((int, SKBitmap)?)null;
        if (_last is { } last && last.Pixels != under?.Item2) last.Pixels.Dispose();
        if (_under is { } old && old.Pixels != under?.Item2) old.Pixels.Dispose();
        _last = (index, pixels);
        _under = under;
    }

    public void Dispose()
    {
        _last?.Pixels.Dispose();
        _under?.Pixels.Dispose();
        _last = _under = null;
        _codec.Dispose();
    }
}
