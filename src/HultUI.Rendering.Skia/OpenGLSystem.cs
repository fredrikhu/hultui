using System.Runtime.InteropServices;

namespace HultUI.Rendering.Skia;

/// <summary>What ties an OpenGL context to a thread, for <see cref="SkiaOpenGLContext"/>: Windows' WGL, or GLX or EGL on
/// Linux.</summary>
internal abstract unsafe partial class OpenGLSystem
{
    /// <summary>A context, and what it draws to and reads from; all zeros for none.</summary>
    public readonly record struct Bound(nint Display, nint Draw, nint Read, nint Context);

    /// <summary>The one whose context this thread has now; null for none, or for one that is out of reach: ANGLE's, which a
    /// program carries inside itself.</summary>
    public static OpenGLSystem? Here()
    {
        if (OperatingSystem.IsWindows()) return wglGetCurrentContext() != 0 ? new Wgl() : null;
        if (!OperatingSystem.IsLinux()) return null;
        try { if (glXGetCurrentContext() != 0) return new Glx(); }
        catch (DllNotFoundException) { }
        try { if (eglGetCurrentContext() is not 0 and var context) return new Egl(eglGetCurrentDisplay(), context); }
        catch (DllNotFoundException) { }
        return null;
    }

    /// <summary>OpenGL ES, whose functions Skia takes in another way.</summary>
    public virtual bool IsEs => false;

    /// <summary>What this thread has.</summary>
    public abstract Bound Now { get; }

    /// <summary>Gives this thread a context, or none. False when the system would not.</summary>
    public abstract bool Make(in Bound current);

    /// <summary>A new context that sees the textures of <paramref name="hosts"/>, which this thread has.</summary>
    public abstract nint Share(in Bound hosts);

    /// <summary>Something of its own for <paramref name="context"/> to draw to, which nobody sees and no window of the host's
    /// takes along when it closes. <see cref="Delete"/> goes on the same thread.</summary>
    public abstract Bound Place(in Bound hosts, nint context);

    public abstract void Delete(in Bound ours);

    /// <summary>The address of an OpenGL function, or 0. With a context on this thread.</summary>
    public abstract nint Function(string name);

    private static nint Made(nint made, string by) =>
        made != 0 ? made : throw new InvalidOperationException($"{by} gave nothing (error {Marshal.GetLastPInvokeError():x}).");

    // ──── WGL ────

