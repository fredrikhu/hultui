using System.Runtime.InteropServices;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// Skia beside a host that draws with OpenGL, on Windows and on Linux (GLX and EGL, and OpenGL ES there too).
///
/// <para><b>A context of its own,</b> which shares its textures with the host's. An OpenGL context is full of settings that
/// Skia and an engine would each change behind the other's back. This way neither sees the other's, and the host shows
/// <see cref="SkiaCardRenderSurface.Texture"/> as it is: nothing is copied.</para>
///
/// <para><b>A thread has one context at a time.</b> From <see cref="SkiaCardRenderSurface.BeginFrame"/> to
/// <see cref="SkiaCardRenderSurface.Present"/> it is Skia's, and the host calls nothing of OpenGL. Before and after, it is
/// whichever the host had. A host calls <see cref="SkiaCardContext.HandBack"/> when its frame is over, for one that a fault
/// has cut short. The change there and back takes about 0.1 ms.</para>
///
/// <para><b>A host that draws on a thread of its own</b> keeps its context there, and Skia's stays on the thread it is made
/// on. A surface then paints into two textures in turn, so neither thread waits for the other.</para>
/// </summary>
public sealed unsafe class SkiaOpenGLContext : SkiaCardContext
{
    private delegate void LinkCall(uint program);

    private readonly OpenGLSystem _system;
    private readonly OpenGLFunctions _gl;
    private readonly OpenGLSystem.Bound _ours;
    private readonly Action<Action>? _there;
    private readonly LinkCall _link;        // held, since Skia has its address alone
    private OpenGLSystem.Bound _hosts;      // what the thread had when Skia's turn came
    private bool _has;                      // the thread has ours, and it is Skia's turn
    // With a host's thread: a mark after its last frame with a texture we may paint again. And how much we have had it do,
    // and how much of that it has done.
    private nint _read;
    private int _asked, _answered;
    private int _pipelines;
    private bool _lost, _gone;

    /// <summary>
    /// Null where there is no OpenGL that a second context can join: another system than Windows and Linux, or ANGLE, which
    /// a program carries inside itself.
    /// </summary>
    /// <remarks>On the thread that will draw with it and dispose it.</remarks>
    /// <param name="onHostsThread">Null for a host that draws on this same thread, whose context this thread has now. For any
    /// other: has the host's thread do some work, in order with its own, soon, and with its context there.</param>
    /// <exception cref="InvalidOperationException">There is OpenGL, and Skia cannot draw with it.</exception>
    public static SkiaOpenGLContext? TryCreate(Action<Action>? onHostsThread = null)
    {
        OpenGLSystem? system = null;
        OpenGLSystem.Bound hosts = default;
        nint context = 0;
        // Where the host's context is: the only thread on which another can join it.
        void Share()
        {
            system = OpenGLSystem.Here();
            if (system is null) return;
            hosts = system.Now;
            context = system.Share(hosts);
        }

        if (onHostsThread is null) Share();
        else
        {
            Exception? wrong = null;
            using var done = new ManualResetEventSlim();
            onHostsThread(() =>
            {
                try { Share(); }
                catch (Exception e) { wrong = e; }
                finally { done.Set(); }
            });
            done.Wait();
            if (wrong is not null) throw new InvalidOperationException(wrong.Message, wrong);
        }
        return system is null ? null : new SkiaOpenGLContext(system, hosts, context, onHostsThread);
    }

    private SkiaOpenGLContext(OpenGLSystem system, in OpenGLSystem.Bound hosts, nint context, Action<Action>? there)
    {
        (_system, _there) = (system, there);
        _ours = new OpenGLSystem.Bound(hosts.Display, 0, 0, context);
        var before = _system.Now;
        try
        {
            _ours = _system.Place(hosts, context);
            if (!_system.Make(_ours)) throw new InvalidOperationException("OpenGL gave this thread no second context.");
            _gl = new OpenGLFunctions(_system);
            if (_ours.Draw != 0) _gl.DrawNothingToItsSurface();
            nint link = _system.Function("glLinkProgram");
            _link = program =>
            {
                Interlocked.Increment(ref _pipelines);
                ((delegate* unmanaged<uint, void>)link)(program);
            };
            nint counted = Marshal.GetFunctionPointerForDelegate(_link);
            nint Find(string name) => name == "glLinkProgram" ? counted : _system.Function(name);
            using var functions = _system.IsEs ? GRGlInterface.CreateGles(Find) : GRGlInterface.CreateOpenGl(Find);
            Skia = (functions is null ? null : GRContext.CreateGl(functions, Options))
                ?? throw new InvalidOperationException("Skia cannot draw with this OpenGL.");
        }
        catch
        {
            _system.Make(before);
            _system.Delete(_ours);
            throw;
        }
        _system.Make(before);
    }

    internal override GRContext Skia { get; }

    /// <summary>The address of an OpenGL function, or 0. In Skia's turn.</summary>
    internal nint Function(string name) => _system.Function(name);

    /// <summary>OpenGL's word for one is a program.</summary>
    internal override int Pipelines => Volatile.Read(ref _pipelines);

    // ──── whose turn it is ────

