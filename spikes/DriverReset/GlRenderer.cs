using SDL;
using static SDL.SDL3;

namespace DriverReset;

/// <summary>A context with a texture and a framebuffer of some size, so that there is memory to lose.</summary>
internal sealed unsafe class GlRenderer
{
    private const int Side = 1024;
    private const uint Framebuffer = 0x8D40, ReadFramebuffer = 0x8CA8, DrawFramebuffer = 0x8CA9, Texture2D = 0x0DE1,
        Rgba8 = 0x8058, ColorAttachment0 = 0x8CE0, ColorBufferBit = 0x4000, Rgba = 0x1908, UnsignedByte = 0x1401;

    public SDL_Window* Window { get; private init; }
    private SDL_GLContextState* _context;
    private uint _texture, _framebuffer;

    private delegate* unmanaged<uint> _getError, _status;
    private delegate* unmanaged<int, uint*, void> _genTextures, _genFramebuffers;
    private delegate* unmanaged<uint, uint, void> _bindTexture, _bindFramebuffer;
    private delegate* unmanaged<uint, int, uint, int, int, void> _texStorage2D;
    private delegate* unmanaged<uint, uint, uint, uint, int, void> _framebufferTexture2D;
    private delegate* unmanaged<float, float, float, float, void> _clearColor;
    private delegate* unmanaged<uint, void> _clear;
    private delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> _blit;
    private delegate* unmanaged<int, int, int, int, uint, uint, void*, void> _readPixels;
    private delegate* unmanaged<uint, byte*> _getString;

    public static GlRenderer? Create(SDL_Window* window, bool notify)
    {
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 4);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 5);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_RESET_NOTIFICATION, notify ? 1 : 0);
        var made = new GlRenderer { Window = window };
        if (!Log.Step("SDL_GL_CreateContext", () =>
            (made._context = SDL_GL_CreateContext(window)) != null ? "made" : $"FAILED {SDL_GetError()}").StartsWith('m'))
            return null;
        if (!Log.Step("SDL_GL_MakeCurrent", () => (bool)SDL_GL_MakeCurrent(window, made._context))) return null;
        SDL_GL_SetSwapInterval(0);
        made.Load();
        Log.Step("textures", made.MakeTexture);
        return made;
    }

    private static nint P(string name) => SDL_GL_GetProcAddress(name);

    private void Load()
    {
        _getError = (delegate* unmanaged<uint>)P("glGetError");
        _status = (delegate* unmanaged<uint>)P("glGetGraphicsResetStatus");
        if (_status == null) _status = (delegate* unmanaged<uint>)P("glGetGraphicsResetStatusARB");
        _genTextures = (delegate* unmanaged<int, uint*, void>)P("glGenTextures");
        _genFramebuffers = (delegate* unmanaged<int, uint*, void>)P("glGenFramebuffers");
        _bindTexture = (delegate* unmanaged<uint, uint, void>)P("glBindTexture");
        _bindFramebuffer = (delegate* unmanaged<uint, uint, void>)P("glBindFramebuffer");
        _texStorage2D = (delegate* unmanaged<uint, int, uint, int, int, void>)P("glTexStorage2D");
        _framebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)P("glFramebufferTexture2D");
        _clearColor = (delegate* unmanaged<float, float, float, float, void>)P("glClearColor");
        _clear = (delegate* unmanaged<uint, void>)P("glClear");
        _blit = (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)P("glBlitFramebuffer");
        _readPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)P("glReadPixels");
        _getString = (delegate* unmanaged<uint, byte*>)P("glGetString");
        Log.Say($"  {new string((sbyte*)_getString(0x1F01))}");
    }

    private void MakeTexture()
    {
        uint id;
        _genTextures(1, &id);
        _bindTexture(Texture2D, _texture = id);
        _texStorage2D(Texture2D, 1, Rgba8, Side, Side);
        _genFramebuffers(1, &id);
        _bindFramebuffer(Framebuffer, _framebuffer = id);
        _framebufferTexture2D(Framebuffer, ColorAttachment0, Texture2D, _texture, 0);
    }

    public void MakeCurrent() => SDL_GL_MakeCurrent(Window, _context);

    /// <summary>A frame in one colour, by way of the texture. Whether the swap said yes.</summary>
    public bool Draw((byte R, byte G, byte B) color)
    {
        int w, h;
        SDL_GetWindowSizeInPixels(Window, &w, &h);
        Log.Doing = "glClear and glBlitFramebuffer";
        _bindFramebuffer(Framebuffer, _framebuffer);
        _clearColor(color.R / 255f, color.G / 255f, color.B / 255f, 1);
        _clear(ColorBufferBit);
        _bindFramebuffer(DrawFramebuffer, 0);
        _blit(0, 0, Side, Side, 0, 0, w, h, ColorBufferBit, 0x2600);
        Log.Doing = "SwapBuffers";
        return SDL_GL_SwapWindow(Window);
    }

    public uint Status()
    {
        Log.Doing = "glGetGraphicsResetStatus";
        return Simulation.IsReset ? 0x8255 : _status();
    }

    public uint Error() => _getError();

    public (byte, byte, byte) Read()
    {
        uint pixel = 0;
        Log.Doing = "glReadPixels";
        _bindFramebuffer(ReadFramebuffer, _framebuffer);
        _readPixels(Side / 2, Side / 2, 1, 1, Rgba, UnsignedByte, &pixel);
        return ((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
    }

    public void Destroy()
    {
        Log.Step("SDL_GL_MakeCurrent(none)", () => (bool)SDL_GL_MakeCurrent(Window, null));
        Log.Step("SDL_GL_DestroyContext", () => (bool)SDL_GL_DestroyContext(_context));
    }
}