    private const string OpenGL32 = "opengl32.dll";
    [LibraryImport(OpenGL32)] private static partial nint wglGetCurrentDC();
    [LibraryImport(OpenGL32)] private static partial nint wglGetCurrentContext();
    [LibraryImport(OpenGL32, SetLastError = true)] private static partial int wglMakeCurrent(nint dc, nint context);
    [LibraryImport(OpenGL32)] private static partial int wglDeleteContext(nint context);
    [LibraryImport(OpenGL32, StringMarshalling = StringMarshalling.Utf8)] private static partial nint wglGetProcAddress(string name);
    [LibraryImport("gdi32.dll")] private static partial int GetPixelFormat(nint dc);
    [LibraryImport("gdi32.dll")] private static partial int DescribePixelFormat(nint dc, int format, uint size, byte* into);
    [LibraryImport("gdi32.dll", SetLastError = true)] private static partial int SetPixelFormat(nint dc, int format, byte* described);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("user32.dll")] private static partial nint WindowFromDC(nint dc);
    [LibraryImport("user32.dll")] private static partial int DestroyWindow(nint window);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(uint extended, string kind, string title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint module, nint data);

    private sealed class Wgl : OpenGLSystem
    {
        private static readonly nint Library = NativeLibrary.Load(OpenGL32);

        public override Bound Now
        {
            get
            {
                nint dc = wglGetCurrentDC();
                return new Bound(0, dc, dc, wglGetCurrentContext());
            }
        }

        public override bool Make(in Bound current) => wglMakeCurrent(current.Draw, current.Context) != 0;

        public override nint Share(in Bound hosts)
        {
            nint create = Made(wglGetProcAddress("wglCreateContextAttribsARB"), "wglGetProcAddress");
            // OpenGL 3.3 (major and minor version) without what is outdated in it, as engines ask for.
            int* asked = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0x2094, 2, 0 };
            return Made(((delegate* unmanaged<nint, nint, int*, nint>)create)(hosts.Draw, hosts.Context, asked), "wglCreateContextAttribsARB");
        }

        // A window that is never shown. Its pixels have to be of the same kind as those of the host's.
        public override Bound Place(in Bound hosts, nint context)
        {
            const uint neverActive = 0x08000000, popup = 0x80000000;
            nint window = Made(CreateWindowExW(neverActive, "STATIC", "", popup, 0, 0, 1, 1, 0, 0, 0, 0), "CreateWindowEx");
            nint dc = GetDC(window);
            int format = GetPixelFormat(hosts.Draw);
            byte* described = stackalloc byte[40];
            DescribePixelFormat(hosts.Draw, format, 40, described);
            if (SetPixelFormat(dc, format, described) != 0) return new Bound(0, dc, dc, context);
            int error = Marshal.GetLastPInvokeError();
            DestroyWindow(window);
            throw new InvalidOperationException($"SetPixelFormat failed (error {error:x}).");
        }

        public override void Delete(in Bound ours)
        {
            wglDeleteContext(ours.Context);
            if (ours.Draw == 0) return;
            nint window = WindowFromDC(ours.Draw);
            ReleaseDC(window, ours.Draw);
            DestroyWindow(window);
        }

        // It knows none of OpenGL 1.1's, which the library itself has, and has several values for "none".
        public override nint Function(string name)
        {
            nint found = wglGetProcAddress(name);
            return found is > 3 or < -1 ? found : NativeLibrary.TryGetExport(Library, name, out found) ? found : 0;
        }
    }

    // ──── GLX ────

    private const string LibGL = "libGL.so.1";
    [LibraryImport(LibGL)] private static partial nint glXGetCurrentDisplay();
    [LibraryImport(LibGL)] private static partial nint glXGetCurrentContext();
    [LibraryImport(LibGL)] private static partial nint glXGetCurrentDrawable();
    [LibraryImport(LibGL)] private static partial nint glXGetCurrentReadDrawable();
    [LibraryImport(LibGL)] private static partial int glXMakeContextCurrent(nint display, nint draw, nint read, nint context);
    [LibraryImport(LibGL)] private static partial int glXQueryContext(nint display, nint context, int what, int* value);
    [LibraryImport(LibGL)] private static partial nint* glXChooseFBConfig(nint display, int screen, int* asked, int* count);
    [LibraryImport(LibGL)] private static partial nint glXCreatePbuffer(nint display, nint config, int* asked);
    [LibraryImport(LibGL)] private static partial void glXDestroyPbuffer(nint display, nint buffer);
    [LibraryImport(LibGL)] private static partial void glXDestroyContext(nint display, nint context);
    [LibraryImport(LibGL, StringMarshalling = StringMarshalling.Utf8)] private static partial nint glXGetProcAddressARB(string name);
    [LibraryImport("libX11.so.6")] private static partial int XFree(void* what);

    private sealed class Glx : OpenGLSystem
    {
        // To give up a context takes its display, and a thread without one has none to tell.
        private readonly nint _display = glXGetCurrentDisplay();

        public override Bound Now => new(_display, glXGetCurrentDrawable(), glXGetCurrentReadDrawable(), glXGetCurrentContext());

        public override bool Make(in Bound current) => glXMakeContextCurrent(_display, current.Draw, current.Read, current.Context) != 0;

        private static nint Config(in Bound hosts)
        {
            int id, screen, count = 0;
            glXQueryContext(hosts.Display, hosts.Context, 0x8013, &id);        // GLX_FBCONFIG_ID
            glXQueryContext(hosts.Display, hosts.Context, 0x800C, &screen);    // GLX_SCREEN
            int* asked = stackalloc int[] { 0x8013, id, 0 };
            nint* found = glXChooseFBConfig(hosts.Display, screen, asked, &count);
            nint config = found is null || count == 0 ? 0 : found[0];
            if (found is not null) XFree(found);
            return Made(config, "glXChooseFBConfig");
        }

        public override nint Share(in Bound hosts)
        {
            nint create = Made(glXGetProcAddressARB("glXCreateContextAttribsARB"), "glXGetProcAddress");
            int* asked = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0x2094, 2, 0 };   // as for WGL
            return Made(((delegate* unmanaged<nint, nint, nint, int, int*, nint>)create)(hosts.Display, Config(hosts), hosts.Context, 1, asked),
                "glXCreateContextAttribsARB");
        }

        public override Bound Place(in Bound hosts, nint context)
        {
            int* size = stackalloc int[] { 0x8041, 1, 0x8040, 1, 0 };   // GLX_PBUFFER_WIDTH, GLX_PBUFFER_HEIGHT
            nint buffer = Made(glXCreatePbuffer(hosts.Display, Config(hosts), size), "glXCreatePbuffer");
            return new Bound(hosts.Display, buffer, buffer, context);
        }

        public override void Delete(in Bound ours)
        {
            glXDestroyContext(ours.Display, ours.Context);
            if (ours.Draw != 0) glXDestroyPbuffer(ours.Display, ours.Draw);
        }

        // It has an address for every name, EGL's too. Skia asks for two of those, and calls them if it gets them: a
        // segmentation fault, with Mesa behind libglvnd.
        public override nint Function(string name) => name.StartsWith("egl", StringComparison.Ordinal) ? 0 : glXGetProcAddressARB(name);
    }

    // ──── EGL ────

    private const string LibEGL = "libEGL.so.1";
    [LibraryImport(LibEGL)] private static partial nint eglGetCurrentDisplay();
    [LibraryImport(LibEGL)] private static partial nint eglGetCurrentContext();
    [LibraryImport(LibEGL)] private static partial nint eglGetCurrentSurface(int which);
    [LibraryImport(LibEGL)] private static partial int eglQueryContext(nint display, nint context, int what, int* value);
    [LibraryImport(LibEGL)] private static partial int eglChooseConfig(nint display, int* asked, nint* configs, int room, int* count);
    [LibraryImport(LibEGL)] private static partial int eglBindAPI(uint api);
    [LibraryImport(LibEGL)] private static partial nint eglCreateContext(nint display, nint config, nint share, int* asked);
    [LibraryImport(LibEGL)] private static partial int eglMakeCurrent(nint display, nint draw, nint read, nint context);
    [LibraryImport(LibEGL)] private static partial int eglDestroyContext(nint display, nint context);
    [LibraryImport(LibEGL, StringMarshalling = StringMarshalling.Utf8)] private static partial nint eglGetProcAddress(string name);

    private sealed class Egl(nint display, nint hosts) : OpenGLSystem
    {
        private const uint Es = 0x30A0, Desktop = 0x30A2;   // EGL_OPENGL_ES_API, EGL_OPENGL_API
        private readonly uint _api = Asked(display, hosts, 0x3097) == Es ? Es : Desktop;   // EGL_CONTEXT_CLIENT_TYPE

        private static uint Asked(nint display, nint context, int what)
        {
            int value = 0;
            eglQueryContext(display, context, what, &value);
            return (uint)value;
        }

        public override bool IsEs => _api == Es;

        public override Bound Now => new(display, eglGetCurrentSurface(0x3059), eglGetCurrentSurface(0x305A), eglGetCurrentContext());

        public override bool Make(in Bound current)
        {
            // Each thread has a setting for which OpenGL is meant, and a new thread's is ES.
            eglBindAPI(_api);
            return eglMakeCurrent(display, current.Draw, current.Read, current.Context) != 0;
        }

        public override nint Share(in Bound hosts)
        {
            const int end = 0x3038;
            int count = 0;
            nint config = 0;
            int* same = stackalloc int[] { 0x3028, (int)Asked(display, hosts.Context, 0x3028), end };   // EGL_CONFIG_ID
            eglChooseConfig(display, same, &config, 1, &count);
            eglBindAPI(_api);
            // The version, and without what is outdated, for which ES has no word.
            int* asked = stackalloc int[] { 0x3098, 3, 0x30FB, IsEs ? 0 : 3, IsEs ? end : 0x30FD, 1, end };
            return Made(eglCreateContext(display, config, hosts.Context, asked), "eglCreateContext");
        }

        // It needs nothing to draw to.
        public override Bound Place(in Bound hosts, nint context) => new(display, 0, 0, context);

        public override void Delete(in Bound ours) => eglDestroyContext(display, ours.Context);

        public override nint Function(string name) => eglGetProcAddress(name);
    }
}

