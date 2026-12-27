using Godot;
using HultUI.Core.Rendering;
using HultUI.Rendering.Skia;

namespace GodotHello;

/// <summary>HultUI painted by the graphics card: <see cref="Direct3DSurface"/> or <see cref="OpenGLSurface"/>.</summary>
internal abstract class CardSurface : IRenderSurface
{
    /// <summary>Null where Godot draws with something neither of them knows: the control then takes another route.</summary>
    public static CardSurface? Create(SkiaTextServices text) => (CardSurface?)Direct3DSurface.Create(text) ?? OpenGLSurface.Create(text);

    /// <summary>Waits in Present for the graphics card to finish. For measuring only.</summary>
    public static bool WaitForPaint { get; set; }

    public abstract IRenderContext RenderContext { get; }
    public abstract IMeasureContext MeasureContext { get; }
    public int PixelWidth { get; protected set; }
    public int PixelHeight { get; protected set; }

    /// <summary>The texture Godot shows. Another one after each Resize.</summary>
    public Rid Texture { get; protected set; }

    /// <summary>Milliseconds this thread spent in the last frame's hand-over: Skia's flush and submit.</summary>
    public double LastSubmitMs { get; protected set; }

    /// <summary>HultUI is about to draw a frame.</summary>
    public virtual void Begin() { }
    public abstract void Resize(int widthPx, int heightPx, float scaleFactor);
    public abstract void Present();

    /// <summary>HultUI's part of Godot's frame is over, whether it drew or not.</summary>
    public virtual void End() { }

    /// <summary>What was painted is to be in what Godot shows.</summary>
    public virtual void HandOver() { }

    /// <summary>Once a frame. Skia keeps what it made for sizes that are gone, blurred shadows above all, up to its
    /// limit of 268 MB; what no frame has used for two seconds goes.</summary>
    public abstract void Tidy();
    public virtual double? CopyMs() => null;

    /// <summary>What Skia keeps for the next frames. With <paramref name="letGo"/> it first frees all it can.</summary>
    public abstract string Kept(bool letGo = false);

    /// <summary>The painted pixels, RGBA and premultiplied, read back from the graphics card. Waits for it.</summary>
    public abstract byte[] ReadPixels(int x, int y, int width, int height);
    public abstract void Dispose();
}
