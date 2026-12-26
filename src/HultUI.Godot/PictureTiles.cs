namespace HultUI.Godot;

/// <summary>
/// The picture cut into square tiles, and what Godot has of each: only a tile that changed is sent. Sending the whole
/// picture cost more than drawing it, 2.5 ms against 1.4 at 1080p (spikes/GodotHello/README.md).
/// </summary>
/// <remarks>A tile is a layer of one texture array. The layers stay as they are when the picture changes size, and what
/// they hold is compared as before, so a window being resized makes no new texture until it needs more of them.</remarks>
internal sealed class PictureTiles
{
    /// <summary>The least number of layers every card has in an array, and so the most that are asked for.</summary>
    private const int MostLayers = 256;

    private byte[][] _held = [];

    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>A tile's side in pixels: 256, or more for a picture with too many of those (over 5K).</summary>
    public int Side { get; private set; } = 256;
    public int Columns { get; private set; }
    public int Count { get; private set; }

    /// <summary>How many layers the texture has to have: never fewer than before.</summary>
    public int Layers => _held.Length;

    /// <summary>The bytes of one tile, 4 for each pixel.</summary>
    private int TileBytes => Side * Side * 4;

    /// <summary>Takes the size of the next picture. True when the texture has to be made again, with
    /// <see cref="Layers"/> layers of <see cref="Side"/> pixels, all zeros.</summary>
    public bool Resize(int width, int height)
    {
        Width = width;
        Height = height;
        int side = 256;
        while (Over(width, side) * Over(height, side) > MostLayers) side *= 2;
        Columns = Over(width, side);
        Count = Columns * Over(height, side);
        if (side == Side && Count <= _held.Length) return false;

        if (side != Side)
        {
            Side = side;
            _held = [];
        }
        int kept = _held.Length;
        Array.Resize(ref _held, Count);
        for (int i = 0; i < Count; i++)
            if (i < kept) Array.Clear(_held[i]);
            else _held[i] = new byte[TileBytes];
        return true;
    }

    /// <summary>
    /// Compares a picture of the last size given with what Godot has, tile by tile from <paramref name="tile"/> on.
    /// Returns the next one that differs, with its new pixels in <paramref name="pixels"/>; -1 when the rest are the same.
    /// A pixel is 32 bits, and <paramref name="stride"/> the bytes from one row to the next.
    /// </summary>
    public int NextChanged(ReadOnlySpan<byte> picture, int stride, int tile, out byte[] pixels)
    {
        for (; tile < Count; tile++)
        {
            int left = tile % Columns * Side * 4, top = tile / Columns * Side;
            int bytes = Math.Min(Side * 4, Width * 4 - left), rows = Math.Min(Side, Height - top);
            var held = _held[tile];
            int row = 0;
            while (row < rows && Row(picture, row).SequenceEqual(held.AsSpan(row * Side * 4, bytes))) row++;
            if (row == rows) continue;
            for (; row < rows; row++) Row(picture, row).CopyTo(held.AsSpan(row * Side * 4));
            pixels = held;
            return tile;

            ReadOnlySpan<byte> Row(ReadOnlySpan<byte> all, int y) => all.Slice((top + y) * stride + left, bytes);
        }
        pixels = [];
        return -1;
    }

    private static int Over(int length, int side) => (length + side - 1) / side;
}
