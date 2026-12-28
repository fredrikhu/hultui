using System.Runtime.InteropServices;

namespace HultUI.Testing;

/// <summary>What OpenGL itself says was done wrong in the context this thread has. No driver has to say anything outside a
/// debug context; NVIDIA's and Mesa's do.</summary>
internal static unsafe class OpenGLMessages
{
    private const uint Any = 0x1100, Error = 0x824C, Undefined = 0x824E;

    /// <summary>From now on, of this context.</summary>
    /// <param name="find">The address of a function, or 0.</param>
    /// <returns>False where OpenGL has no such messages.</returns>
    public static bool Listen(Func<string, nint> find)
    {
        var enable = (delegate* unmanaged<uint, void>)find("glEnable");
        var choose = (delegate* unmanaged<uint, uint, uint, int, uint*, byte, void>)Find(find, "glDebugMessageControl");
        if (choose == null) return false;
        enable(0x92E0);   // GL_DEBUG_OUTPUT
        // Advice about speed would fill the list, which is short.
        choose(Any, Any, Any, 0, null, 0);
        choose(Any, Error, Any, 0, null, 1);
        choose(Any, Undefined, Any, 0, null, 1);
        return true;
    }

    /// <summary>Those since the last time, each once.</summary>
    public static List<string> Take(Func<string, nint> find)
    {
        List<string> said = [];
        var next = (delegate* unmanaged<uint, int, uint*, uint*, uint*, uint*, int*, byte*, uint>)Find(find, "glGetDebugMessageLog");
        byte* text = stackalloc byte[4096];
        uint source, kind, id, severity;
        int length;
        while (next(1, 4096, &source, &kind, &id, &severity, &length, text) == 1)
            said.Add($"{id}: {Marshal.PtrToStringUTF8((nint)text)}");
        return [.. said.Distinct()];
    }

    // OpenGL ES has them under another name, and Mesa has an address for the usual one too, which does nothing there.
    private static nint Find(Func<string, nint> find, string name)
    {
        var get = (delegate* unmanaged<uint, byte*>)find("glGetString");
        bool es = Marshal.PtrToStringUTF8((nint)get(0x1F02))?.StartsWith("OpenGL ES", StringComparison.Ordinal) == true;
        return find(es ? name + "KHR" : name);
    }
}
