namespace HultUI.Godot.Tests;

public class PictureTilesTests
{
    /// <summary>What Godot's texture would hold: layers of zeros, and whatever was sent since.</summary>
    private sealed class Texture(PictureTiles tiles)
    {
        private byte[][] _layers = [];
        public int Made { get; private set; }
        public List<int> Sent { get; } = [];

        public void Show(byte[] picture, int width, int height, int stride)
        {
            if (tiles.Resize(width, height))
            {
                Made++;
                _layers = [.. Enumerable.Range(0, tiles.Layers).Select(_ => new byte[tiles.Side * tiles.Side * 4])];
            }
            Sent.Clear();
            for (int i = 0; (i = tiles.NextChanged(picture, stride, i, out byte[] pixels)) >= 0; i++)
            {
                _layers[i] = [.. pixels];
                Sent.Add(i);
            }
        }

        /// <summary>The picture as the shader puts it together.</summary>
        public byte[] Read()
        {
            var picture = new byte[tiles.Width * tiles.Height * 4];
            for (int y = 0; y < tiles.Height; y++)
            for (int x = 0; x < tiles.Width; x++)
            {
                int layer = y / tiles.Side * tiles.Columns + x / tiles.Side;
                int from = (y % tiles.Side * tiles.Side + x % tiles.Side) * 4;
                _layers[layer].AsSpan(from, 4).CopyTo(picture.AsSpan((y * tiles.Width + x) * 4));
            }
            return picture;
        }
    }

    private static byte[] Noise(int width, int height, int seed)
    {
        var picture = new byte[width * height * 4];
        new Random(seed).NextBytes(picture);
        return picture;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(255, 256)]
    [InlineData(256, 257)]
    [InlineData(700, 300)]
    public void The_texture_holds_the_picture(int width, int height)
    {
        var tiles = new PictureTiles();
        var texture = new Texture(tiles);
        for (int i = 0; i < 3; i++)
        {
            var picture = Noise(width, height, i);
            texture.Show(picture, width, height, width * 4);
            Assert.Equal(picture, texture.Read());
        }
        Assert.Equal(1, texture.Made);
    }

    [Fact]
    public void Only_a_tile_that_changed_is_sent()
    {
        var texture = new Texture(new PictureTiles());
        var picture = Noise(600, 600, 1);
        texture.Show(picture, 600, 600, 2400);
        Assert.Equal(9, texture.Sent.Count);

        texture.Show(picture, 600, 600, 2400);
        Assert.Empty(texture.Sent);

        // The last byte of the middle tile, and the first of the one to its right.
        picture[511 * 2400 + 511 * 4 + 3] ^= 1;
        texture.Show(picture, 600, 600, 2400);
        Assert.Equal([4], texture.Sent);
        picture[256 * 2400 + 512 * 4] ^= 1;
        texture.Show(picture, 600, 600, 2400);
        Assert.Equal([5], texture.Sent);
        Assert.Equal(picture, texture.Read());
    }

    [Fact]
    public void An_empty_tile_is_never_sent()
    {
        var texture = new Texture(new PictureTiles());
        var picture = new byte[600 * 600 * 4];
        picture[0] = 1;
        texture.Show(picture, 600, 600, 2400);
        Assert.Equal([0], texture.Sent);
    }

    [Fact]
    public void A_row_may_be_longer_than_the_picture()
    {
        var texture = new Texture(new PictureTiles());
        var padded = Noise(310, 300, 1);
        texture.Show(padded, 300, 300, 310 * 4);
        var expected = Enumerable.Range(0, 300).SelectMany(y => padded.AsSpan(y * 1240, 1200).ToArray()).ToArray();
        Assert.Equal(expected, texture.Read());
        // What is past the picture's edge is nobody's business.
        padded[1200] ^= 1;
        texture.Show(padded, 300, 300, 310 * 4);
        Assert.Empty(texture.Sent);
    }

    [Fact]
    public void Another_size_shows_the_whole_new_picture()
    {
        var tiles = new PictureTiles();
        var texture = new Texture(tiles);
        (int W, int H)[] sizes = [(600, 600), (300, 600), (520, 200), (601, 300), (600, 600), (900, 700), (100, 100), (900, 700)];
        foreach (var (w, h) in sizes)
        {
            var picture = Noise(w, h, w + h);
            texture.Show(picture, w, h, w * 4);
            Assert.Equal(picture, texture.Read());
        }
        // Once for 600 x 600 and once for 900 x 700, which needs more layers. Not for the sizes between.
        Assert.Equal(2, texture.Made);
    }

    [Fact]
    public void A_picture_of_more_tiles_than_a_texture_has_layers_gets_larger_ones()
    {
        var tiles = new PictureTiles();
        Assert.True(tiles.Resize(3840, 2160));
        Assert.Equal((256, 15 * 9), (tiles.Side, tiles.Layers));
        Assert.True(tiles.Resize(5120, 2880));
        Assert.Equal((256, 240), (tiles.Side, tiles.Layers));
        Assert.True(tiles.Resize(7680, 4320));
        Assert.Equal((512, 15 * 9), (tiles.Side, tiles.Layers));
        // And small ones again after it: a small change would send a large tile for ever.
        Assert.True(tiles.Resize(1920, 1080));
        Assert.Equal((256, 8 * 5), (tiles.Side, tiles.Layers));
        // The most a control can be.
        tiles.Resize(16384, 16384);
        Assert.Equal((1024, 256), (tiles.Side, tiles.Layers));
    }

    [Fact]
    public void A_picture_that_is_the_same_allocates_nothing()
    {
        var tiles = new PictureTiles();
        var picture = Noise(600, 600, 1);
        tiles.Resize(600, 600);
        for (int i = 0; (i = tiles.NextChanged(picture, 2400, i, out _)) >= 0; i++) { }

        long least = long.MaxValue;
        for (int round = 0; round < 20; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            tiles.Resize(600, 600);
            tiles.NextChanged(picture, 2400, 0, out _);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, least);
    }
}
