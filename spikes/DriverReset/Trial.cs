using System.Diagnostics;
using SDL;
using static SDL.SDL3;

namespace DriverReset;

/// <summary>A loss that is played: for OpenGL a reset that lasts a while, for Vulkan a lost device.</summary>
internal static class Simulation
{
    private static long s_from = long.MaxValue, s_to;
    private static bool s_told;

    public static void In(int seconds)
    {
        s_from = Stopwatch.GetTimestamp() + seconds * Stopwatch.Frequency;
        s_to = s_from + Stopwatch.Frequency * 3 / 2;
    }

    public static bool IsReset => Stopwatch.GetTimestamp() is var now && now >= s_from && now < s_to;

    public static bool LosesDevice => !s_told && Stopwatch.GetTimestamp() >= s_from && (s_told = true);
}

/// <summary>One process, one window, one way back.</summary>
internal sealed unsafe class Trial(Variant variant, int place)
{
    private static readonly (byte, byte, byte) Before = (0, 0, 200), After = (0, 160, 0);

    private SDL_Window* _window;
    private GlRenderer? _gl;
    private VkRenderer? _vk;
    private bool _software;
    private SDL_Window* _hiddenWindow;
    private GlRenderer? _hidden;
    private int _losses, _frames;
    private long _asked;
    private (byte, byte, byte) _color = Before;
    private string? _lost;
    private nint _canvas;
    private Direct3D? _direct3D;

