using System.Runtime.InteropServices;

namespace HultUI.Testing;

/// <summary>What Windows' debug layer for Direct3D 12 says of a device's use: which rules of the API were broken. A card
/// may forgive one that the next does not.</summary>
internal static unsafe class Direct3DMessages
{
    /// <summary>Skia asks a heap that shaders do not see for its address on the card, and does not use it.</summary>
    public const int Harmless = 1315;

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public int Category, Severity, Id; public nint Text; public nuint Length; }

    /// <summary>All since the last call; null where the layer is not on. It keeps the first 1,024.</summary>
    public static List<(string Kind, int Id, string Text)>? Take(nint device)
    {
        Guid iid = new("0742a90b-c387-483f-b946-30a7e4e61458");   // ID3D12InfoQueue
        if (Marshal.QueryInterface(device, in iid, out nint queue) < 0) return null;
        var get = (delegate* unmanaged[Stdcall]<nint, ulong, Message*, nuint*, int>)Slot(queue, 5);
        ulong count = ((delegate* unmanaged[Stdcall]<nint, ulong>)Slot(queue, 8))(queue);
        var said = new List<(string, int, string)>();
        for (ulong i = 0; i < count; i++)
        {
            nuint size = 0;
            get(queue, i, null, &size);
            var bytes = new byte[size];
            fixed (byte* to = bytes)
            {
                var m = (Message*)to;
                if (get(queue, i, m, &size) < 0) continue;
                said.Add((m->Severity switch { 0 => "corruption", 1 => "error", 2 => "warning", _ => "info" }, m->Id,
                    Marshal.PtrToStringAnsi(m->Text) ?? ""));
            }
        }
        ((delegate* unmanaged[Stdcall]<nint, void>)Slot(queue, 4))(queue);   // ClearStoredMessages
        Marshal.Release(queue);
        return said;
    }

    /// <summary>The broken rules among them, each once.</summary>
    public static List<string> Broken(List<(string Kind, int Id, string Text)> said) =>
        [.. said.Where(m => m.Kind is "error" or "corruption" && m.Id != Harmless).Select(m => $"{m.Id}: {m.Text}").Distinct()];

    private static nint Slot(nint com, int index) => (*(nint**)com)[index];
}
