using System.Runtime.InteropServices;
using HultUI.Testing;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>An OpenGL context as a game engine would have it, with no engine and nothing on the screen: Windows' (WGL), or
/// Linux' by EGL, by EGL with OpenGL ES, and by GLX where there is an X server.</summary>
internal sealed unsafe partial class OpenGLCard : GraphicsCard
{
    public static readonly string[] Kinds = ["opengl", "opengl-es", "opengl-glx"];

    private readonly string _kind;
    private readonly nint _display, _draws, _context;
    private readonly List<SkiaOpenGLContext> _made = [];

    /// <summary>Whether the driver says what was done wrong.</summary>
    public bool CanBeChecked { get; }
    public override string Name { get; }

    public static List<string> OfThisComputer()
    {
        List<string> found = [];
        foreach (string kind in Kinds)
        {
            using var card = Open(kind);
            if (card is not null) found.Add(kind);
        }
        return found;
    }

    /// <summary>Null where there is none of the kind. This thread has it.</summary>
    public static new OpenGLCard? Open(string kind)
    {
        try
        {
            var (display, draws, context) = OperatingSystem.IsWindows() ? kind == "opengl" ? OpenWgl() : default
                : !OperatingSystem.IsLinux() ? default : kind == "opengl-glx" ? OpenGlx() : OpenEgl(kind == "opengl-es");
            return context == 0 ? null : new OpenGLCard(kind, display, draws, context);
        }
        catch (DllNotFoundException) { return null; }
    }

    private OpenGLCard(string kind, nint display, nint draws, nint context)
    {
        (_kind, _display, _draws, _context) = (kind, display, draws, context);
        ToThisThread();
        var get = (delegate* unmanaged<uint, byte*>)Function("glGetString");
        string Text(uint what) => Marshal.PtrToStringUTF8((nint)get(what)) ?? "";
        Name = $"{Text(0x1F01)}, {kind} {Text(0x1F02)}";
        CanBeChecked = OpenGLMessages.Listen(Function);
    }

    public override void ToThisThread()
    {
        if (!Make(_draws, _context)) throw new InvalidOperationException($"{_kind}: this thread cannot have the host's context");
    }

    // Only from its own: for GLX to let go of EGL's ends the process.
    public override void LeaveThisThread()
    {
        if (Now != 0) Make(0, 0);
    }

    public bool Make(nint draws, nint context) =>
        OperatingSystem.IsWindows() ? wglMakeCurrent(draws, context) != 0
        : _kind == "opengl-glx" ? glXMakeContextCurrent(_display, draws, draws, context) != 0
        : eglBindAPI(_kind == "opengl-es" ? 0x30A0u : 0x30A2) != 0 && eglMakeCurrent(_display, 0, 0, context) != 0;

    /// <summary>The context this thread has.</summary>
    public nint Now => OperatingSystem.IsWindows() ? wglGetCurrentContext() : _kind == "opengl-glx" ? glXGetCurrentContext() : eglGetCurrentContext();

    public nint Context => _context;

    /// <summary>Skia's context, and on Windows what it draws to.</summary>
    public (nint Draws, nint Context) Of(SkiaOpenGLContext context)
    {
        context.Use();
        var its = (OperatingSystem.IsWindows() ? wglGetCurrentDC() : 0, Now);
        context.Done();
        return its;
    }

    public nint Function(string name)
    {
        if (!OperatingSystem.IsWindows()) return _kind == "opengl-glx" ? glXGetProcAddressARB(name) : eglGetProcAddress(name);
        nint found = wglGetProcAddress(name);
        return found != 0 ? found : NativeLibrary.TryGetExport(NativeLibrary.Load("opengl32.dll"), name, out found) ? found : 0;
    }

    public override SkiaCardContext NewContext() => NewContext(null);

    public SkiaOpenGLContext NewContext(Action<Action>? onHostsThread)
    {
        var made = SkiaOpenGLContext.TryCreate(onHostsThread) ?? throw new InvalidOperationException($"{Name}: no context for Skia");
        _made.Add(made);
        made.Use();
        OpenGLMessages.Listen(made.Function);
        made.Done();
        // Beside a host's thread it would stay here, and it may be prepared on another first.
        if (onHostsThread is not null) LeaveThisThread();
        return made;
    }

    public override List<string>? Broken()
    {
        if (!CanBeChecked) return null;
        List<string> said = [.. OpenGLMessages.Take(Function).Select(s => "the host's: " + s)];
        foreach (var context in _made)
        {
            if (context.Skia.Handle == 0) continue;
            context.Use();
            said.AddRange(OpenGLMessages.Take(context.Function));
            context.Done();
        }
        return said;
    }