    public int Run(int seconds)
    {
        Log.Say($"{variant.Name}: {variant.What}");
        SDL_SetHint(SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN, "0"u8);
        SDL_SetHint(SDL_HINT_FRAMEBUFFER_ACCELERATION, "0"u8);
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO)) return 3;
        if (!Start(variant.Api) || !StartHidden()) return 3;
        if (variant.Told && OperatingSystem.IsWindows()) _direct3D = Direct3D.Create();
        Modules("at the start");
        Log.Say("READY");
        long end = Stopwatch.GetTimestamp() + seconds * Stopwatch.Frequency;
        bool back = false;
        while (Stopwatch.GetTimestamp() < end)
        {
            Pump();
            _lost = Frame();
            if (_lost is null) { SDL_Delay(8); continue; }
            Log.Say($"LOST {_lost}");
            if (++_losses > 8) break;
            back = Recover(end);
            if (!back) break;
            Log.Say($"BACK after {_losses} losses");
        }
        if (_gl is not null && back) Log.Say($"  glGetError {_gl.Error():X}, pixel {_gl.Read()}");
        Log.Say(_losses == 0 ? "RESULT nothing was lost" : back ? "RESULT came back" : "RESULT did not come back");
        return _losses == 0 ? 6 : back ? 0 : 1;
    }

    private static void Pump()
    {
        SDL_Event e;
        while (SDL_PollEvent(&e))
            if (e.Type is SDL_EventType.SDL_EVENT_WINDOW_EXPOSED or SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED
                or SDL_EventType.SDL_EVENT_DISPLAY_ADDED or SDL_EventType.SDL_EVENT_DISPLAY_REMOVED
                or SDL_EventType.SDL_EVENT_DISPLAY_CURRENT_MODE_CHANGED)
                Log.Say($"  {e.Type}");
        Log.Doing = "";
    }

    private static void Quiet(int ms)
    {
        if (ms > 0) Log.Say($"  quiet for {ms} ms");
        for (long end = Stopwatch.GetTimestamp() + ms * Stopwatch.Frequency / 1000; Stopwatch.GetTimestamp() < end; SDL_Delay(10)) Pump();
    }

    private SDL_Window* MakeWindow(Api api) => MakeWindow(api switch
    {
        Api.OpenGL => SDL_WindowFlags.SDL_WINDOW_OPENGL,
        Api.Vulkan => SDL_WindowFlags.SDL_WINDOW_VULKAN,
        _ => 0,
    } | SDL_WindowFlags.SDL_WINDOW_ALWAYS_ON_TOP | SDL_WindowFlags.SDL_WINDOW_NOT_FOCUSABLE);

    private SDL_Window* MakeWindow(SDL_WindowFlags flags)
    {
        SDL_Window* made = null;
        Log.Step("SDL_CreateWindow", () =>
        {
            made = SDL_CreateWindow(variant.Name, 230, 120, flags | SDL_WindowFlags.SDL_WINDOW_HIDDEN);
            return made != null ? "made" : $"FAILED {SDL_GetError()}";
        });
        if (made == null || (flags & SDL_WindowFlags.SDL_WINDOW_ALWAYS_ON_TOP) == 0) return made;
        SDL_SetWindowPosition(made, 30 + place % 6 * 250, 60 + place / 6 * 165);
        SDL_ShowWindow(made);
        return made;
    }

    private bool Start(Api api)
    {
        if (_window == null && (_window = MakeWindow(api)) == null) return false;
        switch (api)
        {
            case Api.OpenGL: return (_gl = GlRenderer.Create(_window, variant.Notify)) is not null;
            case Api.Vulkan: return (_vk = VkRenderer.Create(_window)) is not null;
            default:
                if (variant.Canvas != Canvas.Window && OperatingSystem.IsWindows())
                {
                    nint window = SDL_GetPointerProperty(SDL_GetWindowProperties(_window), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);
                    _canvas = Native.Child(window, variant.Canvas == Canvas.LayeredChild, out string made);
                    Log.Say($"  {variant.Canvas}: {made}");
                    if (_canvas == 0) return false;
                }
                return _software = true;
        }
    }

    private bool StartHidden()
    {
        if (variant.Hidden == Hidden.None) return true;
        _hiddenWindow = MakeWindow(SDL_WindowFlags.SDL_WINDOW_OPENGL);
        _hidden = _hiddenWindow == null ? null : GlRenderer.Create(_hiddenWindow, variant.Hidden == Hidden.Notified);
        return _hidden is not null;
    }

    /// <summary>A frame, unless the window rests. Why the graphics are lost, or null.</summary>
    private string? Frame()
    {
        bool draws = !variant.Rest || _losses > 0 || _frames < 10;
        bool asks = Stopwatch.GetElapsedTime(_asked).TotalMilliseconds >= 250;
        if (asks) _asked = Stopwatch.GetTimestamp();
        _frames++;
        if (variant.Told && _losses == 0)
        {
            if (!OperatingSystem.IsWindows() || !asks ? Simulation.IsReset : Simulation.IsReset || _direct3D?.Removed == true)
                return "Direct3D's device was removed";
        }
        if (_gl is not null)
        {
            if (draws && !_gl.Draw(_color)) Once($"  the swap failed: {SDL_GetError()}");
            if (!variant.Notify)
            {
                if (asks && _gl.Error() is var error and not 0) Once($"  glGetError {error:X}");
                return null;
            }
            return asks && _gl.Status() is var status and not 0 ? $"glGetGraphicsResetStatus {status:X}" : null;
        }
        if (_vk is not null)
        {
            if (!variant.Told && Simulation.LosesDevice) return "simulated";
            if (draws) _vk.Draw(_color, out _);
            else if (asks) _vk.Ask();
            return _vk.Lost;
        }
        if (_software && _canvas != 0 && OperatingSystem.IsWindows())
        {
            Native.Fill(_canvas, 200, 160, 0);
            return null;
        }
        if (_software)
        {
            var surface = SDL_GetWindowSurface(_window);
            if (surface == null) return $"SDL_GetWindowSurface: {SDL_GetError()}";
            SDL_FillSurfaceRect(surface, null, SDL_MapSurfaceRGB(surface, 200, 160, 0));
            if (!SDL_UpdateWindowSurface(_window)) return $"SDL_UpdateWindowSurface: {SDL_GetError()}";
        }
        return null;
    }

    private readonly HashSet<string> _said = [];

    private void Once(string line)
    {
        if (_said.Add(line)) Log.Say(line);
    }

    private bool Recover(long end)
    {
        if (variant.WaitStatus && (_gl ?? _hidden) is { } asked) WaitForNoError(asked);
        Quiet(variant.QuietMs);
        Modules("before");

        var back = variant.Back ?? variant.Api;
        bool deviceOnly = variant.KeepInstance && _vk is not null;
        if (!deviceOnly) LetGo();
        for (int attempt = 0; attempt < 8 && Stopwatch.GetTimestamp() < end; attempt++)
        {
            if (attempt > 0) Quiet(Math.Min(250 << attempt, 5000));
            Log.Say($"  try {attempt + 1}");
            bool made = deviceOnly ? _vk!.MakeDeviceAgain() : Start(back) && (back != Api.Vulkan || StartHidden());
            if (made && Draws()) return true;
            if (!deviceOnly && made)
            {
                _gl?.Destroy();
                _vk?.Destroy();
                (_gl, _vk) = (null, null);
            }
        }
        return false;
    }

    private static void WaitForNoError(GlRenderer gl)
    {
        gl.MakeCurrent();
        uint was = uint.MaxValue;
        for (long from = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(from).TotalSeconds < 20; Quiet(0), SDL_Delay(50))
        {
            uint status = gl.Status();
            if (status != was) Log.Say($"  glGetGraphicsResetStatus {was = status:X}");
            if (status == 0) return;
        }
        Log.Say("  no NO_ERROR in 20 s");
    }

    /// <summary>Destroys or leaves what was lost, in the order the variant says.</summary>
    private void LetGo()
    {
        if (!variant.Leak)
        {
            _hidden?.Destroy();
            if (_hiddenWindow != null) Log.Step("SDL_DestroyWindow(hidden)", () => SDL_DestroyWindow(_hiddenWindow));
            _gl?.Destroy();
            _vk?.Destroy();
        }
        (_hidden, _gl, _vk) = (null, null, null);
        _hiddenWindow = null;
        if (variant.NewWindow)
        {
            // A lost window that is left alone is only hidden: destroying it is a call into the driver too.
            if (variant.Leak) SDL_HideWindow(_window);
            else Log.Step("SDL_DestroyWindow", () => SDL_DestroyWindow(_window));
            _window = null;
        }
        Modules("after letting go");
    }

    /// <summary>Whether what was made draws: twenty frames, and the right colour read back.</summary>
    private bool Draws()
    {
        _color = After;
        if (_software) return Frame() is null;
        (byte, byte, byte) read = default;
        string outcome = Log.Step("twenty frames", () =>
        {
            for (int i = 0; i < 20; i++, SDL_Delay(8))
            {
                Pump();
                if (_vk is not null && !_vk.Draw(After, out read)) return _vk.Lost!;
                if (_gl is null) continue;
                if (!_gl.Draw(After)) return $"swap failed: {SDL_GetError()}";
                read = _gl.Read();
                if (_gl.Status() is var status and not 0) return $"glGetGraphicsResetStatus {status:X}";
            }
            return read == After ? "right" : $"WRONG colour {read}";
        });
        return outcome == "right";
    }

    /// <summary>The drivers in the process, and where, so that the address of a crash can be told.</summary>
    private static void Modules(string when)
    {
        if (OperatingSystem.IsWindows())
            Log.Say($"  {when}: " + string.Join(", ", Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                .Where(m => m.ModuleName.StartsWith("nvogl", StringComparison.OrdinalIgnoreCase)
                    || m.ModuleName.Equals("opengl32.dll", StringComparison.OrdinalIgnoreCase)
                    || m.ModuleName.StartsWith("vulkan-1", StringComparison.OrdinalIgnoreCase))
                .Select(m => $"{m.ModuleName} at {m.BaseAddress:X}")));
    }
}
