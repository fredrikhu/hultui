using HultUI.Core.Events;

namespace HultUI.Terminal.Emulation;

/// <summary>
/// The screen as the renderer reads it: copied out of the emulator under the controller's lock,
/// drawn from with the lock released. Engine-neutral, so a second engine fills the same thing.
/// Reused frame to frame; <see cref="Resize"/> only allocates when the grid grows.
/// </summary>
internal sealed class TerminalSnapshot
{
    public int Columns { get; private set; }
    public int Rows { get; private set; }

    /// <summary>Row-major, <see cref="Columns"/> per row.</summary>
    public TerminalCell[] Cells { get; private set; } = [];

    /// <summary>The cursor's column and row on the screen, already clamped into the grid (an
    /// engine's deferred wrap leaves it one past the last column).</summary>
    public int CursorColumn { get; set; }
    public int CursorRow { get; set; }

    /// <summary>The program wants the cursor shown and the viewport is where the cursor is.</summary>
    public bool CursorVisible { get; set; }
    public CursorShape CursorShape { get; set; }
    public bool CursorBlink { get; set; }

    /// <summary>0xRRGGBB, as the program left them (OSC 10, 11, 12 change them).</summary>
    public int DefaultForeground { get; set; }
    public int DefaultBackground { get; set; }
    public int CursorColor { get; set; }

    /// <summary>Lines above the screen; the viewport's first line, in the same count (0 is the
    /// oldest line kept); whether the viewport is at the bottom.</summary>
    public int ScrollbackLines { get; set; }

    /// <summary>Lines the normal screen's buffer holds, scrollback and screen: what a width
    /// change reflows, whichever screen is showing.</summary>
    public int NormalLines { get; set; }

    /// <summary>The OSC 8 links on the visible rows, left to right, top to bottom.</summary>
    public List<LinkSpan> Links { get; } = [];

    /// <summary>The pictures on the visible rows (Sixel, kitty graphics, iTerm2 inline images):
    /// one run per row a picture covers, top to bottom, on a row in the order they were placed.</summary>
    public List<PictureRun> Pictures { get; } = [];

    /// <summary>A picture is animating: the element keeps a frame clock while one is.</summary>
    public bool PicturesAnimating { get; set; }
    public int ViewportTop { get; set; }
    public bool AtBottom { get; set; }

    /// <summary>Lines dropped off the top of the scrollback since the terminal started.
    /// <see cref="TerminalPosition.Line"/> is counted from the first line ever, so a selection
    /// keeps pointing at its text as the scrollback scrolls.</summary>
    public long LinesDropped { get; set; }

    public TerminalModes Modes { get; set; }

    /// <summary>Bumped by every <c>Feed</c> and resize: equal generations, equal screens.</summary>
    public long Generation { get; set; }

    public void Resize(int columns, int rows)
    {
        Columns = columns;
        Rows = rows;
        int n = columns * rows;
        if (Cells.Length < n) Cells = new TerminalCell[n];
    }

    public ref TerminalCell At(int column, int row) => ref Cells[row * Columns + column];

    public ReadOnlySpan<TerminalCell> Row(int row) => Cells.AsSpan(row * Columns, Columns);

    /// <summary>The column a row's text can reach: its end, or before the cell a wide character left there
    /// (<see cref="CellFlags.WrapGap"/>).</summary>
    public int TextEnd(int row) => (At(Columns - 1, row).Flags & CellFlags.WrapGap) != 0 ? Columns - 1 : Columns;
}

/// <summary>
/// One cell, colours already resolved to RGB: a palette index, a default and an RGB colour all
/// arrive as 0xRRGGBB, with inverse, invisible and bold-as-bright applied, so the renderer never
/// needs the palette.
/// </summary>
internal struct TerminalCell
{
    /// <summary>The cell's single code point; 0 for an empty cell.</summary>
    public int CodePoint;

    /// <summary>The cell's text when it is more than one code point (a combining sequence, a ZWJ
    /// emoji); null otherwise.</summary>
    public string? Cluster;

    /// <summary>1, 2 for the first cell of a wide character, 0 for the cell a wide character
    /// covers.</summary>
    public byte Width;

    public CellFlags Flags;
    public TerminalUnderline Underline;

    /// <summary>0xRRGGBB.</summary>
    public int Foreground;

    /// <summary>0xRRGGBB; meaningless when <see cref="CellFlags.DefaultBackground"/> is set,
    /// where the element's own background shows.</summary>
    public int Background;

    /// <summary>0xRRGGBB, or -1 for the text colour.</summary>
    public int UnderlineColor;

    public readonly bool IsBlank => CodePoint is 0 or 32 && Cluster is null;

