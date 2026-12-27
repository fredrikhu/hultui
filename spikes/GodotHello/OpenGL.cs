using System.Runtime.InteropServices;

namespace GodotHello;

/// <summary>What a program needs of the system to have an OpenGL context beside Godot's: Windows' WGL, or X11's GLX or
/// EGL on Linux. One object is one thread's way back: what was current when it was made.</summary>
internal abstract unsafe class GlSystem
{
    /// <summary>What Godot has current on this thread; null when that is nothing, or a context that is out of reach
    /// (ANGLE, which Godot carries inside itself).</summary>
    public static GlSystem? Current()
    {
        if (OperatingSystem.IsWindows()) return Wgl.Now();
        if (!OperatingSystem.IsLinux()) return null;
        return (GlSystem?)Glx.Now() ?? Egl.Now();
    }

    public abstract string Name { get; }

    /// <summary>OpenGL ES, whose functions Skia takes differently.</summary>
    public virtual bool Es => false;

    /// <summary>Another context, which sees the textures of the current one. On the thread where that is current.</summary>
    public abstract nint Share(bool debug);

    /// <summary>Makes a context of <see cref="Share"/> this thread's.</summary>
    public abstract void Use(nint context);

    /// <summary>Is it this thread's now?</summary>
    public abstract bool Has(nint context);

    /// <summary>Puts back what was current.</summary>
    public abstract void Back();

    /// <summary>Leaves this thread with no context at all.</summary>
    public abstract void Leave();

    /// <summary>Something of our own to draw to, that nobody sees and that no window of Godot's takes with it.</summary>
    public abstract GlSystem Apart();

    public abstract nint Function(string name);
    public abstract void Delete(nint context);

    private static nint Checked(nint made, string what) =>
        made != 0 ? made : throw new InvalidOperationException($"{what}: error {Marshal.GetLastPInvokeError():x}");

    private sealed class Wgl(nint dc, nint context) : GlSystem
    {
        private const string Lib = "opengl32.dll";
        [DllImport(Lib)] private static extern nint wglGetCurrentDC();
        [DllImport(Lib)] private static extern nint wglGetCurrentContext();
        [DllImport(Lib, SetLastError = true)] private static extern int wglMakeCurrent(nint dc, nint context);
        [DllImport(Lib)] private static extern int wglDeleteContext(nint context);
        [DllImport(Lib, CharSet = CharSet.Ansi)] private static extern nint wglGetProcAddress(string name);
        [DllImport("gdi32.dll")] private static extern int GetPixelFormat(nint dc);
        [DllImport("gdi32.dll")] private static extern int DescribePixelFormat(nint dc, int format, uint size, byte* into);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern int SetPixelFormat(nint dc, int format, byte* described);
        [DllImport("user32.dll")] private static extern nint GetDC(nint window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint CreateWindowExW(uint extended, string kind, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint data);
        private static readonly nint Module = NativeLibrary.Load(Lib);

        public static Wgl? Now() => wglGetCurrentContext() is not 0 and var context ? new Wgl(wglGetCurrentDC(), context) : null;
        public override string Name => "WGL";

        public override nint Share(bool debug)
        {
            var create = (delegate* unmanaged<nint, nint, int*, nint>)wglGetProcAddress("wglCreateContextAttribsARB");
            // As Godot asks for its own: 3.3 (major, minor), core profile, forward compatible, and debug on top.
            int* asked = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0x2094, debug ? 3 : 2, 0 };
            return Checked(create(dc, context, asked), "wglCreateContextAttribsARB");
        }

        public override void Use(nint other)
        {
            if (wglMakeCurrent(dc, other) == 0) Checked(0, "wglMakeCurrent");
        }

        public override void Back()
        {
            if (wglMakeCurrent(dc, context) == 0) Checked(0, "wglMakeCurrent, back");
        }

        public override void Leave() => wglMakeCurrent(0, 0);
        public override bool Has(nint other) => wglGetCurrentContext() == other;

        // The pixel format has to be the same. The window is never shown.
        public override GlSystem Apart()
        {
            nint window = Checked(CreateWindowExW(0x08000000 /* no activation */, "STATIC", "", 0x80000000 /* popup */, 0, 0, 1, 1, 0, 0, 0, 0), "CreateWindowEx");
            nint own = Checked(GetDC(window), "GetDC");
            int format = GetPixelFormat(dc);
            byte* described = stackalloc byte[40];
            DescribePixelFormat(dc, format, 40, described);
            if (SetPixelFormat(own, format, described) == 0) Checked(0, "SetPixelFormat");
            return new Wgl(own, 0);
        }