/// <summary>The few functions of OpenGL that <see cref="SkiaOpenGLContext"/> calls itself, and not Skia for it.</summary>
internal sealed unsafe class OpenGLFunctions(OpenGLSystem system)
{
    public const uint Texture2D = 0x0DE1, Rgba8 = 0x8058;

    private readonly delegate* unmanaged<int, uint*, void> _genTextures = (delegate* unmanaged<int, uint*, void>)Find(system, "glGenTextures");
    private readonly delegate* unmanaged<int, uint*, void> _deleteTextures = (delegate* unmanaged<int, uint*, void>)Find(system, "glDeleteTextures");
    private readonly delegate* unmanaged<uint, uint, void> _bindTexture = (delegate* unmanaged<uint, uint, void>)Find(system, "glBindTexture");
    private readonly delegate* unmanaged<uint, uint, int, void> _texParameter = (delegate* unmanaged<uint, uint, int, void>)Find(system, "glTexParameteri");
    private readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _texImage =
        (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Find(system, "glTexImage2D");
    private readonly delegate* unmanaged<uint, uint, nint> _fenceSync = (delegate* unmanaged<uint, uint, nint>)Find(system, "glFenceSync");
    private readonly delegate* unmanaged<nint, uint, ulong, void> _waitSync = (delegate* unmanaged<nint, uint, ulong, void>)Find(system, "glWaitSync");
    private readonly delegate* unmanaged<nint, void> _deleteSync = (delegate* unmanaged<nint, void>)Find(system, "glDeleteSync");
    private readonly delegate* unmanaged<void> _flush = (delegate* unmanaged<void>)Find(system, "glFlush");
    private readonly delegate* unmanaged<int, uint*, void> _drawBuffers = (delegate* unmanaged<int, uint*, void>)Find(system, "glDrawBuffers");
    private readonly delegate* unmanaged<uint> _getError = (delegate* unmanaged<uint>)Find(system, "glGetError");

    private static nint Find(OpenGLSystem system, string name) => system.Function(name) is not 0 and var found ? found
        : throw new InvalidOperationException($"This OpenGL has no {name}.");

    /// <summary>Nothing is ever drawn to the surface this thread's context has. An app may leave it chosen, though, and Mesa's
    /// card in software then shows it: for one with a single buffer and no window that is an error of X11, which ends the
    /// program.</summary>
    public void DrawNothingToItsSurface()
    {
        uint none = 0;
        _drawBuffers(1, &none);
    }

    /// <summary>A texture to paint into and to show, with nothing in it yet. Leaves none bound.</summary>
    public uint NewTexture(int width, int height)
    {
        while (_getError() != 0) { }
        uint made;
        _genTextures(1, &made);
        _bindTexture(Texture2D, made);
        // One size of it, each pixel as it is, and nothing beyond its edges.
        _texParameter(Texture2D, 0x2801, 0x2600);
        _texParameter(Texture2D, 0x2800, 0x2600);
        _texParameter(Texture2D, 0x2802, 0x812F);
        _texParameter(Texture2D, 0x2803, 0x812F);
        _texParameter(Texture2D, 0x813D, 0);
        _texImage(Texture2D, 0, (int)Rgba8, width, height, 0, 0x1908, 0x1401, null);
        uint error = _getError();
        _bindTexture(Texture2D, 0);
        if (error == 0) return made;
        DeleteTexture(made);
        throw new InvalidOperationException($"The graphics card gave no texture of {width}x{height} pixels (OpenGL's error {error:x}).");
    }

    public void DeleteTexture(uint texture) => _deleteTextures(1, &texture);

    /// <summary>A mark after all that this thread's context has asked of the card, for <see cref="WaitFor"/> in the other
    /// one. It is on its way to the card.</summary>
    public nint Mark()
    {
        nint mark = _fenceSync(0x9117, 0);
        _flush();
        return mark;
    }

    /// <summary>The card, and not this thread, does what this context asks from now on after it has come to the mark; 0 is
    /// none.</summary>
    public void WaitFor(nint mark)
    {
        if (mark == 0) return;
        _waitSync(mark, 0, ulong.MaxValue);
        _deleteSync(mark);
    }

    public void Forget(nint mark)
    {
        if (mark != 0) _deleteSync(mark);
    }

    public void Flush() => _flush();
}