    private protected override void Begin()
    {
        if (_lost) return;
        var now = _system.Now;
        nint read;
        if (_there is not null)
        {
            // Ours for good, unless somebody took it: Godot does, as it opens a window. No mark is no reason to wait: a turn
            // before this one has waited for the last there was, and what is painted now is of no later frame (InTurn).
            _has = now.Context == _ours.Context || _system.Make(_ours);
            read = Interlocked.Exchange(ref _read, 0);
        }
        else
        {
            // The host's last frame may still read what is painted over now. A thread that has nothing is one of our own.
            _hosts = now;
            read = now.Context == 0 ? 0 : _gl.Mark();
            _has = _system.Make(_ours);
        }
        if (_has)
        {
            _gl.WaitFor(read);
            return;
        }
        // Skia would draw into the host's: it is to call nothing any more.
        _lost = true;
        Failure ??= new InvalidOperationException("OpenGL no longer gives this thread the context HultUI draws in.");
        Skia.AbandonContext();
        // Windows takes the one there was, too, when it does not give the other.
        if (_there is null) _system.Make(_hosts);
        if (_system.Now.Context != 0) _gl.Forget(read);
    }

    private protected override void End()
    {
        if (!_has) return;
        _has = false;
        if (_there is not null)
        {
            nint painted = _gl.Mark();
            int asked = ++_asked;
            _there(() =>
            {
                _gl.WaitFor(painted);
                // After every frame with the texture that is painted next, and before the first with this one.
                if (!Volatile.Read(ref _gone)) _gl.Forget(Interlocked.Exchange(ref _read, _gl.Mark()));
                Volatile.Write(ref _answered, asked);
            });
            return;
        }
        if (_hosts.Context == 0)
        {
            _gl.Flush();
            _system.Make(default);
            return;
        }
        nint done = _gl.Mark();
        if (_system.Make(_hosts)) _gl.WaitFor(done);
        else Failure ??= new InvalidOperationException("OpenGL did not take the host's own context back.");
    }

    internal override void Forget() => Skia.ResetContext(GRGlBackendState.All);

    private protected override void LeaveThread()
    {
        if (_there is not null && _system.Now.Context == _ours.Context) _system.Make(default);
    }

    internal override bool BeginFrame()
    {
        base.BeginFrame();
        if (_has) return true;
        EndFrame();
        return false;
    }

    // ──── textures ────

    /// <summary>One texture, which Skia paints into and the host shows.</summary>
    private sealed class Target(SKSurface surface, GRBackendTexture backend, SkiaCardTexture texture) : SkiaCardTarget
    {
        public override SKSurface Surface => surface;
        public override SkiaCardTexture Texture => texture;

        public override void Drop(Action<SkiaCardTexture> letGo)
        {
            surface.Dispose();
            backend.Dispose();
            letGo(texture);
        }
    }

    /// <summary>Two of them. While the host's thread draws with the one painted last, the other is painted.</summary>
    private sealed class InTurn(SkiaOpenGLContext context, SkiaCardTarget one, SkiaCardTarget other) : SkiaCardTarget
    {
        private SkiaCardTarget _painted = one, _other = other;
        private int _handedOver;    // which of our requests hands the painted one over; 0 for none yet

        public override SKSurface Surface => _painted.Surface;
        public override SkiaCardTexture Texture => _painted.Texture;

        // Before the host's thread has come to the request, its frame may still be with the other one. The painted one it
        // cannot have begun with, and it is painted again: a second frame of HultUI's in one of the host's.
        public override bool Begin()
        {
            if (_handedOver == 0 || Volatile.Read(ref context._answered) - _handedOver < 0) return false;
            (_painted, _other) = (_other, _painted);
            _handedOver = 0;
            return true;
        }

        public override void HandOver(int width, int height) => _handedOver = context._asked + 1;

        public override void Drop(Action<SkiaCardTexture> letGo)
        {
            _painted.Drop(letGo);
            _other.Drop(letGo);
        }
    }

    internal override SkiaCardTarget NewTarget(int width, int height)
    {
        if (!_has) throw Failure ?? new InvalidOperationException("It is not Skia's turn.");
        var one = NewTexture(width, height);
        if (_there is null) return one;
        try { return new InTurn(this, one, NewTexture(width, height)); }
        catch
        {
            one.Drop(texture => texture.Dispose());
            throw;
        }
    }

    private Target NewTexture(int width, int height)
    {
        uint made = _gl.NewTexture(width, height);
        Skia.ResetContext(GRGlBackendState.TextureBinding);
        var backend = new GRBackendTexture(width, height, false, new GRGlTextureInfo(OpenGLFunctions.Texture2D, made, OpenGLFunctions.Rgba8));
        if (SKSurface.Create(Skia, backend, GRSurfaceOrigin.TopLeft, 1, SKColorType.Rgba8888) is { } surface)
            return new Target(surface, backend, new SkiaCardTexture(made, width, height, () => Release(made)));
        backend.Dispose();
        _gl.DeleteTexture(made);
        throw new InvalidOperationException($"Skia cannot paint into an OpenGL texture of {width}x{height} pixels.");
    }

    private void Release(uint texture)
    {
        if (!_gone && !_lost)
        {
            Use();
            bool has = _has;
            if (has) _gl.DeleteTexture(texture);
            Done();
            if (has) return;
        }
        // Without ours. The texture belongs to the host's as well.
        if (_there is not null) _there(() => _gl.DeleteTexture(texture));
        else if (_system.Now.Context != 0) _gl.DeleteTexture(texture);
    }

    // SkiaSharp leaves behind what Skia made, for the context to take along. The host's holds it too, and goes on.
    private protected override void DisposeSkia()
    {
        if (_has) Skia.AbandonContext(releaseResources: true);
        Skia.Dispose();
    }

    private protected override void DisposeDevice()
    {
        Volatile.Write(ref _gone, true);
        if (!_lost) _gl.Forget(Interlocked.Exchange(ref _read, 0));
        LeaveThread();
        _system.Delete(_ours);
    }
}