        public override nint Function(string name)
        {
            nint found = wglGetProcAddress(name);
            if (found is > 3 or < -1) return found;
            return NativeLibrary.TryGetExport(Module, name, out found) ? found : 0;
        }

        public override void Delete(nint context) => wglDeleteContext(context);
    }

    private sealed class Glx(nint display, nint drawable, nint context) : GlSystem
    {
        private const string Lib = "libGL.so.1";
        [DllImport(Lib)] private static extern nint glXGetCurrentDisplay();
        [DllImport(Lib)] private static extern nint glXGetCurrentContext();
        [DllImport(Lib)] private static extern nint glXGetCurrentDrawable();
        [DllImport(Lib)] private static extern int glXMakeCurrent(nint display, nint drawable, nint context);
        [DllImport(Lib)] private static extern int glXQueryContext(nint display, nint context, int what, int* value);
        [DllImport(Lib)] private static extern nint* glXChooseFBConfig(nint display, int screen, int* asked, int* count);
        [DllImport(Lib)] private static extern nint glXCreatePbuffer(nint display, nint config, int* asked);
        [DllImport(Lib)] private static extern void glXDestroyContext(nint display, nint context);
        [DllImport(Lib, CharSet = CharSet.Ansi)] private static extern nint glXGetProcAddressARB(string name);

        public static Glx? Now()
        {
            try { return glXGetCurrentContext() is not 0 and var context ? new Glx(glXGetCurrentDisplay(), glXGetCurrentDrawable(), context) : null; }
            catch (DllNotFoundException) { return null; }
        }

        public override string Name => "GLX";

        private nint Config()
        {
            int id, screen, count;
            glXQueryContext(display, context, 0x8013, &id);        // GLX_FBCONFIG_ID
            glXQueryContext(display, context, 0x800C, &screen);    // GLX_SCREEN
            int* asked = stackalloc int[] { 0x8013, id, 0 };
            nint* found = glXChooseFBConfig(display, screen, asked, &count);
            return Checked(found is null || count == 0 ? 0 : found[0], "glXChooseFBConfig");
        }

        public override nint Share(bool debug)
        {
            var create = (delegate* unmanaged<nint, nint, nint, int, int*, nint>)glXGetProcAddressARB("glXCreateContextAttribsARB");
            int* asked = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0x2094, debug ? 3 : 2, 0 };
            return Checked(create(display, Config(), context, 1, asked), "glXCreateContextAttribsARB");
        }

        public override void Use(nint other)
        {
            if (glXMakeCurrent(display, drawable, other) == 0) Checked(0, "glXMakeCurrent");
        }

        public override void Back()
        {
            if (glXMakeCurrent(display, drawable, context) == 0) Checked(0, "glXMakeCurrent, back");
        }

        public override void Leave() => glXMakeCurrent(display, 0, 0);
        public override bool Has(nint other) => glXGetCurrentContext() == other;

        public override GlSystem Apart()
        {
            int* size = stackalloc int[] { 0x8041, 1, 0x8040, 1, 0 };   // GLX_PBUFFER_WIDTH, GLX_PBUFFER_HEIGHT
            return new Glx(display, Checked(glXCreatePbuffer(display, Config(), size), "glXCreatePbuffer"), 0);
        }

