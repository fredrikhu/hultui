using Godot;

namespace GodotHello;

/// <summary>The ways to get HultUI's picture into a Godot texture: plan 26 §4.3 for one drawn on the CPU, §4.7 for the GPU.</summary>
public enum UploadRoute
{
    /// <summary>ImageTexture.Update. Works in every renderer; the bytes are BGRA under the name RGBA8.</summary>
    Image,

    /// <summary>Only what changed: the picture as tiles, each a layer of one texture array. Works in every renderer.</summary>
    Tiles,

    /// <summary>RenderingDevice.TextureUpdate into a real BGRA texture. Forward+ and Mobile only.</summary>
    Device,

    /// <summary>Painted by the graphics card; see <see cref="Direct3DSurface"/> and <see cref="OpenGLSurface"/>.</summary>
    Gpu,
}

/// <summary>The texture a HultUI control shows, and the shader that shows it.</summary>
internal sealed class UiTexture : IDisposable
{
    // The sampler is a uniform of its own and not TEXTURE, and has no source_color hint: with HDR 2D on,
    // Godot decodes TEXTURE from sRGB as it samples, and decoding a premultiplied colour is wrong
    // (decode(c * a) is not decode(c) * a). Raw bytes in every renderer; the shader decodes them itself.
    private const string Code = """
        shader_type canvas_item;
        render_mode blend_premul_alpha, unshaded;

        const int TILE = 256;
        uniform sampler2D ui : filter_nearest, repeat_disable;
        uniform sampler2DArray tiles : filter_nearest, repeat_disable;
        uniform bool tiled = false;
        uniform ivec2 pixels;
        uniform int columns = 1;
        uniform bool swap_red_blue = true;
        uniform bool linear_target = false;

        void fragment() {
            vec4 c;
            if (tiled) {
                ivec2 at = min(ivec2(UV * vec2(pixels)), pixels - 1);
                ivec2 tile = at / TILE;
                c = texelFetch(tiles, ivec3(at - tile * TILE, tile.y * columns + tile.x), 0);
            } else {
                c = texture(ui, UV);
            }
            if (swap_red_blue) {
                c.rgb = c.bgr;
            }
            if (linear_target && c.a > 0.0) {
                vec3 s = c.rgb / c.a;
                s = mix(pow((s + vec3(0.055)) / 1.055, vec3(2.4)), s / 12.92, lessThan(s, vec3(0.04045)));
                c.rgb = s * c.a;
            }
            COLOR = c;
        }
        """;

    private readonly UploadRoute _route;
    private Image? _image;
    private ImageTexture? _imageTexture;
    private RenderingDevice? _device;
    private Rid _deviceTexture;
    private Texture2Drd? _deviceView;
    private int _width;
    private int _height;

    public UiTexture(UploadRoute route)
    {
        // Compatibility has no RenderingDevice.
        _device = route == UploadRoute.Device ? RenderingServer.GetRenderingDevice() : null;
        _route = route == UploadRoute.Device && _device is null ? UploadRoute.Image : route;
        Material = new ShaderMaterial { Shader = new Shader { Code = Code } };
        Material.SetShaderParameter("swap_red_blue", _route != UploadRoute.Device);
        Material.SetShaderParameter("tiled", _route == UploadRoute.Tiles);
    }

    public UploadRoute Route => _route;
    public ShaderMaterial Material { get; }

    /// <summary>Shows a texture the graphics card painted: nothing to upload, and red and blue in Godot's order.</summary>
    public bool Show(Rid painted)
    {
        LastBytes = 0;
        if (_painted == painted) return false;
        _painted = painted;
        if (RenderingServer.GetRenderingDevice() is null)
        {
            // OpenGL: Godot has no resource over a texture that only its RenderingServer knows, so the material gets
            // it there. The canvas needs a texture to stretch over the rectangle; the shader reads the other one.
            _imageTexture ??= ImageTexture.CreateFromImage(Image.CreateEmpty(1, 1, false, Image.Format.Rgba8));
            RenderingServer.MaterialSetParam(Material.GetRid(), "ui", painted);
        }
        else
        {
            _deviceView ??= new Texture2Drd();
            _deviceView.TextureRdRid = painted;
            Material.SetShaderParameter("ui", _deviceView);
        }
        Material.SetShaderParameter("swap_red_blue", false);
        return true;
    }

    /// <summary>Lets go of it before it is freed.</summary>
    public void ForgetPainted()
    {
        if (_deviceView is not null) _deviceView.TextureRdRid = default;
        else if (_painted.IsValid) RenderingServer.MaterialSetParam(Material.GetRid(), "ui", default(Rid));
        _painted = default;
    }

