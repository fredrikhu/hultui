using System.Runtime.InteropServices;

/// <summary>
/// The <c>events</c> mode, Windows only: reads the console's input records as a native console
/// program does and reports each, "SIZE columns rows" for a buffer resize and
/// "KEY vk scan char state" for a key press, until it reads q.
/// </summary>
internal static class ConsoleEvents
{
    public static int Run(TextWriter output)
    {
        var input = GetStdHandle(-10);
        if (!GetConsoleMode(input, out uint mode)) { output.Write("NO CONSOLE\n"); output.Flush(); return 3; }
        // Window (resize) input on, line and echo processing off: one record at a time.
        SetConsoleMode(input, (mode | 0x0008) & ~(0x0002u | 0x0004u | 0x0200u));
        output.Write("READY\n");
        output.Flush();
        var records = new INPUT_RECORD[16];
        while (ReadConsoleInputW(input, records, records.Length, out int read))
        {
            for (int i = 0; i < read; i++)
            {
                var r = records[i];
                if (r.EventType == 4)
                {
                    // What the event says, and what the buffer says at the same moment.
                    GetConsoleScreenBufferInfo(GetStdHandle(-11), out var info);
                    int w = info.Right - info.Left + 1, h = info.Bottom - info.Top + 1;
                    output.Write($"SIZE {r.Size.X} {r.Size.Y} INFO {w} {h}\n");
                }
                else if (r.EventType == 1 && r.Key.KeyDown != 0)
                {
                    output.Write($"KEY {r.Key.VirtualKeyCode} {r.Key.VirtualScanCode} {(int)r.Key.UnicodeChar} {r.Key.ControlKeyState}\n");
                    if (r.Key.UnicodeChar == 'q') { output.Flush(); return 0; }
                }
            }
            output.Flush();
        }
        return 0;
    }

    /// <summary>The <c>cursor</c> mode, Windows only: writes the first of <paramref name="texts"/>, and the next
    /// one at each n. After each, and after each resize, it adds a line to <paramref name="file"/>: "columns
    /// rows x y written screen", which is where the console has the cursor, how many texts are out, and
    /// the console's rows with a | between them. Nothing more goes to the screen. Ends at q.</summary>
    public static int Cursor(TextWriter output, string file, string[] texts)
    {
        var input = GetStdHandle(-10);
        if (!GetConsoleMode(input, out uint mode)) return 3;
        SetConsoleMode(input, (mode | 0x0008) & ~(0x0002u | 0x0004u | 0x0200u));
        // The test reads the file while it is written.
        using var lines = new StreamWriter(new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true };
        int written = 0;
        Write();
        var records = new INPUT_RECORD[16];
        while (ReadConsoleInputW(input, records, records.Length, out int read))
        {
            for (int i = 0; i < read; i++)
            {
                if (records[i].EventType == 4) Report();
                if (records[i].EventType != 1 || records[i].Key.KeyDown == 0) continue;
                if (records[i].Key.UnicodeChar == 'q') return 0;
                if (records[i].Key.UnicodeChar == 'n') Write();
            }
        }
        return 0;

        void Write()
        {
            output.Write(texts[written++]);
            output.Flush();
            Report();
        }

        void Report()
        {
            var screen = GetStdHandle(-11);
            GetConsoleScreenBufferInfo(screen, out var info);
            int columns = info.Right - info.Left + 1, rows = info.Bottom - info.Top + 1;
            var row = new char[columns];
            var text = new string[rows];
            for (int y = 0; y < rows; y++)
            {
                ReadConsoleOutputCharacterW(screen, row, columns, new COORD { X = info.Left, Y = (short)(info.Top + y) }, out int read);
                text[y] = new string(row, 0, read).TrimEnd(' ', '\0');
            }
            lines.Write($"{columns} {rows} {info.Cursor.X - info.Left} {info.Cursor.Y - info.Top} {written} {string.Join('|', text)}\n");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEY_EVENT_RECORD
    {
        public int KeyDown;
        public ushort RepeatCount, VirtualKeyCode, VirtualScanCode;
        public ushort UnicodeChar; // not char: keeps the struct blittable, two bytes
        public uint ControlKeyState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COORD { public short X, Y; }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT_RECORD
    {
        [FieldOffset(0)] public ushort EventType;
        [FieldOffset(4)] public KEY_EVENT_RECORD Key;
        [FieldOffset(4)] public COORD Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CONSOLE_SCREEN_BUFFER_INFO
    {
        public COORD Size, Cursor;
        public ushort Attributes;
        public short Left, Top, Right, Bottom;
        public COORD MaxWindow;
    }

    [DllImport("kernel32.dll")] private static extern bool GetConsoleScreenBufferInfo(nint handle, out CONSOLE_SCREEN_BUFFER_INFO info);
    [DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleMode(nint handle, out uint mode);
    [DllImport("kernel32.dll")] private static extern bool SetConsoleMode(nint handle, uint mode);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ReadConsoleOutputCharacterW(nint handle, [Out] char[] text, int length, COORD from, out int read);
    [DllImport("kernel32.dll")] private static extern bool ReadConsoleInputW(nint handle, [Out] INPUT_RECORD[] records, int length, out int read);
}