        // It has an answer for every name, EGL's too, and Skia asks for two of those and calls them if it gets them: the
        // game is gone then (a segmentation fault, with Mesa behind libglvnd).
        public override nint Function(string name) => name.StartsWith("egl", StringComparison.Ordinal) ? 0 : glXGetProcAddressARB(name);
        public override void Delete(nint context) => glXDestroyContext(display, context);
    }

    private sealed class Egl(nint display, nint draw, nint read, nint context) : GlSystem
    {
        private const string Lib = "libEGL.so.1";
        [DllImport(Lib)] private static extern nint eglGetCurrentDisplay();
        [DllImport(Lib)] private static extern nint eglGetCurrentContext();
        [DllImport(Lib)] private static extern nint eglGetCurrentSurface(int which);
        [DllImport(Lib)] private static extern int eglQueryContext(nint display, nint context, int what, int* value);
        [DllImport(Lib)] private static extern int eglChooseConfig(nint display, int* asked, nint* configs, int room, int* count);
        [DllImport(Lib)] private static extern int eglBindAPI(int api);
        [DllImport(Lib)] private static extern nint eglCreateContext(nint display, nint config, nint share, int* asked);
        [DllImport(Lib)] private static extern int eglMakeCurrent(nint display, nint draw, nint read, nint context);
        [DllImport(Lib)] private static extern int eglDestroyContext(nint display, nint context);
        [DllImport(Lib, CharSet = CharSet.Ansi)] private static extern nint eglGetProcAddress(string name);

        public static Egl? Now()
        {
            try
            {
                return eglGetCurrentContext() is not 0 and var context
                    ? new Egl(eglGetCurrentDisplay(), eglGetCurrentSurface(0x3059), eglGetCurrentSurface(0x305A), context) : null;
            }
            catch (DllNotFoundException) { return null; }
        }

        private int Asked(int what)
        {
            int value;
            eglQueryContext(display, context, what, &value);
            return value;
        }

        public override string Name => Es ? "EGL, OpenGL ES" : "EGL";
        public override bool Es { get; } = Client(display, context) == 0x30A0;   // EGL_OPENGL_ES_API

        private static int Client(nint display, nint context)
        {
            int value = 0;
            if (context != 0) eglQueryContext(display, context, 0x3097, &value);   // EGL_CONTEXT_CLIENT_TYPE
            return value;
        }

        public override nint Share(bool debug)
        {
            int count;
            nint config;
            int* same = stackalloc int[] { 0x3028, Asked(0x3028), 0x3038 };   // EGL_CONFIG_ID
            eglChooseConfig(display, same, &config, 1, &count);
            eglBindAPI(Es ? 0x30A0 : 0x30A2);
            // Version, debug, and the core profile where there are profiles.
            int* asked = stackalloc int[] { 0x3098, 3, 0x30FB, Es ? 0 : 3, 0x31B0, debug ? 1 : 0, Es ? 0x3038 : 0x30FD, 1, 0x3038 };
            return Checked(eglCreateContext(display, config, context, asked), "eglCreateContext");
        }

        public override void Use(nint other)
        {
            if (eglMakeCurrent(display, draw, read, other) == 0) Checked(0, "eglMakeCurrent");
        }

        public override void Back()
        {
            if (eglMakeCurrent(display, draw, read, context) == 0) Checked(0, "eglMakeCurrent, back");
        }

        public override void Leave() => eglMakeCurrent(display, 0, 0, 0);
        public override bool Has(nint other) => eglGetCurrentContext() == other;

        public override GlSystem Apart() => new Egl(display, 0, 0, 0);   // no surface at all
        public override nint Function(string name) => eglGetProcAddress(name);
        public override void Delete(nint context) => eglDestroyContext(display, context);
    }
}

/// <summary>The OpenGL functions used here that Skia does not call for us.</summary>
internal sealed unsafe class Gl(Func<string, nint> function)
{
    public const uint Texture2D = 0x0DE1, Rgba8 = 0x8058;

    private readonly nint _get = function("glGetIntegerv"), _enable = function("glEnable"), _disable = function("glDisable"),
        _isEnabled = function("glIsEnabled"), _bindTexture = function("glBindTexture"), _parameter = function("glTexParameteri"),
        _image = function("glTexImage2D"), _delete = function("glDeleteTextures"), _gen = function("glGenTextures"),
        _fence = function("glFenceSync"), _wait = function("glWaitSync"), _deleteSync = function("glDeleteSync"),
        _flush = function("glFlush"), _error = function("glGetError"), _string = function("glGetString"),
        _log = function("glGetDebugMessageLog");

    public int Get(uint what)
    {
        int* value = stackalloc int[16];
        ((delegate* unmanaged<uint, int*, void>)_get)(what, value);
        return value[0];
    }

    public int[] Get(uint what, int count)
    {
        int* value = stackalloc int[16];
        ((delegate* unmanaged<uint, int*, void>)_get)(what, value);
        return new Span<int>(value, count).ToArray();
    }

    public string Text(uint what) => Marshal.PtrToStringAnsi(((delegate* unmanaged<uint, nint>)_string)(what)) ?? "";
    public bool IsOn(uint what) => ((delegate* unmanaged<uint, byte>)_isEnabled)(what) != 0;
    public void Set(uint what, bool on) => ((delegate* unmanaged<uint, void>)(on ? _enable : _disable))(what);
    public void Flush() => ((delegate* unmanaged<void>)_flush)();
    public uint Error() => ((delegate* unmanaged<uint>)_error)();
    public void Bind(uint target, uint texture) => ((delegate* unmanaged<uint, uint, void>)_bindTexture)(target, texture);

