using HultUI.Rendering.Skia;
using SkiaSharp;
using G = global::Godot;

namespace HultUI.Godot;

/// <summary>What the pictures of a kind share: the shader, in one form for each place a picture comes from.</summary>
internal sealed class PictureShader(string code) : IDisposable
{
    // The picture is a uniform of its own and not TEXTURE, and has no source_color hint: with HDR 2D on, Godot
    // decodes TEXTURE from sRGB as it samples, and decoding a premultiplied colour is wrong (decode(c * a) is not
    // decode(c) * a). Raw bytes in every renderer; the shader decodes them itself.
    //
    // COLOR comes in as the white texture times the control's modulate, which fades and tints Godot's own controls.
    public const string Canvas = """
        shader_type canvas_item;
        render_mode blend_premul_alpha, unshaded;

        uniform ivec2 pixels = ivec2(1);
        uniform bool linear_target = false;
        PICTURE

        void fragment() {
            vec4 tint = COLOR;
            vec4 c = pixel(clamp(ivec2(UV * vec2(pixels)), ivec2(0), pixels - 1));
            if (linear_target && c.a > 0.0) {
                vec3 s = c.rgb / c.a;
                s = mix(pow((s + vec3(0.055)) / 1.055, vec3(2.4)), s / 12.92, lessThan(s, vec3(0.04045)));
                c.rgb = s * c.a;
            }
            COLOR = vec4(c.rgb * tint.rgb * tint.a, c.a * tint.a);
        }
        """;

    // In the 3D world the picture is seen from any side and distance. Godot's textures of a picture that changes have no
    // smaller versions of it, and tiles could not be blended across their edges: so the shader takes the mean of what a
    // pixel of the screen covers. That is as many samples as the picture has pixels there, up to 8 by 8: the smaller a panel
    // is on the screen, the more for each pixel, and the fewer pixels. Close up a sample is between four pixels of the
    // picture. From three across on each is one of them: they lie so close that none is missed, and it is a quarter of the
    // work.
    //
    // Forward+ and Mobile take the colour in linear light. The Compatibility renderer takes sRGB, and decodes it itself.
    private const string World = """
        shader_type spatial;
        render_mode unshaded;

        uniform ivec2 pixels = ivec2(0);
        PICTURE

        vec4 between(vec2 at) {
            at = clamp(at - 0.5, vec2(0.0), vec2(pixels - 1));
            ivec2 a = ivec2(at);
            ivec2 b = min(a + 1, pixels - 1);
            vec2 part = at - vec2(a);
            return mix(mix(pixel(a), pixel(ivec2(b.x, a.y)), part.x), mix(pixel(ivec2(a.x, b.y)), pixel(b), part.x), part.y);
        }

        void fragment() {
            vec2 at = UV * vec2(pixels);
            vec2 right = dFdx(at);
            vec2 down = dFdy(at);
            vec4 c = vec4(0.0);
            if (pixels.x > 0) {
                ivec2 n = ivec2(clamp(ceil(vec2(length(right), length(down)) - 0.01), vec2(1.0), vec2(8.0)));
                for (int y = 0; y < n.y; y++)
                    for (int x = 0; x < n.x; x++)
                    {
                        vec2 here = at + right * ((float(x) + 0.5) / float(n.x) - 0.5) + down * ((float(y) + 0.5) / float(n.y) - 0.5);
                        c += n.x + n.y < 6 ? between(here) : pixel(clamp(ivec2(here), ivec2(0), pixels - 1));
                    }
                c /= float(n.x * n.y);
            }
            vec3 s = c.a > 0.0 ? c.rgb / c.a : vec3(0.0);
            ALBEDO = OUTPUT_IS_SRGB ? s : mix(pow((s + vec3(0.055)) / 1.055, vec3(2.4)), s / 12.92, lessThan(s, vec3(0.04045)));
            SEE_THROUGH
        }
        """;