    /// <summary>What OpenGL has for a fault: a setting there is not.</summary>
    public static void BreakARule(Func<string, nint> find) => ((delegate* unmanaged<uint, void>)find("glEnable"))(0xFFFF);

    /// <summary>What is left of the context this thread has after somebody loaded a picture and drew something with it.</summary>
    public static void UseWithoutAWord(Func<string, nint> find)
    {
        var active = (delegate* unmanaged<uint, void>)find("glActiveTexture");
        var bind = (delegate* unmanaged<uint, uint, void>)find("glBindTexture");
        for (uint unit = 0; unit < 8; unit++)
        {
            active(0x84C0 + unit);
            bind(OpenGLFunctions.Texture2D, 0);
        }
        // Where the bytes of a picture come from next: a buffer, empty, and not the program's memory.
        uint buffer;
        ((delegate* unmanaged<int, uint*, void>)find("glGenBuffers"))(1, &buffer);
        ((delegate* unmanaged<uint, uint, void>)find("glBindBuffer"))(0x88EC, buffer);   // GL_PIXEL_UNPACK_BUFFER
        ((delegate* unmanaged<uint, nint, void*, uint, void>)find("glBufferData"))(0x88EC, 64 * 64 * 4, null, 0x88E4);
        ((delegate* unmanaged<uint, void>)find("glUseProgram"))(0);
        ((delegate* unmanaged<uint, void>)find("glBindVertexArray"))(0);
        ((delegate* unmanaged<uint, uint, void>)find("glBindFramebuffer"))(0x8D40, 0);
        ((delegate* unmanaged<int, int, int, int, void>)find("glViewport"))(3, 5, 7, 9);
        ((delegate* unmanaged<uint, void>)find("glEnable"))(0x0B44);     // GL_CULL_FACE
        ((delegate* unmanaged<uint, void>)find("glCullFace"))(0x0408);   // GL_FRONT_AND_BACK
        ((delegate* unmanaged<byte, byte, byte, byte, void>)find("glColorMask"))(0, 0, 0, 0);
    }

    /// <summary>The top left of a texture, as a host reads it that knows nothing of Skia.</summary>
    public byte[] Read(ulong texture, int width, int height) => StartReading(texture, width, height)();