    /// <summary>A texture for Skia to paint into and Godot to show. Leaves it unbound.</summary>
    public uint MakeTexture(int width, int height)
    {
        uint made;
        ((delegate* unmanaged<int, uint*, void>)_gen)(1, &made);
        Bind(Texture2D, made);
        var parameter = (delegate* unmanaged<uint, uint, int, void>)_parameter;
        parameter(Texture2D, 0x2801, 0x2600);   // the smaller and the larger filter: nearest
        parameter(Texture2D, 0x2800, 0x2600);
        parameter(Texture2D, 0x2802, 0x812F);   // clamped at the edges
        parameter(Texture2D, 0x2803, 0x812F);
        parameter(Texture2D, 0x813D, 0);        // no smaller sizes
        ((delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)_image)(Texture2D, 0, (int)Rgba8, width, height, 0, 0x1908, 0x1401, null);
        Bind(Texture2D, 0);
        return made;
    }

    public void DeleteTexture(uint texture) => ((delegate* unmanaged<int, uint*, void>)_delete)(1, &texture);

    /// <summary>What this context has asked of the card so far; <see cref="WaitFor"/> in the other one has the card, not
    /// this thread, wait for it.</summary>
    public nint Fence()
    {
        nint fence = ((delegate* unmanaged<uint, uint, nint>)_fence)(0x9117, 0);
        Flush();
        return fence;
    }

    public void WaitFor(nint fence)
    {
        if (fence == 0) return;
        ((delegate* unmanaged<nint, uint, ulong, void>)_wait)(fence, 0, ulong.MaxValue);
        ((delegate* unmanaged<nint, void>)_deleteSync)(fence);
    }

    public void Forget(nint fence) => ((delegate* unmanaged<nint, void>)_deleteSync)(fence);

    /// <summary>What a debug context has to say since the last time.</summary>
    public List<string> Messages()
    {
        var said = new List<string>();
        if (_log == 0) return said;
        byte* text = stackalloc byte[4096];
        uint source, type, id, severity;
        int length;
        while (((delegate* unmanaged<uint, int, uint*, uint*, uint*, uint*, int*, byte*, uint>)_log)(1, 4096, &source, &type, &id, &severity, &length, text) == 1)
            said.Add($"{(type == 0x824C ? "error" : type == 0x824E ? "undefined" : $"type {type:x}")} {id}: {Marshal.PtrToStringAnsi((nint)text)}");
        return said;
    }

    // ---- the state of a context that Skia borrows ----

    private static readonly uint[] Switches =
        [0x0BE2, 0x0B71, 0x0B90, 0x0C11, 0x0B44, 0x0BD0, 0x0B20, 0x0B41, 0x2A02, 0x2A01, 0x8037, 0x809D, 0x809E, 0x80A0, 0x8DB9, 0x8642, 0x8F9D, 0x884F, 0x864F, 0x8C89];

    /// <summary>All of a context's state that Skia may change, read out so that it can be put back. What texture units and
    /// samplers are bound is read for every unit Skia uses.</summary>
    public sealed class Kept
    {
        private readonly Gl _gl;
        private readonly bool[] _switches;
        private readonly int[] _viewport, _scissor, _mask, _clear, _blendColour, _polygon;
        private readonly int _program, _array, _arrayBuffer, _read, _draw, _renderbuffer, _active, _uniform, _unpackBuffer, _packBuffer, _indirect,
            _equationRgb, _equationAlpha, _fromRgb, _toRgb, _fromAlpha, _toAlpha, _depthMask, _depthFunc, _cull, _front, _stencilMask, _stencilBackMask,
            _restart;
        private readonly int[] _stencil;
        private readonly (uint Name, int Value)[] _pixels;
        private readonly (int T2D, int Array, int Cube, int T3D, int Buffer, int Sampler)[] _units;

        private static readonly uint[] PixelNames = [0x0CF5, 0x0CF2, 0x0CF3, 0x0CF4, 0x0D05, 0x0D02, 0x0D03, 0x0D04];
        private static readonly uint[] StencilNames = [0x0B92, 0x0B97, 0x0B93, 0x0B94, 0x0B95, 0x0B96, 0x8800, 0x8CA3, 0x8CA4, 0x8801, 0x8802, 0x8803];
        private static readonly uint[] Bindings = [0x8069, 0x8C1D, 0x8514, 0x806A, 0x8C2C];
        private static readonly uint[] Targets = [0x0DE1, 0x8C1A, 0x8513, 0x806F, 0x8C2A];