    /// <summary>For the 3D world. One that is not see-through is as solid as a wall to Godot, which draws those first and
    /// knows what is behind them.</summary>
    public static string InWorld(bool seeThrough) => World.Replace("SEE_THROUGH", seeThrough ? "ALPHA = c.a;" : "");

    private const string Tiles = """
        uniform sampler2DArray tiles : filter_nearest, repeat_disable;
        uniform int side = 256;
        uniform int columns = 1;
        uniform bool swap_red_blue = true;

        vec4 pixel(ivec2 at) {
            ivec2 tile = at / side;
            vec4 c = texelFetch(tiles, ivec3(at - tile * side, tile.y * columns + tile.x), 0);
            return swap_red_blue ? c.bgra : c;
        }
        """;

    private const string OnCard = """
        uniform sampler2D picture : filter_nearest, repeat_disable;

        vec4 pixel(ivec2 at) {
            return texelFetch(picture, at, 0);
        }
        """;

    public G.Shader OfTiles { get; } = new() { Code = code.Replace("PICTURE", Tiles) };
    public G.Shader OfTexture { get; } = new() { Code = code.Replace("PICTURE", OnCard) };

    public void Dispose()
    {
        OfTiles.Dispose();
        OfTexture.Dispose();
    }
}

/// <summary>What HultUI drew, in Godot: a texture, and the material that shows it. The texture is what was drawn on the
/// graphics card or a copy of it (<see cref="CardTexture"/>), or tiles of what was drawn in memory.</summary>
internal class GodotPicture(PictureShader shader) : IDisposable
{
    private PictureShader _shader = shader;
    private readonly G.ShaderMaterial _material = new() { Shader = shader.OfTiles };
    private PictureTiles _tiles = new();
    private G.Texture2DArray? _texture;
    private CardTexture? _onCard;

    public G.ShaderMaterial Material => _material;

    /// <summary>Another picture was handed over. A game that draws only changes (low processor mode) does not count what was
    /// done on the card as one: whoever shows it has to.</summary>
    protected bool Changed { get; set; }

    public PictureShader Shader
    {
        set
        {
            if (value == _shader) return;
            _shader = value;
            _material.Shader = _onCard is null ? value.OfTiles : value.OfTexture;
        }
    }

    /// <summary>The size of the picture Godot has, in pixels; 0 before the first.</summary>
    public G.Vector2I Size { get; private set; }

    /// <summary>How many pictures were handed over, and the bytes of the last.</summary>
    public int Uploads { get; private set; }
    public long LastBytes { get; private set; }

    /// <summary>Hands the frame just drawn on the card to Godot, on the card.</summary>
    public void Show(SkiaCardRenderSurface drawn, GodotCard card)
    {
        if (_onCard is null)
        {
            _onCard = card.NewTexture();
            _material.Shader = _shader.OfTexture;
            _texture?.Dispose();
            _texture = null;
            _tiles = new PictureTiles();
        }
        bool another = _onCard.Show(drawn, _material, Names.Picture);
        OnceMore = another && card.MayLoseTheFirst;
        var size = new G.Vector2I(drawn.PixelWidth, drawn.PixelHeight);
        if (size != Size) _material.SetShaderParameter(Names.Pixels, size);
        Size = size;
        LastBytes = 0;
        Uploads++;
        Changed = true;
    }

    /// <summary>The picture Godot has may have been lost on its way: <see cref="ShowOnceMore"/>, in the next frame.</summary>
    public bool OnceMore { get; private set; }

    /// <summary>The same picture again.</summary>
    public void ShowOnceMore(SkiaCardRenderSurface drawn)
    {
        OnceMore = false;
        drawn.Present();
        _onCard?.Show(drawn, _material, Names.Picture);
        Changed = true;
    }

