using System.Runtime.InteropServices;
using HultUI.Core.Events;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Tells what the mouse does from what Windows says of it while a pen is used. The mouse lies still then, and
/// Windows says all the same that it moved, to where it lies, or that it left: after the tip lifts, because
/// SDL lets go of the capture it took for the press. Passed on, that would end the pen's hover, or take it to the
/// mouse (docs/design/PEN.md). For the SDL window and the WinForms control.
/// </summary>
internal sealed class MouseBesideAPen(Func<(int X, int Y)> cursor)
{
    private bool _penIsThePointer;
    private (int X, int Y) _mouseLies;
    private float _penX, _penY;

    public MouseBesideAPen() : this(Cursor) { }

    /// <summary>The pen did something, its place in the same units as the mouse's moves.</summary>
    public void PenDid(PenPhase phase, float x, float y)
    {
        bool near = phase is not (PenPhase.Leave or PenPhase.Cancel);
        if (near && !_penIsThePointer) _mouseLies = cursor();
        _penIsThePointer = near;
        (_penX, _penY) = (x, y);
    }

    /// <summary>Whether the mouse did move, now that Windows says so. From then on it is the pointer, until the
    /// pen does something.</summary>
    public bool Moved(float x, float y)
    {
        if (!_penIsThePointer) return true;
        // At the pen's own place it is the pen, should Windows take the cursor along with it.
        if (cursor() == _mouseLies || (Math.Abs(x - _penX) <= 2 && Math.Abs(y - _penY) <= 2)) return false;
        _penIsThePointer = false;
        return true;
    }

    /// <summary>The mouse pressed a button. Nothing makes that up.</summary>
    public void Pressed() => _penIsThePointer = false;

    /// <summary>Whether the pointer left, now that Windows says the mouse did. The pen says so itself.</summary>
    public bool Left() => !_penIsThePointer;

    private static (int X, int Y) Cursor() => OperatingSystem.IsWindows() && GetCursorPos(out var at) ? (at.X, at.Y) : default;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
}
