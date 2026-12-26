using HultUI.Rendering.Skia;
using SkiaSharp;
using G = global::Godot;

namespace HultUI.Godot;

/// <summary>What every <see cref="ControlPicture"/> shares: the shader, and a texture for Godot to stretch over it.</summary>
internal sealed class PictureShader : IDisposable
{
    // The tiles are a uniform of their own and not TEXTURE, and have no source_color hint: with HDR 2D on, Godot
    // decodes TEXTURE from sRGB as it samples, and decoding a premultiplied colour is wrong (decode(c * a) is not
    // decode(c) * a). Raw bytes in every renderer; the shader decodes them itself.
    //
    // COLOR comes in as the white texture times the control's modulate, which fades and tints Godot's own controls.
    private const string Code = """
        shader_type canvas_item;
        render_mode blend_premul_alpha, unshaded;

        uniform sampler2DArray tiles : filter_nearest, repeat_disable;
        uniform ivec2 pixels = ivec2(1);
        uniform int side = 256;
        uniform int columns = 1;
        uniform bool swap_red_blue = true;
        uniform bool linear_target = false;

        void fragment() {
            vec4 tint = COLOR;
            ivec2 at = clamp(ivec2(UV * vec2(pixels)), ivec2(0), pixels - 1);
            ivec2 tile = at / side;
            vec4 c = texelFetch(tiles, ivec3(at - tile * side, tile.y * columns + tile.x), 0);
            if (swap_red_blue) {
                c.rgb = c.bgr;
            }
            if (linear_target && c.a > 0.0) {
                vec3 s = c.rgb / c.a;
                s = mix(pow((s + vec3(0.055)) / 1.055, vec3(2.4)), s / 12.92, lessThan(s, vec3(0.04045)));
                c.rgb = s * c.a;
            }
            COLOR = vec4(c.rgb * tint.rgb * tint.a, c.a * tint.a);
        }
        """;

    public PictureShader()
    {
        Shader = new G.Shader { Code = Code };
        using var white = G.Image.CreateEmpty(1, 1, false, G.Image.Format.Rgba8);
        white.Fill(G.Colors.White);
        White = G.ImageTexture.CreateFromImage(white);
    }

    public G.Shader Shader { get; }
    public G.ImageTexture White { get; }

    public void Dispose()
    {
        White.Dispose();
        Shader.Dispose();
    }
}

/// <summary>One control's picture in Godot: the texture, and a canvas item of its own under the control's.</summary>
/// <remarks>Its own canvas item, so that the control's material and <c>_Draw</c> are free for the game.</remarks>
internal sealed class ControlPicture : IDisposable
{
    private readonly PictureShader _shader;
    private readonly G.ShaderMaterial _material;
    private readonly G.Rid _item;
    private readonly PictureTiles _tiles = new();
    private readonly G.Image _tile = new();
    private G.Texture2DArray? _texture;
    private G.Rect2 _place;
    private G.Color _tint;
    private bool _linearTarget;

    public ControlPicture(HultUIControl control, PictureShader shader)
    {
        _shader = shader;
        _material = new G.ShaderMaterial { Shader = shader.Shader };
        _item = G.RenderingServer.CanvasItemCreate();
        G.RenderingServer.CanvasItemSetParent(_item, control.GetCanvasItem());
        G.RenderingServer.CanvasItemSetMaterial(_item, _material.GetRid());
        // Under the control's children, which count from 0.
        G.RenderingServer.CanvasItemSetDrawIndex(_item, -1);
    }

    /// <summary>The size of the picture Godot has, in pixels; 0 before the first.</summary>
    public G.Vector2I Size { get; private set; }

    /// <summary>How many pictures were handed over, and the bytes of the last.</summary>
    public int Uploads { get; private set; }
    public long LastBytes { get; private set; }

    /// <summary>Godot mixes colours in linear light here, as Forward+ and Mobile do with HDR 2D on.</summary>
    public bool LinearTarget
    {
        set
        {
            if (value == _linearTarget) return;
            _linearTarget = value;
            _material.SetShaderParameter(Names.LinearTarget, value);
        }
    }

    /// <summary>Shows the picture in <paramref name="place"/>, in the control's units, and tinted by its own
    /// <c>SelfModulate</c>, which Godot hands on to nothing in the control. <c>Modulate</c> it does.</summary>
    public void Place(G.Rect2 place, G.Color tint)
    {
        if ((place == _place && tint == _tint) || Size == G.Vector2I.Zero) return;
        _place = place;
        _tint = tint;
        G.RenderingServer.CanvasItemClear(_item);
        G.RenderingServer.CanvasItemAddTextureRect(_item, place, _shader.White.GetRid(), tile: false, tint);
    }

    /// <summary>Hands the frame just drawn to Godot: the tiles of it that are new.</summary>
    public unsafe void Upload(SkiaRasterRenderSurface drawn)
    {
        if (!drawn.PeekPixels(out nint pixels, out int stride)) return;
        var size = new G.Vector2I(drawn.PixelWidth, drawn.PixelHeight);
        if (_tiles.Resize(size.X, size.Y)) MakeTexture();
        if (size != Size)
        {
            Size = size;
            _material.SetShaderParameter(Names.Pixels, size);
            _material.SetShaderParameter(Names.Columns, _tiles.Columns);
            _material.SetShaderParameter(Names.SwapRedBlue, drawn.PixelColorType == SKColorType.Bgra8888);
        }

        var picture = new ReadOnlySpan<byte>((void*)pixels, stride * size.Y);
        LastBytes = 0;
        Uploads++;
        for (int i = 0; (i = _tiles.NextChanged(picture, stride, i, out byte[] tile)) >= 0; i++)
        {
            _tile.SetData(_tiles.Side, _tiles.Side, false, G.Image.Format.Rgba8, tile);
            _texture!.UpdateLayer(_tile, i);
            LastBytes += tile.Length;
        }
    }

    // Skia draws in the order blue, green, red, which is fastest for it, and Godot's images have no such format: the
    // bytes go in under the name RGBA, and the shader puts them right.
    private void MakeTexture()
    {
        using var empty = G.Image.CreateEmpty(_tiles.Side, _tiles.Side, false, G.Image.Format.Rgba8);
        var layers = new G.Collections.Array<G.Image>();
        for (int i = 0; i < _tiles.Layers; i++) layers.Add(empty);
        var old = _texture;
        _texture = new G.Texture2DArray();
        _texture.CreateFromImages(layers);
        ((G.Collections.Array)layers).Dispose();
        _material.SetShaderParameter(Names.Tiles, _texture);
        _material.SetShaderParameter(Names.Side, _tiles.Side);
        old?.Dispose();
    }

    public void Dispose()
    {
        G.RenderingServer.FreeRid(_item);
        _material.Dispose();
        _texture?.Dispose();
        _tile.Dispose();
    }

    private static class Names
    {
        public static readonly G.StringName Tiles = "tiles", Pixels = "pixels", Side = "side", Columns = "columns",
            SwapRedBlue = "swap_red_blue", LinearTarget = "linear_target";
    }
}