    /// <summary>Asks the card for it, and has the answer when it is asked for that.</summary>
    public Func<byte[]> StartReading(ulong texture, int width, int height)
    {
        var bindBuffer = (delegate* unmanaged<uint, uint, void>)Function("glBindBuffer");
        uint made;
        ((delegate* unmanaged<int, uint*, void>)Function("glGenBuffers"))(1, &made);
        uint buffer = made;
        bindBuffer(0x88EB, buffer);   // GL_PIXEL_PACK_BUFFER
        int size = width * height * 4;
        ((delegate* unmanaged<uint, nint, void*, uint, void>)Function("glBufferData"))(0x88EB, size, null, 0x88E1);
        var framebuffers = (delegate* unmanaged<int, uint*, void>)Function("glGenFramebuffers");
        var bind = (delegate* unmanaged<uint, uint, void>)Function("glBindFramebuffer");
        uint framebuffer;
        framebuffers(1, &framebuffer);
        bind(0x8D40, framebuffer);
        ((delegate* unmanaged<uint, uint, uint, uint, int, void>)Function("glFramebufferTexture2D"))(0x8D40, 0x8CE0, 0x0DE1, (uint)texture, 0);
        ((delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Function("glReadPixels"))(0, 0, width, height, 0x1908, 0x1401, null);
        bind(0x8D40, 0);
        ((delegate* unmanaged<int, uint*, void>)Function("glDeleteFramebuffers"))(1, &framebuffer);
        bindBuffer(0x88EB, 0);
        return () => Answer(buffer, size);
    }

    private byte[] Answer(uint buffer, int size)
    {
        var bindBuffer = (delegate* unmanaged<uint, uint, void>)Function("glBindBuffer");
        bindBuffer(0x88EB, buffer);
        void* mapped = ((delegate* unmanaged<uint, nint, nint, uint, void*>)Function("glMapBufferRange"))(0x88EB, 0, size, 0x1);
        var pixels = new Span<byte>(mapped, size).ToArray();
        ((delegate* unmanaged<uint, byte>)Function("glUnmapBuffer"))(0x88EB);
        bindBuffer(0x88EB, 0);
        ((delegate* unmanaged<int, uint*, void>)Function("glDeleteBuffers"))(1, &buffer);
        return pixels;
    }

    /// <summary>The settings Skia changes as it draws, in the context this thread has.</summary>
    public Dictionary<string, string> Settings()
    {
        var get = (delegate* unmanaged<uint, int*, void>)Function("glGetIntegerv");
        var said = new Dictionary<string, string>();
        int* values = stackalloc int[16];
        void Ask(string name, uint what, int count = 1)
        {
            new Span<int>(values, 16).Clear();
            get(what, values);
            said[name] = string.Join(' ', new Span<int>(values, count).ToArray());
        }
        Ask("viewport", 0x0BA2, 4);
        Ask("scissor", 0x0C10, 4);
        Ask("scissor test", 0x0C11);
        Ask("blend", 0x0BE2);
        Ask("blend source", 0x80C9);
        Ask("blend destination", 0x80C8);
        Ask("depth test", 0x0B71);
        Ask("cull", 0x0B44);
        Ask("colour mask", 0x0C23, 4);
        Ask("program", 0x8B8D);
        Ask("vertex array", 0x85B5);
        Ask("vertex buffer", 0x8894);
        Ask("active texture", 0x84E0);
        Ask("texture", 0x8069);
        Ask("framebuffer", 0x8CA6);
        Ask("reads from", 0x8CAA);
        Ask("bytes a row", 0x0CF2);
        Ask("row alignment", 0x0CF5);
        return said;
    }

    /// <summary>Everything the two contexts share: how many textures, buffers and programs there are.</summary>
    public (int Textures, int Buffers, int Programs) Shared()
    {
        int Count(string name)
        {
            var isOne = (delegate* unmanaged<uint, byte>)Function(name);
            int count = 0;
            for (uint i = 1; i < 5000; i++) count += isOne(i);
            return count;
        }
        return (Count("glIsTexture"), Count("glIsBuffer"), Count("glIsProgram"));
    }

    public bool IsTexture(ulong texture) => ((delegate* unmanaged<uint, byte>)Function("glIsTexture"))((uint)texture) != 0;

    public override void Dispose()
    {
        LeaveThisThread();
        if (OperatingSystem.IsWindows())
        {
            wglDeleteContext(_context);
            nint window = WindowFromDC(_draws);
            ReleaseDC(window, _draws);
            DestroyWindow(window);
        }
        else if (_kind == "opengl-glx")
        {
            glXDestroyContext(_display, _context);
            XCloseDisplay(_display);
        }
        // EGL has one of its display for the whole process, which another card may be on.
        else eglDestroyContext(_display, _context);
    }

    // ──── Windows ────

    private static (nint, nint, nint) OpenWgl()
    {
        // As the package makes its own: never shown, never active.
        nint window = CreateWindowExW(0x08000000, "STATIC", "", 0x80000000, 0, 0, 1, 1, 0, 0, 0, 0);
        nint dc = GetDC(window);
        byte* format = stackalloc byte[40];
        new Span<byte>(format, 40).Clear();
        *(ushort*)format = 40;
        *(ushort*)(format + 2) = 1;
        *(uint*)(format + 4) = 0x4 | 0x20 | 0x1;   // for a window, by OpenGL, in two buffers
        format[9] = 32;                            // bits of a colour
        format[23] = 24;                           // and of a depth
        SetPixelFormat(dc, ChoosePixelFormat(dc, format), format);
        nint old = wglCreateContext(dc), made = 0;
        if (old != 0 && wglMakeCurrent(dc, old) != 0)
        {
            // Windows' own OpenGL, on a computer without a card's, has none such.
            var create = (delegate* unmanaged<nint, nint, int*, nint>)wglGetProcAddress("wglCreateContextAttribsARB");
            int* asked = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0x2094, 2, 0 };
            if (create != null) made = create(dc, 0, asked);
        }
        wglMakeCurrent(0, 0);
        if (old != 0) wglDeleteContext(old);
        if (made != 0) return (0, dc, made);
        ReleaseDC(window, dc);
        DestroyWindow(window);
        return default;
    }