        public Kept(Gl gl, int units)
        {
            _gl = gl;
            _switches = Array.ConvertAll(Switches, gl.IsOn);
            _program = gl.Get(0x8B8D); _array = gl.Get(0x85B5); _arrayBuffer = gl.Get(0x8894);
            _draw = gl.Get(0x8CA6); _read = gl.Get(0x8CAA); _renderbuffer = gl.Get(0x8CA7);
            _uniform = gl.Get(0x8A28); _unpackBuffer = gl.Get(0x88EF); _packBuffer = gl.Get(0x88ED);
            _indirect = gl.Get(0x8F43); gl.Error();   // not in 3.3
            _equationRgb = gl.Get(0x8009); _equationAlpha = gl.Get(0x883D);
            _toRgb = gl.Get(0x80C8); _fromRgb = gl.Get(0x80C9); _toAlpha = gl.Get(0x80CA); _fromAlpha = gl.Get(0x80CB);
            _depthMask = gl.Get(0x0B72); _depthFunc = gl.Get(0x0B74); _cull = gl.Get(0x0B45); _front = gl.Get(0x0B46);
            _stencilMask = gl.Get(0x0B98); _stencilBackMask = gl.Get(0x8CA5); _restart = gl.Get(0x8F9E);
            _stencil = Array.ConvertAll(StencilNames, gl.Get);
            _viewport = gl.Get(0x0BA2, 4); _scissor = gl.Get(0x0C10, 4); _mask = gl.Get(0x0C23, 4);
            _clear = gl.GetFloats(0x0C22, 4); _blendColour = gl.GetFloats(0x8005, 4); _polygon = gl.Get(0x0B40, 1);
            _pixels = Array.ConvertAll(PixelNames, n => (n, gl.Get(n)));
            _active = gl.Get(0x84E0);
            int most = gl.Get(0x8872);
            // Skia draws with the first ones and uploads with the last.
            _units = new (int, int, int, int, int, int)[units + 1];
            for (int i = 0; i < _units.Length; i++)
            {
                gl.Call("glActiveTexture", (uint)Unit(i, most));
                _units[i] = (gl.Get(Bindings[0]), gl.Get(Bindings[1]), gl.Get(Bindings[2]), gl.Get(Bindings[3]), gl.Get(Bindings[4]), gl.Get(0x8919));
            }
            _most = most;
            gl.Call("glActiveTexture", (uint)_active);
        }

        private readonly int _most;
        private int Unit(int i, int most) => 0x84C0 + (i == _units.Length - 1 ? most - 1 : i);

        public void PutBack()
        {
            var gl = _gl;
            for (int i = 0; i < _units.Length; i++)
            {
                gl.Call("glActiveTexture", (uint)Unit(i, _most));
                var u = _units[i];
                gl.Bind(Targets[0], (uint)u.T2D); gl.Bind(Targets[1], (uint)u.Array); gl.Bind(Targets[2], (uint)u.Cube);
                gl.Bind(Targets[3], (uint)u.T3D); gl.Bind(Targets[4], (uint)u.Buffer);
                gl.Call("glBindSampler", (uint)(Unit(i, _most) - 0x84C0), (uint)u.Sampler);
            }
            gl.Call("glActiveTexture", (uint)_active);
            for (int i = 0; i < Switches.Length; i++) gl.Set(Switches[i], _switches[i]);
            gl.Error();   // some of them are other versions'
            gl.Call("glUseProgram", (uint)_program);
            gl.Call("glBindVertexArray", (uint)_array);
            gl.Call("glBindBuffer", 0x8892, (uint)_arrayBuffer);
            gl.Call("glBindBuffer", 0x8A11, (uint)_uniform);
            gl.Call("glBindBuffer", 0x88EC, (uint)_unpackBuffer);
            gl.Call("glBindBuffer", 0x88EB, (uint)_packBuffer);
            gl.Call("glBindFramebuffer", 0x8CA9, (uint)_draw);
            gl.Call("glBindFramebuffer", 0x8CA8, (uint)_read);
            gl.Call("glBindRenderbuffer", 0x8D41, (uint)_renderbuffer);
            gl.Call("glBlendEquationSeparate", (uint)_equationRgb, (uint)_equationAlpha);
            gl.Call("glBlendFuncSeparate", (uint)_fromRgb, (uint)_toRgb, (uint)_fromAlpha, (uint)_toAlpha);
            gl.Call("glDepthMask", (uint)_depthMask);
            gl.Call("glDepthFunc", (uint)_depthFunc);
            gl.Call("glCullFace", (uint)_cull);
            gl.Call("glFrontFace", (uint)_front);
            gl.Call("glPolygonMode", 0x0408, (uint)_polygon[0]);
            gl.Call("glPrimitiveRestartIndex", (uint)_restart);
            gl.Call("glStencilFuncSeparate", 0x0404, (uint)_stencil[0], (uint)_stencil[1], (uint)_stencil[2]);
            gl.Call("glStencilOpSeparate", 0x0404, (uint)_stencil[3], (uint)_stencil[4], (uint)_stencil[5]);
            gl.Call("glStencilFuncSeparate", 0x0405, (uint)_stencil[6], (uint)_stencil[7], (uint)_stencil[8]);
            gl.Call("glStencilOpSeparate", 0x0405, (uint)_stencil[9], (uint)_stencil[10], (uint)_stencil[11]);
            gl.Call("glStencilMaskSeparate", 0x0404, (uint)_stencilMask);
            gl.Call("glStencilMaskSeparate", 0x0405, (uint)_stencilBackMask);
            gl.Call("glViewport", (uint)_viewport[0], (uint)_viewport[1], (uint)_viewport[2], (uint)_viewport[3]);
            gl.Call("glScissor", (uint)_scissor[0], (uint)_scissor[1], (uint)_scissor[2], (uint)_scissor[3]);
            gl.Call("glColorMask", (uint)_mask[0], (uint)_mask[1], (uint)_mask[2], (uint)_mask[3]);
            gl.Floats("glClearColor", _clear);
            gl.Floats("glBlendColor", _blendColour);
            foreach (var (name, value) in _pixels) gl.Call("glPixelStorei", name, (uint)value);
        }