    /// <summary>Hands the frame just drawn in memory to Godot: the tiles of it that are new.</summary>
    public unsafe void Show(SkiaRasterRenderSurface drawn)
    {
        if (!drawn.PeekPixels(out nint pixels, out int stride)) return;
        OnceMore = false;
        if (_onCard is not null)
        {
            _onCard.Dispose();
            _onCard = null;
            _material.Shader = _shader.OfTiles;
            Size = G.Vector2I.Zero;     // every parameter anew
            Changed = true;
        }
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
            // An image for each: where Godot draws on a thread of its own, that thread looks into it later.
            using var image = G.Image.CreateFromData(_tiles.Side, _tiles.Side, false, G.Image.Format.Rgba8, tile);
            _texture!.UpdateLayer(image, i);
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
        SetTexture(_material, Names.Tiles, _texture);
        _material.SetShaderParameter(Names.Side, _tiles.Side);
        old?.Dispose();
    }

    // The Variant holds the texture too: left to the garbage collector, for as long as that takes. As the game ends it may be
    // the collector's thread that lets go last, and Godot then finds a texture that was never freed.
    internal static void SetTexture(G.ShaderMaterial material, G.StringName name, G.Texture texture)
    {
        using G.Variant value = texture;
        material.SetShaderParameter(name, value);
    }

    /// <summary>What Godot shows.</summary>
    internal G.Texture? Texture => _onCard is null ? _texture : _onCard.Texture;

    public virtual void Dispose()
    {
        _material.Dispose();
        _texture?.Dispose();
        _onCard?.Dispose();
    }

    protected static class Names
    {
        public static readonly G.StringName Picture = "picture", Tiles = "tiles", Pixels = "pixels", Side = "side", Columns = "columns",
            SwapRedBlue = "swap_red_blue", LinearTarget = "linear_target";
    }
}

/// <summary>One control's picture, on a canvas item of its own under the control's.</summary>
/// <remarks>Its own, so that the control's material and <c>_Draw</c> are free for the game.</remarks>
internal sealed class ControlPicture : GodotPicture
{
    private readonly G.Rid _white;
    private readonly G.Rid _item;
    private G.Rect2 _place;
    private G.Color _tint;
    private bool _linearTarget;

    // White is a texture for Godot to stretch over the picture.
    public ControlPicture(HultUIControl control, PictureShader shader, G.Texture2D white) : base(shader)
    {
        _white = white.GetRid();
        _item = G.RenderingServer.CanvasItemCreate();
        G.RenderingServer.CanvasItemSetParent(_item, control.GetCanvasItem());
        G.RenderingServer.CanvasItemSetMaterial(_item, Material.GetRid());
        // Under the control's children, which count from 0.
        G.RenderingServer.CanvasItemSetDrawIndex(_item, -1);
    }

    /// <summary>Godot mixes colours in linear light here, as Forward+ and Mobile do with HDR 2D on.</summary>
    public bool LinearTarget
    {
        set
        {
            if (value == _linearTarget) return;
            _linearTarget = value;
            Material.SetShaderParameter(Names.LinearTarget, value);
        }
    }

    /// <summary>Shows the picture in <paramref name="place"/>, in the control's units, and tinted by its own
    /// <c>SelfModulate</c>, which Godot hands on to nothing in the control. <c>Modulate</c> it does.</summary>
    public void Place(G.Rect2 place, G.Color tint)
    {
        if ((!Changed && place == _place && tint == _tint) || Size == G.Vector2I.Zero) return;
        Changed = false;
        _place = place;
        _tint = tint;
        G.RenderingServer.CanvasItemClear(_item);
        G.RenderingServer.CanvasItemAddTextureRect(_item, place, _white, tile: false, tint);
    }

    public override void Dispose()
    {
        G.RenderingServer.FreeRid(_item);
        base.Dispose();
    }
}

/// <summary>A panel's picture in the 3D world: its material is on the panel's mesh.</summary>
internal sealed class PanelPicture(PictureShader shader) : GodotPicture(shader)
{
    /// <summary>After each frame.</summary>
    public void Show()
    {
        if (!Changed) return;
        Changed = false;
        Material.SetShaderParameter(Names.Pixels, Size);
    }
}