    [LibraryImport("opengl32.dll")] private static partial nint wglCreateContext(nint dc);
    [LibraryImport("opengl32.dll")] private static partial int wglMakeCurrent(nint dc, nint context);
    [LibraryImport("opengl32.dll")] private static partial nint wglGetCurrentContext();
    [LibraryImport("opengl32.dll")] private static partial nint wglGetCurrentDC();
    [LibraryImport("opengl32.dll")] private static partial int wglDeleteContext(nint context);
    [LibraryImport("opengl32.dll", StringMarshalling = StringMarshalling.Utf8)] private static partial nint wglGetProcAddress(string name);
    [LibraryImport("gdi32.dll")] private static partial int ChoosePixelFormat(nint dc, byte* format);
    [LibraryImport("gdi32.dll")] private static partial int SetPixelFormat(nint dc, int number, byte* format);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("user32.dll")] private static partial nint WindowFromDC(nint dc);
    [LibraryImport("user32.dll")] private static partial int DestroyWindow(nint window);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint extended, string kind, string title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint module, nint data);

    // ──── Linux ────

    private const string LibEGL = "libEGL.so.1", LibGL = "libGL.so.1", LibX11 = "libX11.so.6";

    // Mesa's display that is none.
    private static (nint, nint, nint) OpenEgl(bool es)
    {
        nint display = eglGetPlatformDisplay(0x31DD, 0, null);
        if (display == 0 || eglInitialize(display, null, null) == 0 || eglBindAPI(es ? 0x30A0u : 0x30A2) == 0) return default;
        int* asked = stackalloc int[] { 0x3033, 0x1, 0x3040, es ? 0x40 : 0x8, 0x3024, 8, 0x3021, 8, 0x3038 };
        nint config;
        int count = 0;
        if (eglChooseConfig(display, asked, &config, 1, &count) == 0 || count == 0) return default;
        int* version = stackalloc int[] { 0x3098, 3, 0x30FB, es ? 0 : 3, 0x3038 };
        return (display, 0, eglCreateContext(display, config, 0, version));
    }

    private static (nint, nint, nint) OpenGlx()
    {
        // Before anything else of X11, since a test makes a context current on another thread.
        XInitThreads();
        nint display = XOpenDisplay(0);
        if (display == 0) return default;
        int* asked = stackalloc int[] { 0x8010, 0x4, 0x8011, 0x1, 8, 8, 9, 8, 10, 8, 11, 8, 0 };   // for a pbuffer, in RGBA of 8 bits
        int count = 0;
        nint* configs = glXChooseFBConfig(display, 0, asked, &count);
        var create = (delegate* unmanaged<nint, nint, nint, int, int*, nint>)glXGetProcAddressARB("glXCreateContextAttribsARB");
        if (count > 0 && create != null)
        {
            int* version = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0x2094, 2, 0 };
            int* size = stackalloc int[] { 0x8041, 16, 0x8040, 16, 0 };
            nint context = create(display, configs[0], 0, 1, version);
            if (context != 0) return (display, glXCreatePbuffer(display, configs[0], size), context);
        }
        XCloseDisplay(display);
        return default;
    }

    [LibraryImport(LibEGL)] private static partial nint eglGetPlatformDisplay(uint platform, nint native, nint* asked);
    [LibraryImport(LibEGL)] private static partial int eglInitialize(nint display, int* major, int* minor);
    [LibraryImport(LibEGL)] private static partial int eglBindAPI(uint api);
    [LibraryImport(LibEGL)] private static partial int eglChooseConfig(nint display, int* asked, nint* configs, int room, int* count);
    [LibraryImport(LibEGL)] private static partial nint eglCreateContext(nint display, nint config, nint share, int* asked);
    [LibraryImport(LibEGL)] private static partial int eglDestroyContext(nint display, nint context);
    [LibraryImport(LibEGL)] private static partial int eglMakeCurrent(nint display, nint draw, nint read, nint context);
    [LibraryImport(LibEGL)] private static partial nint eglGetCurrentContext();
    [LibraryImport(LibEGL, StringMarshalling = StringMarshalling.Utf8)] private static partial nint eglGetProcAddress(string name);
    [LibraryImport(LibX11)] private static partial int XInitThreads();
    [LibraryImport(LibX11)] private static partial nint XOpenDisplay(nint name);
    [LibraryImport(LibX11)] private static partial int XCloseDisplay(nint display);
    [LibraryImport(LibGL)] private static partial nint* glXChooseFBConfig(nint display, int screen, int* asked, int* count);
    [LibraryImport(LibGL)] private static partial nint glXCreatePbuffer(nint display, nint config, int* asked);
    [LibraryImport(LibGL)] private static partial int glXMakeContextCurrent(nint display, nint draw, nint read, nint context);
    [LibraryImport(LibGL)] private static partial nint glXGetCurrentContext();
    [LibraryImport(LibGL)] private static partial void glXDestroyContext(nint display, nint context);
    [LibraryImport(LibGL, StringMarshalling = StringMarshalling.Utf8)] private static partial nint glXGetProcAddressARB(string name);
}