    /// <summary>How many UTF-16 units of the search's text (<see cref="LogicalLine"/>) the cell
    /// stands for: its cluster, its code point, or one space.</summary>
    public readonly int TextLength => Width == 0 || (Flags & CellFlags.WrapGap) != 0 ? 0
        : Cluster is { } cluster ? cluster.Length
        : CodePoint > 0xFFFF ? 2 : 1;
}

[Flags]
internal enum CellFlags : ushort
{
    None = 0,
    Bold = 1 << 0,
    Dim = 1 << 1,
    Italic = 1 << 2,
    Strikethrough = 1 << 3,
    Overline = 1 << 4,
    Blink = 1 << 5,
    /// <summary>No background of its own: the element's background shows through.</summary>
    DefaultBackground = 1 << 6,
    /// <summary>Part of an OSC 8 hyperlink.</summary>
    Link = 1 << 7,
    /// <summary>The last cell of a row, left empty by a wide character that had no room there and begins
    /// the next row. Drawn as a blank, and no part of the text.</summary>
    WrapGap = 1 << 8,
}

internal enum TerminalUnderline : byte { None, Single, Double, Curly, Dotted, Dashed }

internal enum CursorShape : byte { Block, Underline, Bar }

internal enum MouseTracking : byte { None, Click, Drag, Any }

/// <summary>The program's modes the element acts on.</summary>
[Flags]
internal enum TerminalModes : ushort
{
    None = 0,
    BracketedPaste = 1 << 0,
    FocusEvents = 1 << 1,
    AlternateScreen = 1 << 2,
    SynchronizedOutput = 1 << 3,
    Win32Input = 1 << 4,
    ApplicationCursorKeys = 1 << 5,
    /// <summary>The program tracks the mouse at all (any of <see cref="MouseTracking"/>).</summary>
    MouseTracking = 1 << 6,
    /// <summary>The program asked for every key as an escape code (kitty keyboard protocol, flag 8).</summary>
    AllKeys = 1 << 7,
}

/// <summary>A place in the terminal's text: a line counted from the first line the terminal ever
/// had (see <see cref="TerminalSnapshot.LinesDropped"/>) and a column.</summary>
/// <summary>
/// One logical line of the buffer, its wrapped rows joined, as the search reads it: each cell's
/// text in turn (a cluster, a code point, a space for a blank or hidden cell, nothing for a
/// <see cref="CellFlags.WrapGap"/>), trailing blanks dropped at the end.
/// <paramref name="RowStarts"/> holds where each row begins in
/// <paramref name="Text"/>; within a row, the cells' texts are consecutive, so an offset maps
/// back to a column by walking the row (<c>TerminalCell.TextLength</c>).
/// </summary>
internal sealed record LogicalLine(long FirstLine, int[] RowStarts, string Text)
{
    public int RowCount => RowStarts.Length;
}

/// <summary>
/// One logical line of the buffer, its wrapped rows joined, as the selection mode's place moves in it:
/// the text, and for each character the cell it is in. The cell after the last character comes last in
/// <paramref name="Cells"/>; the blanks a line ends with are no text.
/// </summary>
internal sealed record TextLine(long FirstRow, int RowCount, string Text, TerminalPosition[] Cells)
{
    public long LastRow => FirstRow + RowCount - 1;

    /// <summary>The first character at <paramref name="at"/> or after it; the text's length past them all.</summary>
    public int OffsetOf(TerminalPosition at)
    {
        int i = Array.BinarySearch(Cells, at);
        if (i < 0) return Math.Min(~i, Text.Length);
        while (i > 0 && Cells[i - 1] == at) i--;   // the first of a cluster's characters
        return i;
    }
}

/// <summary>One stretch of an OSC 8 link on a visible row: columns [<paramref name="Start"/>,
/// <paramref name="End"/>). Spans with the same <paramref name="Id"/> are one link, as a link that
/// wrapped onto the next row is.</summary>
internal readonly record struct LinkSpan(int Row, int Start, int End, string Url, string? Id)
{
    public bool Covers(int column, int row) => row == Row && column >= Start && column < End;

    /// <summary>Whether <paramref name="other"/> is part of the same link: the same id, or with
    /// no id, the same stretch.</summary>
    public bool SameLinkAs(LinkSpan other) =>
        Url == other.Url && (Id is not null ? Id == other.Id : this == other);
}