        /// <summary>One line per thing, to compare two of them.</summary>
        public string[] Lines() =>
        [
            .. Switches.Select((s, i) => $"switch {s:x} {_switches[i]}"),
            $"program {_program}", $"vertex array {_array}", $"array buffer {_arrayBuffer}", $"framebuffers {_draw} {_read} {_renderbuffer}",
            $"buffers {_uniform} {_unpackBuffer} {_packBuffer} {_indirect}", $"blend {_equationRgb:x} {_equationAlpha:x} {_fromRgb:x} {_toRgb:x} {_fromAlpha:x} {_toAlpha:x}",
            $"depth {_depthMask} {_depthFunc:x}", $"faces {_cull:x} {_front:x} {_polygon[0]:x}", $"stencil {_stencilMask:x} {_stencilBackMask:x} {string.Join(' ', _stencil)}",
            $"viewport {string.Join(' ', _viewport)}", $"scissor {string.Join(' ', _scissor)}", $"colour mask {string.Join(' ', _mask)}",
            $"clear {string.Join(' ', _clear)}", $"blend colour {string.Join(' ', _blendColour)}", $"restart {_restart:x}",
            .. _pixels.Select(p => $"pixels {p.Name:x} {p.Value}"), $"active unit {_active:x}", .. _units.Select((u, i) => $"unit {i} {u}"),
        ];
    }

    private readonly Dictionary<string, nint> _byName = [];
    private nint Named(string name) => _byName.TryGetValue(name, out nint f) ? f : _byName[name] = function(name);

    private int[] GetFloats(uint what, int count)
    {
        // The bits: they only go back as they came.
        int* value = stackalloc int[16];
        ((delegate* unmanaged<uint, int*, void>)Named("glGetFloatv"))(what, value);
        return new Span<int>(value, count).ToArray();
    }

    private void Floats(string name, int[] bits) =>
        ((delegate* unmanaged<float, float, float, float, void>)Named(name))(BitConverter.Int32BitsToSingle(bits[0]),
            BitConverter.Int32BitsToSingle(bits[1]), BitConverter.Int32BitsToSingle(bits[2]), BitConverter.Int32BitsToSingle(bits[3]));

    public void Call(string name, uint a) { if (Named(name) is not 0 and var f) ((delegate* unmanaged<uint, void>)f)(a); }
    public void Call(string name, uint a, uint b) { if (Named(name) is not 0 and var f) ((delegate* unmanaged<uint, uint, void>)f)(a, b); }
    private void Call(string name, uint a, uint b, uint c, uint d) { if (Named(name) is not 0 and var f) ((delegate* unmanaged<uint, uint, uint, uint, void>)f)(a, b, c, d); }
}
