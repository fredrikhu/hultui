using System.Runtime.InteropServices;
using HultUI.Core.Rendering;

namespace HultUI.Rendering.Skia;

// What the windows that own an OpenGL context share for losing it and making another (docs/THREADING.md,
// When the graphics driver restarts): SDL3Window, and HultUI.WinForms' control.

/// <summary>Whether the GPU was reset under the OpenGL context that is current.</summary>
internal static unsafe class GLResetStatus
{
    private const uint GL_EXTENSIONS = 0x1F03, GL_NUM_EXTENSIONS = 0x821D,
        GL_RESET_NOTIFICATION_STRATEGY = 0x8256, GL_LOSE_CONTEXT_ON_RESET = 0x8252;

    /// <summary>
    /// The current context's <c>glGetGraphicsResetStatus</c>, which answers 0 while the context lives, or
    /// null where it could only ever say that: the context was not made to be lost on a reset.
    /// </summary>
    public static delegate* unmanaged<uint> Find(Func<string, nint> resolve)
    {
        var getIntegerv = (delegate* unmanaged<uint, int*, void>)resolve("glGetIntegerv");
        var getStringi = (delegate* unmanaged<uint, uint, byte*>)resolve("glGetStringi");
        if (getIntegerv == null || getStringi == null) return null;
        // By the extension list and not by the address: GLX and EGL give one for any name. The
        // strategy is asked only where there is an extension to ask for, or it would be a GL error.
        int count = 0;
        getIntegerv(GL_NUM_EXTENSIONS, &count);
        string? name = null;
        for (uint i = 0; i < count; i++)
        {
            switch (Marshal.PtrToStringUTF8((nint)getStringi(GL_EXTENSIONS, i)))
            {
                case "GL_ARB_robustness": name = "glGetGraphicsResetStatusARB"; break;
                case "GL_KHR_robustness": name ??= OperatingSystem.IsAndroid() ? "glGetGraphicsResetStatusKHR" : "glGetGraphicsResetStatus"; break;
                case "GL_EXT_robustness": name ??= "glGetGraphicsResetStatusEXT"; break;
            }
        }
        if (name is null) return null;
        int strategy = 0;
        getIntegerv(GL_RESET_NOTIFICATION_STRATEGY, &strategy);
        return strategy == GL_LOSE_CONTEXT_ON_RESET ? (delegate* unmanaged<uint>)resolve(name) : null;
    }
}

/// <summary>In place of a window's surface between lost graphics and new ones: measures text and draws
/// nothing.</summary>
internal sealed class NoSurface(IMeasureContext measure) : IRenderSurface
{
    public IRenderContext RenderContext =>
        throw new InvalidOperationException("The window's graphics were lost, and there are no new ones yet.");
    public IMeasureContext MeasureContext => measure;
    public void Resize(int widthPx, int heightPx, float scaleFactor) { }
    public bool BeginFrame() => false;
    public void Present() { }
    public void Dispose() { }
}