internal readonly record struct TerminalPosition(long Line, int Column) : IComparable<TerminalPosition>
{
    public int CompareTo(TerminalPosition other) =>
        Line != other.Line ? Line.CompareTo(other.Line) : Column.CompareTo(other.Column);

    public static bool operator <(TerminalPosition a, TerminalPosition b) => a.CompareTo(b) < 0;
    public static bool operator >(TerminalPosition a, TerminalPosition b) => a.CompareTo(b) > 0;
    public static bool operator <=(TerminalPosition a, TerminalPosition b) => a.CompareTo(b) <= 0;
    public static bool operator >=(TerminalPosition a, TerminalPosition b) => a.CompareTo(b) >= 0;
}

/// <summary>
/// One row's band of a picture: the part of the image on that row, and where it goes.
/// </summary>
/// <param name="Row">The visible row.</param>
/// <param name="Column">The column the band starts at.</param>
/// <param name="Cols">The cells it covers when fully visible; never clipped to the grid (the
/// renderer clips), so a narrowing resize hides part of a picture and widening shows it again.</param>
/// <param name="Image">The picture, by identity: the key a renderer caches a texture under.</param>
/// <param name="Width">The picture's width in pixels.</param>
/// <param name="Height">The picture's height in pixels.</param>
/// <param name="CellWidth">The cell width, in pixels, the picture was laid out against.</param>
/// <param name="CellHeight">The cell height, in pixels, it was laid out against.</param>
/// <param name="Frame">Changes when <paramref name="Pixels"/> do (an animation's frame).</param>
/// <param name="Pixels">BGRA8888 with straight (unpremultiplied) alpha, top row first.</param>
/// <param name="SrcX">The band's source rectangle in the picture, in pixels.</param>
/// <param name="SrcY">See <paramref name="SrcX"/>.</param>
/// <param name="SrcWidth">See <paramref name="SrcX"/>.</param>
/// <param name="SrcHeight">See <paramref name="SrcX"/>.</param>
/// <param name="PxPerCellX">Picture pixels per cell for a stretched placement; 0 for one at its
/// natural size, which covers <paramref name="CellWidth"/> pixels a cell.</param>
/// <param name="PxPerCellY">See <paramref name="PxPerCellX"/>.</param>
/// <param name="OffsetX">An offset within the first cell, in the picture's cell pixels.</param>
/// <param name="OffsetY">See <paramref name="OffsetX"/>; only on a picture's first row.</param>
/// <param name="ZIndex">Kitty's z: negative goes under the text.</param>
internal readonly record struct PictureRun(
    int Row, int Column, int Cols,
    object Image, int Width, int Height, int CellWidth, int CellHeight, int Frame, ReadOnlyMemory<byte> Pixels,
    int SrcX, int SrcY, int SrcWidth, int SrcHeight,
    float PxPerCellX, float PxPerCellY, short OffsetX, short OffsetY, short ZIndex);

/// <summary>A key as the element hands it over: HultUI's key event, unchanged, its lock
/// modifiers (NumLock) included.</summary>
internal readonly record struct TerminalKey(KeyCode Key, KeyModifiers Modifiers, bool IsRepeat = false, ushort ScanCode = 0,
    int LayoutKey = 0, ModifierKeys ModifierKeys = ModifierKeys.None);

internal enum TerminalMouseAction : byte { Down, Up, Move, WheelUp, WheelDown }

internal enum TerminalMouseButton : byte { None, Left, Middle, Right }

/// <summary>A pointer event in cells, 0-based from the screen's top-left.</summary>
internal readonly record struct TerminalMouse(
    TerminalMouseAction Action, TerminalMouseButton Button, int Column, int Row, KeyModifiers Modifiers);

/// <summary>What the emulator reports while it parses: raised inside <c>Feed</c>, on the reader
/// thread, under the controller's lock.</summary>
internal abstract record TerminalEvent
{
    /// <summary>Bytes the program asked for (DA, DSR, kitty replies) or a paste: to the program.</summary>
    public sealed record Reply(string Text) : TerminalEvent;
    public sealed record Title(string Text) : TerminalEvent;
    public sealed record Bell : TerminalEvent;
    public sealed record Directory(string Path) : TerminalEvent;
    public sealed record ClipboardWrite(string Text) : TerminalEvent;
    public sealed record ScreenSwitched(bool Alternate) : TerminalEvent;
}

/// <summary>
/// The emulator seam: what the controller and element need from an engine. Internal until a
/// second engine exists; its shape is checked against libghostty-vt's render-state API before it
/// is called stable (docs/design/TERMINAL.md).
/// </summary>
/// <remarks>Not thread-safe. Every member is called under the controller's lock.</remarks>
internal interface ITerminalEmulator : IDisposable
{
    int Columns { get; }
    int Rows { get; }