    private Rid _painted;
    public Texture2D? Texture => _deviceView is { } view ? view : _imageTexture;

    /// <summary>Bytes handed to Godot by the last upload.</summary>
    public long LastBytes { get; private set; }

    public bool LinearTarget
    {
        set => Material.SetShaderParameter("linear_target", value);
    }

    /// <summary>Hands one frame over. True when the texture object is a new one, so the control has to draw again.</summary>
    public bool Upload(ReadOnlySpan<byte> bgra, int width, int height)
    {
        bool fresh = Texture is null || width != _width || height != _height;
        _width = width;
        _height = height;
        LastBytes = bgra.Length;
        if (_route == UploadRoute.Tiles)
        {
            UploadTiles(bgra, width, height, fresh);
            return fresh;
        }
        if (_route == UploadRoute.Image)
        {
            _image ??= new Image();
            _image.SetData(width, height, false, Image.Format.Rgba8, bgra);
            if (_imageTexture is null) _imageTexture = ImageTexture.CreateFromImage(_image);
            else if (fresh) _imageTexture.SetImage(_image);
            else _imageTexture.Update(_image);
        }
        else
        {
            if (fresh)
            {
                FreeDeviceTexture();
                var format = new RDTextureFormat
                {
                    Width = (uint)width,
                    Height = (uint)height,
                    Format = RenderingDevice.DataFormat.B8G8R8A8Unorm,
                    UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
                };
                _deviceTexture = _device!.TextureCreate(format, new RDTextureView());
                _deviceView ??= new Texture2Drd();
                _deviceView.TextureRdRid = _deviceTexture;
            }
            _device!.TextureUpdate(_deviceTexture, 0, bgra);
        }
        if (fresh) Material.SetShaderParameter("ui", Texture!);
        return fresh;
    }

    private const int Tile = 256;
    private Texture2DArray? _array;
    private byte[][] _tiles = [];   // what Godot has of each, to compare with

    private void UploadTiles(ReadOnlySpan<byte> bgra, int width, int height, bool fresh)
    {
        int columns = (width + Tile - 1) / Tile, rows = (height + Tile - 1) / Tile, stride = width * 4;
        if (fresh)
        {
            _tiles = new byte[columns * rows][];
            var images = new Godot.Collections.Array<Image>();
            for (int i = 0; i < _tiles.Length; i++)
            {
                _tiles[i] = new byte[Tile * Tile * 4];
                images.Add(Image.CreateEmpty(Tile, Tile, false, Image.Format.Rgba8));
            }
            _array?.Dispose();
            _array = new Texture2DArray();
            _array.CreateFromImages(images);
            // The canvas needs a texture to stretch over the rectangle; the shader reads the array instead.
            _imageTexture ??= ImageTexture.CreateFromImage(Image.CreateEmpty(1, 1, false, Image.Format.Rgba8));
            Material.SetShaderParameter("tiles", _array);
            Material.SetShaderParameter("pixels", new Vector2I(width, height));
            Material.SetShaderParameter("columns", columns);
        }
        LastBytes = 0;
        for (int i = 0; i < _tiles.Length; i++)
        {
            int left = i % columns * Tile, top = i / columns * Tile;
            int bytes = Math.Min(Tile, width - left) * 4, lines = Math.Min(Tile, height - top);
            var held = _tiles[i];
            int y = 0;
            while (y < lines && bgra.Slice((top + y) * stride + left * 4, bytes).SequenceEqual(held.AsSpan(y * Tile * 4, bytes))) y++;
            if (y == lines) continue;
            for (; y < lines; y++) bgra.Slice((top + y) * stride + left * 4, bytes).CopyTo(held.AsSpan(y * Tile * 4));
            // One each: with a render thread of its own, Godot reads it later.
            using var image = Image.CreateFromData(Tile, Tile, false, Image.Format.Rgba8, held);
            _array!.UpdateLayer(image, i);
            LastBytes += held.Length;
        }
    }

    private void FreeDeviceTexture()
    {
        if (!_deviceTexture.IsValid) return;
        if (_deviceView is not null) _deviceView.TextureRdRid = default;
        _device!.FreeRid(_deviceTexture);
        _deviceTexture = default;
    }

    public void Dispose()
    {
        FreeDeviceTexture();
        _deviceView?.Dispose();
        _array?.Dispose();
        _imageTexture?.Dispose();
        _image?.Dispose();
        Material.Dispose();
    }
}
