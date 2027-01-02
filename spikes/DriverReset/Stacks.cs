using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DriverReset;

/// <summary>The stacks of another process's threads and the text of its windows, without a debugger.
/// Names come from exports only, so inside the driver there are offsets.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe class Stacks
{
    private static readonly object s_dbghelp = new();

    public static void Write(Process process, string path)
    {
        using var to = new StreamWriter(path) { AutoFlush = true };
        try
        {
            foreach (var line in Native.WindowsOf(process.Id)) to.WriteLine(line);
            process.Refresh();
            var modules = process.Modules.Cast<ProcessModule>().ToArray();
            lock (s_dbghelp)
            {
                Native.SymSetOptions(0x2 | 0x4 | 0x200 | 0x80000);   // undecorated names, loaded when needed, no prompts
                if (!Native.SymInitializeW(process.Handle, null, true)) to.WriteLine($"SymInitialize: {Marshal.GetLastPInvokeError()}");
            }
            bool main = true;
            foreach (var thread in process.Threads.Cast<ProcessThread>().OrderBy(t => t.StartTime))
            {
                to.WriteLine($"\nthread {thread.Id}{(main ? ", the main one" : "")}");
                main = false;
                One(process.Handle, thread.Id, modules, to);
            }
            lock (s_dbghelp) Native.SymCleanup(process.Handle);
        }
        catch (Exception e)
        {
            to.WriteLine(e);
        }
    }

    private static void One(nint process, int id, ProcessModule[] modules, StreamWriter to)
    {
        nint thread = Native.OpenThread(0x2 | 0x8 | 0x40, false, (uint)id);
        if (thread == 0) return;
        nint memory = (nint)NativeMemory.AlignedAlloc(4096, 16);
        new Span<byte>((void*)memory, 4096).Clear();
        try
        {
            byte* context = (byte*)memory, frame = context + 2048;
            *(uint*)(context + 0x30) = 0x10000B;   // CONTEXT_FULL of x64
            Native.SuspendThread(thread);
            if (!Native.GetThreadContext(thread, context))
            {
                to.WriteLine($"  GetThreadContext: {Marshal.GetLastPInvokeError()}");
                return;
            }
            void At(int offset, int register)
            {
                *(ulong*)(frame + offset) = *(ulong*)(context + register);
                *(int*)(frame + offset + 12) = 3;   // flat
            }
            At(0, 0xF8);    // AddrPC, Rip
            At(32, 0xA0);   // AddrFrame, Rbp
            At(48, 0x98);   // AddrStack, Rsp
            lock (s_dbghelp)
                for (int i = 0; i < 60 && Native.StackWalk64(0x8664, process, thread, frame, context, 0,
                         Native.DbgHelp("SymFunctionTableAccess64"), Native.DbgHelp("SymGetModuleBase64"), 0); i++)
                {
                    ulong at = *(ulong*)frame;
                    if (at == 0) break;
                    to.WriteLine("  " + Name(process, at, modules));
                }
        }
        finally
        {
            Native.ResumeThread(thread);
            Native.CloseHandle(thread);
            NativeMemory.AlignedFree((void*)memory);
        }
    }

    private static string Name(nint process, ulong at, ProcessModule[] modules)
    {
        var module = Array.Find(modules, m => at >= (ulong)m.BaseAddress && at < (ulong)m.BaseAddress + (ulong)m.ModuleMemorySize);
        if (module is null) return $"0x{at:X} (compiled code)";
        byte* symbol = stackalloc byte[88 + 512];
        *(uint*)symbol = 88;
        *(uint*)(symbol + 80) = 500;
        ulong past = 0;
        string name = Native.SymFromAddr(process, at, &past, symbol) ? $" {Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(symbol + 84))}+0x{past:X}" : "";
        return $"{module.ModuleName}+0x{at - (ulong)module.BaseAddress:X}{name}";
    }
}