    /// <summary>Takes output from the program.</summary>
    /// <param name="output">The bytes.</param>
    /// <param name="keepsNoScrollback">As for <see cref="Resize"/>: a line feed then ends a wrapped line at
    /// once, as it does at the other end. Which rows join decides the cursor's row after a resize.</param>
    void Feed(ReadOnlySpan<byte> output, bool keepsNoScrollback = false);

    /// <summary>Resizes the grid, and moves the places in <paramref name="keep"/> with their text:
    /// a new width wraps the lines elsewhere.</summary>
    /// <param name="columns">The new width.</param>
    /// <param name="rows">The new height.</param>
    /// <param name="keep">Places in the buffer, which move with their text.</param>
    /// <param name="keepsNoScrollback">The connection has the screen and nothing above it
    /// (<see cref="TerminalConnectionTraits.KeepsNoScrollback"/>), so no row comes back from the
    /// scrollback, and the cursor ends on the row the other end has it on.</param>
    void Resize(int columns, int rows, Span<TerminalPosition> keep = default, bool keepsNoScrollback = false);
    void CopySnapshot(TerminalSnapshot into);

    /// <summary>The bytes a key sends, or null for none: printable keys without Ctrl or Alt send
    /// their text through <c>TextInput</c> instead.</summary>
    /// <param name="key">The key.</param>
    /// <param name="win32Input">The connection asked for win32-input-mode keys
    /// (<see cref="TerminalConnectionTraits.WantsWin32Input"/>): used for the keys whose VT bytes
    /// it must guess at, while the program has the mode on.</param>
    string? EncodeKey(in TerminalKey key, bool win32Input);

    /// <summary>The bytes a pointer event sends when the program tracks the mouse; null otherwise.</summary>
    string? EncodeMouse(in TerminalMouse mouse);

    /// <summary>The focus report when the program asked for them (DECSET 1004); null otherwise.</summary>
    string? EncodeFocus(bool focused);

    /// <summary>Pastes <paramref name="text"/>: bracketed or announced as the program asked, ESC
    /// stripped. The bytes arrive as a <see cref="TerminalEvent.Reply"/>.</summary>
    void Paste(string text);

    /// <summary>Lines kept above the screen. Applied to the normal screen; set while the
    /// alternate screen is up, it is applied when the program returns.</summary>
    void SetScrollback(int lines);

    /// <summary>The cell's size in device pixels, which the window-size reports answer with
    /// (CSI 14 t, CSI 16 t) and pictures are laid out against; until it is set the reports
    /// answer zeroes. <paramref name="scale"/> is device pixels per layout unit.</summary>
    void SetCellPixels(double width, double height, double scale);

    /// <summary>Moves animated pictures on by <paramref name="delta"/>; true when a frame
    /// changed, so the screen should be drawn again.</summary>
    bool AdvanceAnimations(TimeSpan delta);

    /// <summary>The current screen's buffer as logical lines, scrollback included: what search
    /// binds to. From <paramref name="fromLine"/> on (a <see cref="TerminalPosition.Line"/>), the
    /// logical line holding it first; 0 for all of it.</summary>
    List<LogicalLine> ReadLogicalLines(long fromLine = 0);

    /// <summary>Bumped by every feed, resize and scroll of the viewport, as
    /// <see cref="TerminalSnapshot.Generation"/>: equal generations, equal screens.</summary>
    long Generation { get; }

    /// <summary>Moves the viewport by <paramref name="lines"/> (negative is up, into the
    /// scrollback); 0 moves nothing.</summary>
    void ScrollViewport(int lines);
    void ScrollToBottom();

    /// <summary>The line at the viewport's top.</summary>
    long ViewportTop { get; }

    /// <summary>Puts line <paramref name="line"/> at the viewport's top, as far as there are lines;
    /// returns the one that is there.</summary>
    long ScrollTo(long line);

    /// <summary>The logical line holding <paramref name="line"/>, or the nearest one there is: from the
    /// oldest line kept to the last with text or the cursor.</summary>
    TextLine ReadLine(long line);

    /// <summary>The text from <paramref name="start"/> to <paramref name="end"/> (exclusive), wrapped
    /// rows joined, other lines ending in "\n", trailing blanks dropped. Here and in every other text of
    /// this interface, the cell a wide character leaves at a row's end (<see cref="CellFlags.WrapGap"/>)
    /// is none of it.</summary>
    string GetText(TerminalPosition start, TerminalPosition end);

    /// <summary>The word around <paramref name="at"/>, for a double click.</summary>
    (TerminalPosition Start, TerminalPosition End) WordAt(TerminalPosition at);

    /// <summary>The logical line around <paramref name="at"/> (wrapped rows included), for a triple click.</summary>
    (TerminalPosition Start, TerminalPosition End) LineAt(TerminalPosition at);

    event Action<TerminalEvent>? Event;
}
