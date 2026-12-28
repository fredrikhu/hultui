using System.Text;
using XTerm.Common;

namespace XTerm.Buffer;

/// <summary>
/// Main terminal buffer that manages the active screen and scrollback.
/// </summary>
public class TerminalBuffer
{
    private readonly CircularList<BufferLine> _lines;
    private readonly bool _hasScrollback;
    private int _yDisp;
    private int _yBase;
    private int _y;
    private int _x;
    private int _scrollBottom;
    private int _scrollTop;
    private int _scrollLeft;
    private int _scrollRight;
    private int _cols;
    private int _rows;

    /// <summary>
    /// The absolute line index of the top of the viewport in the buffer.
    /// In XTerm.js this is 'ydisp'. This represents the current scroll position.
    /// </summary>
    public int ViewportY
    {
        get => _yDisp;
        set => _yDisp = Math.Clamp(value, 0, _yBase);
    }

    /// <summary>
    /// The absolute line index where new content is being written.
    /// In XTerm.js this is 'ybase'. This represents the bottom of the active content.
    /// </summary>
    public int BaseY => _yBase;

    /// <summary>
    /// Total number of lines in the buffer (scrollback + active lines).
    /// </summary>
    public int Length => _lines.Length;

    /// <summary>
    /// Whether the viewport is at the bottom (showing latest content).
    /// In xterm.js: ydisp === ybase means we're at the bottom.
    /// </summary>
    public bool IsAtBottom => _yDisp >= _yBase;

    /// <summary>
    /// Number of columns in the buffer.
    /// </summary>
    public int Cols => _cols;

    /// <summary>
    /// Number of rows in the buffer (viewport height).
    /// </summary>
    public int Rows => _rows;

    // Legacy properties for backward compatibility
    public int YDisp => _yDisp;
    public int YBase => _yBase;
    public int Y => _y;
    public int X => _x;
    public int ScrollTop => _scrollTop;
    public int ScrollBottom => _scrollBottom;

    /// <summary>The leftmost column of the scrolling region. Zero unless DECSLRM narrowed it.</summary>
    public int ScrollLeft => _scrollLeft;

    /// <summary>The rightmost column of the scrolling region. The last column unless DECSLRM narrowed it.</summary>
    public int ScrollRight => _scrollRight;

    /// <summary>
    /// True while the scrolling region spans every column, which is the ordinary case.
    /// </summary>
    /// <remarks>
    /// Worth testing before anything else, because a full-width region scrolls by moving whole LINES
    /// through the ring -- which is what feeds the scrollback and what the line recycling depends on.
    /// Narrowed margins cannot use that path at all: only part of each line moves, the rest stays,
    /// and nothing is promoted to scrollback. Two implementations, and this decides between them.
    /// </remarks>
    public bool MarginsAreFullWidth => _scrollLeft == 0 && _scrollRight >= _cols - 1;

    public CircularList<BufferLine> Lines => _lines;

    /// <summary>
    /// Fired when lines are trimmed from the start of the buffer.
    /// </summary>
    public event Action<int>? Trimmed;

    /// <summary>
    /// Whether scrolling reuses the scrollback line it is about to discard instead of allocating a
    /// new one. On by default. Turn it off if a consumer holds <see cref="BufferLine"/> references
    /// across writes; see the invariant documented in <c>ScrollUp</c>.
    /// </summary>
    public bool RecycleScrolledLines { get; set; } = true;

    /// <summary>
    /// Supplies the attributes for cells exposed by scrolling. The input handler owns the current
    /// rendition state; the buffer pulls it only when it needs to create a blank.
    /// </summary>
    internal Func<AttributeData>? EraseAttributesProvider { get; set; }

    /// <summary>
    /// Whether the program runs behind ConPTY now (<see cref="Options.TerminalOptions.ResizeAsConPty"/>).
    /// <see cref="ResizeAsConPty"/> is only what the last resize found.
    /// </summary>
    internal Func<bool>? BehindConPty { get; set; }

    /// <summary>
    /// Saved cursor state for DECSC/DECRC.
    /// </summary>
    public class SavedCursor
    {
        public int X { get; set; }
        public int Y { get; set; }
        public AttributeData Attr { get; set; }
        public CharsetMode Charset { get; set; }

        /// <summary>Origin mode travels with the cursor: DECRC restores the frame it was saved in.</summary>
        public bool OriginMode { get; set; }

        /// <summary>
        /// Whether the saved position was the one-past-the-end spot a filled line leaves behind.
        /// Without it, restoring onto a full line printed the next character over the last one.
        /// </summary>
        public bool PendingWrap { get; set; }

        /// <summary>
        /// What G0-G3 were designated to when the cursor was saved, indexed by <see
        /// cref="CharsetMode"/>. <see cref="Charset"/> records which G-set was selected; this
        /// records what each one MEANT, because ESC ( 0 replaces a designation rather than the
        /// selection, and DECRC has to put both back.
        ///
        /// It lives here, with the rest of the saved state, because DECSC is per-screen: an
        /// application that saves and restores inside the alternate buffer must not disturb what
        /// the normal buffer had saved.
        ///
        /// A fixed array of four rather than a copied Dictionary, allocated on the first DECSC
        /// and reused after: DECSC is not rare -- a full-screen program saves and restores the
        /// cursor on every redraw -- and copying a dictionary allocated once per save. There are
        /// exactly four G-slots and the enum numbers them from zero, so the save is four
        /// writes. Null means DECSC has not run on this screen, which is what tells DECRC to
        /// leave the designations alone.
        ///
        /// The DESIGNATION each slot held, not the table it had resolved to. The two differ once
        /// a mode moves under them: DECNRCM re-resolves every designation, so a slot restored as
        /// a table carries whatever identifier was designated AFTER the save, and the next
        /// DECNRCM re-resolves the restored slot into that instead. The identifier carries the
        /// space it came from for the same reason -- 'A' is the United Kingdom set in the 94-set
        /// space and ISO Latin-1 in the 96-set one.
        ///
        /// Internal, unlike the rest of this class: it is DECSC scratch that a consumer cannot do
        /// anything with, and it was public only by having been written that way. Narrowing it now
        /// costs nothing -- the property arrived in #93, after v1.2, so no released package has
        /// ever carried it -- and it stops the shape of an internal detail being an API question
        /// every time DECSC learns something new.
        /// </summary>
        internal (string Id, bool NinetySix)[]? Designations { get; set; }

        public SavedCursor()
        {
            X = 0;
            Y = 0;
            Attr = AttributeData.Default;
            Charset = CharsetMode.G0;
        }
    }

    public SavedCursor SavedCursorState { get; set; }

    /// <summary>
    /// Forgets what DECSC saved on this screen, so a later DECRC restores the initial state
    /// rather than whatever was current before a RIS.
    /// </summary>
    public void ResetSavedCursor() => SavedCursorState = new SavedCursor();

    public TerminalBuffer(int cols, int rows, int scrollback, bool hasScrollback = true)
    {
        _hasScrollback = hasScrollback;
        _cols = cols;
        _rows = rows;
        _lines = new CircularList<BufferLine>(rows + scrollback);
        _yDisp = 0;
        _yBase = 0;
        _y = 0;
        _x = 0;
        _scrollTop = 0;
        _scrollBottom = rows - 1;
        _scrollLeft = 0;
        _scrollRight = cols - 1;
        SavedCursorState = new SavedCursor();

        // Initialize buffer with empty lines
        for (int i = 0; i < rows; i++)
        {
            _lines.Push(new BufferLine(cols, BufferCell.Space));
        }
    }

    private bool IsReflowEnabled => _hasScrollback && (ResizeAsConPty || _lines.MaxLength > _rows);

    /// <summary>
    /// Reflow the wrapped line holding the cursor too, and move the cursor with its text.
    /// </summary>
    /// <remarks>
    /// Off by default, which is xterm.js's rule: that line is left to the application ("the
    /// program will handle fixing up wrapped lines with the cursor"), and a narrowing cuts it to
    /// the new width. A shell on a Unix pty redraws its prompt on SIGWINCH, so the cut is painted
    /// over. Behind Windows' ConPTY nothing is: ConPTY reflows its own copy of the screen, as
    /// Windows Terminal does, and repaints nothing -- the prompt and the command being typed stay
    /// cut, and the next echo lands where ConPTY's cursor is rather than where this one was left.
    /// </remarks>
    public bool ReflowCursorLine { get; set; }

    /// <summary>
    /// Resize as Windows' console host does behind ConPTY (<see cref="Options.TerminalOptions.ResizeAsConPty"/>).
    /// </summary>
    public bool ResizeAsConPty { get; set; }

    /// <summary>
    /// What the console host makes of its screen in a resize: the row its cursor ends on, and how many cells
    /// there are from the first one of the screen to the end of that line.
    /// </summary>
    private readonly record struct ConsoleScreen(int CursorRow, int TopCells);

    /// <summary>
    /// Works out where the console host will have its cursor, before anything here has moved.
    /// </summary>
    /// <remarks>
    /// This is the host's own rule (<c>TextBuffer::Reflow</c> in microsoft/terminal), at every change of size.
    /// It wraps the rows of its screen again, down to the last one with text or the cursor. When there
    /// are more than the new screen has, the first ones go, but never the cursor's. It has nothing above
    /// the screen, so a line that begins up there is wrapped from the screen's first cell, and that
    /// can take other rows than the whole line takes here.
    /// </remarks>
    private ConsoleScreen ReflowConsole(int newCols, int newRows)
    {
        // The host cuts the alternate screen, and keeps the cursor's row.
        if (!_hasScrollback)
            return new ConsoleScreen(Math.Min(_y, newRows - 1), 0);

        var cursor = _yBase + _y;
        var last = LastRowOfConsole();

        var starts = new List<(int Row, int Column, bool GoesOn)>();
        var cursorRow = 0;
        var filled = newCols;
        var goesOn = false;
        var (row, column) = ConsoleTop();
        for (; row <= last; row++, column = 0)
        {
            var line = _lines[row]!;
            var end = TextEnd(row);
            do
            {
                if (filled >= newCols)
                {
                    starts.Add((row, column, goesOn));
                    filled = 0;
                    goesOn = true;
                }
                if (row == cursor && _x >= column)
                    cursorRow = starts.Count - 1;

                var take = Math.Clamp(end - column, 0, newCols - filled);
                // A wide character with one column left goes to the next row.
                if (take > 0 && column + take < end && newCols > 1 && line.GetWidth(column + take - 1) == 2)
                    take--;
                column += take;
                filled = column < end ? newCols : filled + take;
            } while (column < end);

            if (!WrapsOn(row))
                (filled, goesOn) = (newCols, false);
        }

        if (starts.Count == 0)
            return new ConsoleScreen(0, 0);
        var top = Math.Max(0, Math.Min(starts.Count, cursorRow + newRows) - newRows);
        var lastOfLine = top;
        while (lastOfLine + 1 < starts.Count && starts[lastOfLine + 1].GoesOn)
            lastOfLine++;
        return new ConsoleScreen(cursorRow - top, CellsToLineEnd(starts[top].Row, starts[top].Column)
            - BlankCellsAtLineEnd(starts[lastOfLine].Row, starts[lastOfLine].Column));
    }

    /// <summary>
    /// The last row the console host wraps again: the last one with text, or the cursor's. A blank row that
    /// goes on in the next one counts as full of text (<see cref="ConsoleWraps"/>).
    /// </summary>
    private int LastRowOfConsole()
    {
        var last = Math.Min(_lines.Length, _yBase + _rows) - 1;
        while (last > _yBase + _y && _lines[last]!.GetTrimmedLength() == 0 && !WrapsOn(last))
            last--;
        return last;
    }

    /// <summary>
    /// The cell that is the first of the console host's screen. That is this screen's first one, unless the
    /// host has lost the start of the line there and has wrapped the rest of it by itself.
    /// </summary>
    private (int Row, int Column) ConsoleTop()
    {
        var row = _yBase;
        var lead = _lines[LineStart(row)]!.ConPtyLead;
        while (lead > 0 && row > 0 && _lines[row]!.IsWrapped)
        {
            lead -= TextEnd(--row);
            if (lead <= 0)
                return (row, -lead);
        }
        while (lead < 0)
        {
            var end = TextEnd(row);
            if (-lead < end || !WrapsOn(row))
                return (row, Math.Min(-lead, end));
            lead += end;
            row++;
        }
        return (row, 0);
    }

    /// <summary>
    /// Puts the cursor on the row the console host has it on, by where the screen begins in the buffer.
    /// </summary>
    private void PlaceScreen(ConsoleScreen console, int newRows, int newMaxLength, bool following)
    {
        // Text below the cursor can have pushed the cursor's own line out of a small buffer.
        var cursor = Math.Clamp(_yBase + _y, 0, _lines.Length - 1);
        var top = Math.Max(0, cursor - console.CursorRow);
        // The host has nothing below its screen, and blank rows where the text ends before it does.
        while (_lines.Length > top + newRows)
            _lines.Pop();
        // Those blank rows need slots too. In a full buffer the oldest rows make way.
        var dropped = Math.Max(0, top + newRows - newMaxLength);
        if (dropped > 0)
        {
            _lines.TrimStart(dropped);
            Trimmed?.Invoke(dropped);
            top -= dropped;
            cursor -= dropped;
            _yDisp = Math.Max(0, _yDisp - dropped);
        }
        while (_lines.Length < top + newRows)
            _lines.Push(new BufferLine(_cols, BufferCell.Space));

        _yBase = top;
        _y = cursor - top;
        _yDisp = following ? top : Math.Min(_yDisp, top);
        if (_hasScrollback)
            _lines[LineStart(top)]!.ConPtyLead = console.TopCells - CellsToLineEnd(top, 0);
    }

    private int IndexOfLine(BufferLine line)
    {
        var row = _lines.Length - 1;
        while (row >= 0 && !ReferenceEquals(_lines[row], line))
            row--;
        return row;
    }

    /// <summary>Drops the blank rows at the end of the buffer, down to <paramref name="row"/>, which stays.</summary>
    private void DropBlankRowsBelow(int row)
    {
        while (_lines.Length - 1 > row
               && _lines[_lines.Length - 1] is var last
               && IsBlankLine(last)
               && last is not { HasImages: true })
        {
            _lines.Pop();
        }
    }

    private bool WrapsOn(int row) => row + 1 < _lines.Length && _lines[row + 1]!.IsWrapped;

    /// <summary>The first row there is of the line that <paramref name="row"/> is in.</summary>
    private int LineStart(int row)
    {
        while (row > 0 && _lines[row]!.IsWrapped)
            row--;
        return row;
    }

    /// <summary>The column after the text of a row, in which the cursor's cell counts as text.</summary>
    private int TextEnd(int row)
    {
        var line = _lines[row]!;
        var end = !WrapsOn(row) ? line.GetTrimmedLength()
            : BufferReflow.EndsInWrapGap(line, _lines[row + 1], _cols) ? _cols - 1
            : _cols;
        return row == _yBase + _y ? Math.Max(end, Math.Min(_x + 1, _cols)) : end;
    }

    private int CellsToLineEnd(int row, int column)
    {
        var cells = TextEnd(row) - column;
        while (WrapsOn(row))
            cells += TextEnd(++row);
        return cells;
    }

    /// <summary>
    /// How many of <see cref="CellsToLineEnd"/> come after the text there. In the last row of a line the host
    /// does not count them in the next resize: it only knows where the text ends.
    /// </summary>
    private int BlankCellsAtLineEnd(int row, int column)
    {
        var blank = 0;
        for (var goesOn = true; goesOn; row++, column = 0)
        {
            goesOn = WrapsOn(row);
            var end = TextEnd(row);
            var text = Math.Min(row == _yBase + _y ? Math.Max(_lines[row]!.GetTrimmedLength(), _x + 1) : _lines[row]!.GetTrimmedLength(), end);
            blank = text > column ? end - text : blank + end - column;
        }
        return blank;
    }

    /// <summary>
    /// The cursor, held as a cell that takes the place of the one under it while its group reflows, and
    /// so moves with the text. <c>Cell</c> is what was there. <c>Past</c> is a cursor with a pending
    /// wrap, which stands after the cell rather than on it.
    /// </summary>
    /// <remarks>
    /// The cell counts as text, so a row is as long as it takes to hold the cursor: one that stands in the
    /// blanks after a prompt keeps its distance from the prompt, on the next row if need be. An offset into
    /// the text had no row to go to there, and ended on the last character. Windows' console host,
    /// which ConPTY runs, has the same rule, so the two agree on where the cursor's row is.
    /// </remarks>
    private readonly record struct CursorAnchor(BufferCell Cell, bool Past);

    /// <summary>The code point of an anchor's cell, which no text can have.</summary>
    private const int AnchorCodePoint = -1;

    /// <summary>The code point that holds a blank row while it reflows, which no text can have either.</summary>
    private const int BlankRowCodePoint = -2;

    /// <summary>
    /// Behind ConPTY, before a reflow: puts a cell that counts as text in each blank row that a wrapped line on
    /// the screen ends in. Returns the cells that were there, or null when there is no such row.
    /// </summary>
    /// <remarks>
    /// Rows that move in a part of the screen, and erases, leave such lines there (<see cref="ConsoleWraps"/>). To the host a
    /// blank row is a part of the line like any other, and it can still take a row of its own. A reflow here
    /// ends the line with its text, and every row below would be too high.
    /// </remarks>
    /// <param name="fullRow">What <see cref="EndLastLine"/> returned.</param>
    private Stack<BufferCell>? HoldBlankLastRows(int fullRow)
    {
        Stack<BufferCell>? held = null;
        var cursor = _yBase + _y;
        // The host leaves out what is below.
        var last = fullRow >= 0 ? fullRow : LastRowOfConsole();
        for (var row = _yBase; row < last; row++)
        {
            var line = _lines[row]!;
            // In the cursor's row its own cell does this.
            if (!line.IsWrapped || row == cursor || WrapsOn(row) || line.GetTrimmedLength() > 0)
                continue;
            (held ??= new()).Push(line[0]);
            line[0] = new BufferCell(BlankRowCodePoint, 1, line[0].Attributes);
        }
        // All of this one counts, up to its last cell.
        if (fullRow >= 0 && _lines[fullRow]![_cols - 1] is var cell && (cell.IsSpace() || cell.IsEmpty()))
        {
            (held ??= new()).Push(cell);
            _lines[fullRow]![_cols - 1] = new BufferCell(BlankRowCodePoint, 1, cell.Attributes);
        }
        return held;
    }

    /// <summary>
    /// Behind ConPTY, in every resize: ends the last line that the console host wraps again in its last row, when
    /// that goes on in a blank one. Returns that row, or -1.
    /// </summary>
    /// <remarks>
    /// Erases leave such lines (<c>ESC[J</c> in or above a wrapped one). The host counts the row as full, but
    /// has no wrap on the last one it makes of the line. So each resize takes a blank row off its end, and how
    /// many there are decides how far the text above goes up in a smaller window.
    /// </remarks>
    private int EndLastLine()
    {
        var last = LastRowOfConsole();
        if (!WrapsOn(last))
            return -1;
        _lines[last + 1]!.IsWrapped = false;
        DropBlankRowsBelow(last);
        return last;
    }

    private void ReleaseBlankLastRows(Stack<BufferCell> held)
    {
        // From the bottom: a full buffer may have dropped the first ones.
        for (var row = _lines.Length - 1; row >= 0 && held.Count > 0; row--)
        {
            if (_lines[row]!.IndexOf(BlankRowCodePoint) is >= 0 and var column)
                _lines[row]![column] = held.Pop();
        }
    }

    private static bool IsBlankLine(BufferLine? line) => line is null || (!line.IsWrapped && line.GetTrimmedLength() == 0);

    private CursorAnchor? CaptureCursorAnchor()
    {
        var abs = _yBase + _y;
        if (abs < 0 || abs >= _lines.Length)
            return null;

        var start = abs;
        while (start > 0 && _lines[start]!.IsWrapped)
            start--;
        var end = abs;
        while (end + 1 < _lines.Length && _lines[end + 1]!.IsWrapped)
            end++;

        var group = new List<BufferLine>(end - start + 1);
        for (var i = start; i <= end; i++)
            group.Add(_lines[i]!);
        if (BufferReflow.IsUnreflowable(group))
            return null;

        var past = PendingWrap && _x > 0;
        // A wide character written at one column leaves the cursor two past it.
        var column = past ? Math.Min(_x, _cols) - 1 : _x;
        if (column < 0 || column >= _cols)
            return null;

        var line = _lines[abs]!;
        // The cell a wide character left at the row's end goes away in a reflow. On it or after it, the
        // place is that of the character.
        if (column == _cols - 1 && abs < end && BufferReflow.EndsInWrapGap(line, _lines[abs + 1], _cols))
        {
            line = _lines[abs + 1]!;
            column = 0;
            past = false;
        }

        var cell = line[column];
        line[column] = new BufferCell(AnchorCodePoint, cell.Width, cell.Attributes);
        return new CursorAnchor(cell, past);
    }

    private void RestoreCursorAnchor(CursorAnchor anchor, int newCols, int newRows)
    {
        // From the bottom, where the cursor nearly always is.
        var abs = _lines.Length;
        var column = -1;
        while (column < 0 && --abs >= 0)
            column = _lines[abs]!.IndexOf(AnchorCodePoint);
        if (abs < 0)
            return;   // trimmed out of the scrollback with the rows above it

        _lines[abs]![column] = anchor.Cell;
        var top = _yBase;
        if (abs > top + newRows - 1)
            top = abs - (newRows - 1);
        // Text below the cursor has grown past the bottom, and pushed the cursor's line off the top.
        else if (abs < top)
            top = abs;
        top = Math.Clamp(top, 0, Math.Max(0, _lines.Length - newRows));
        if (top != _yBase)
        {
            if (_yDisp == _yBase)
                _yDisp = top;
            _yBase = top;
        }

        _y = Math.Clamp(abs - _yBase, 0, Math.Max(0, newRows - 1));
        _x = Math.Min(anchor.Past ? column + Math.Max(anchor.Cell.Width, 1) : column, newCols);
        PendingWrap = anchor.Past && _x > _scrollRight;
    }

    /// <summary>
    /// Gets a line from the buffer.
    /// </summary>
    public BufferLine? GetLine(int y)
    {
        // The signature promises null for a row that is not there; forwarding straight to the ring
        // threw IndexOutOfRangeException instead, so every caller written against the nullable
        // contract was one stale row index away from taking down the write loop.
        if (y < 0 || y >= _lines.Length)
            return null;

        return _lines[y];
    }

    /// <summary>
    /// Gets a blank line (filled with null cells).
    /// </summary>
    public BufferLine GetBlankLine(AttributeData attr, bool isWrapped = false)
    {
        var fillCell = BufferCell.Space;
        fillCell.Attributes = attr;
        return new BufferLine(_cols, fillCell) { IsWrapped = isWrapped };
    }

    /// <summary>
    /// Scrolls the scrolling region up, dispatching on the margins: full-width margins move whole
    /// lines through the ring, narrowed margins move only the margin columns as a box.
    /// </summary>
    /// <param name="lines">How many rows to scroll by.</param>
    /// <param name="isWrapped">
    /// Whether the line this scroll makes room for continues the previous one. Honoured only on
    /// the full-width path: a box scroll neither sets nor clears any line's flag, for the reasons
    /// the body explains.
    /// </param>
    /// <param name="lineFeed">
    /// Whether a line feed or a wrap at the bottom of the region scrolls it, and not CSI S. Behind ConPTY the
    /// two leave other wraps.
    /// </param>
    /// <remarks>
    /// The full-width path matches xterm.js <c>Buffer.scroll()</c> — promotion to scrollback
    /// included. None of that applies to the narrowed path: xterm.js has no left/right margins,
    /// no lines move through the ring, and nothing reaches scrollback.
    /// </remarks>
    public void ScrollUp(int lines, bool isWrapped = false, bool lineFeed = true)
    {
        // Decided here rather than at each call site. Every path that scrolls -- a wrap at the
        // bottom of the region, LF, IND, DECSTBM's own scroll -- arrives through this, so putting
        // the choice anywhere else means finding all of them and finding them again next time.
        //
        // isWrapped is DELIBERATELY not forwarded. It is a per-LINE flag -- "this line continues
        // the previous one" -- and a margin scroll moves a column BOX, not lines: every line in
        // the region keeps its content outside the margins, so marking the bottom line wrapped
        // would claim continuation for content that never moved, and a later reflow would merge
        // full lines an application laid out separately. There is no per-line value that can
        // describe a box continuation, so the flags of the untouched outside content win, and a
        // box scroll neither sets nor clears any line's flag.
        if (!MarginsAreFullWidth)
        {
            ScrollMarginColumns(_scrollTop, _scrollBottom, lines, up: true, BlankFill());
            return;
        }

        // When the whole screen goes up into the scrollback, every row keeps the one above it.
        var whole = _scrollTop == 0 && _scrollBottom == _rows - 1 && _lines.MaxLength > _rows;
        var console = whole && lineFeed ? null : ConsoleWraps(_scrollTop, _scrollBottom, -lines, isWrapped, lineFeed);

        for (int i = 0; i < lines; i++)
        {
            BufferLine newLine;

            // Only the full-screen scroll region contributes to scrollback.
            // Top-anchored partial regions reserve rows below the margin and
            // must scroll in place so prompts/status rows are not promoted.
            if (_scrollTop == 0 && _scrollBottom == _rows - 1 && _lines.MaxLength > _rows)
            {
                DropRowsBelowScreen();

                // Reuse the line the ring is about to drop, rather than allocating a replacement.
                //
                // At capacity, Push overwrites the oldest slot -- so the oldest line becomes garbage
                // on every single scrolled line. At 240 columns that is several KB per line, and it
                // showed up as ~19 gen0 collections per million characters on short-line output.
                // Handing that same line back as the new blank one turns the allocation into a fill.
                //
                // INVARIANT this relies on: nothing outside the buffer retains a BufferLine across a
                // write. Within this library that holds -- SelectionManager tracks coordinates and
                // adjusts them on Trimmed, it does not hold line objects. Renderers must fetch lines
                // from Buffer.Lines per frame rather than caching them; per-line render state belongs
                // in BufferLine.Cache, which ResetInPlace clears. Set RecycleScrolledLines to false
                // if a consumer cannot honour that.
                if (RecycleScrolledLines
                    && _lines.TryPeekEvictionCandidate(out var recycled)
                    && recycled.Length == _cols)
                {
                    var fill = BufferCell.Space;
                    fill.Attributes = EraseAttributes();
                    recycled.ResetInPlace(fill, isWrapped);
                    newLine = recycled;
                }
                else
                {
                    newLine = GetBlankLine(EraseAttributes(), isWrapped);
                }

                // When scrollTop is 0, the top line goes into scrollback.
                // In xterm.js: push new line first, then increment yBase and yDisp.
                // This causes the circular list to potentially recycle the oldest line.

                // Check if we're at max capacity - if so, yBase stays the same but 
                // the buffer rotates. If not, yBase increments.
                var willBeRecycled = _lines.Length >= _lines.MaxLength;

                // Push the new line at the end (bottom of screen in buffer terms)
                _lines.Push(newLine);

                if (willBeRecycled)
                {
                    Trimmed?.Invoke(1);
                }

                // Only increment yBase if the buffer didn't recycle
                if (!willBeRecycled)
                {
                    _yBase++;
                }

                // If yDisp was at the bottom, keep it there
                if (_yDisp + 1 < _yBase)
                {
                    // User was scrolled up, don't auto-scroll
                }
                else
                {
                    _yDisp = _yBase;
                }
            }
            else
            {
                // A partial scroll region drops a line from the middle of the ring, not the oldest
                // slot, so there is nothing safe to recycle here.
                newLine = GetBlankLine(EraseAttributes(), isWrapped);

                // Scroll region is not at top of screen.
                // Remove line from scroll region top and add blank at bottom.
                // Use yBase offset for correct absolute positioning.
                var scrollRegionStart = _yBase + _scrollTop;
                var scrollRegionEnd = _yBase + _scrollBottom;

                // The splice below is what IL and DL do, so it owes any block it tears the same.
                // Flag tested HERE: a DECSTBM region scrolls once per newline — the tmux shape —
                // and no bench corpus walks this path to catch a method call per line.
                if (HasMultiRowSizedRuns)
                    EraseSizedRunsSplitBy(scrollRegionStart, scrollRegionEnd);

                // Delete the line at the top of scroll region
                _lines.Splice(scrollRegionStart, 1);

                // Insert blank line at bottom of scroll region
                _lines.Splice(scrollRegionEnd, 0, newLine);
            }
        }

        if (!whole || console is not null)
            EndLinesTornBy(_scrollTop, _scrollBottom, -lines, console, intoScrollback: whole);
    }

    /// <summary>
    /// Scrolls the scrolling region down — reverse scrolling — with the same dispatch as
    /// <see cref="ScrollUp"/>: whole lines when the margins are full width, a column box when
    /// they are narrowed. Nothing reaches scrollback in either direction.
    /// </summary>
    public void ScrollDown(int lines)
    {
        if (!MarginsAreFullWidth)
        {
            ScrollMarginColumns(_scrollTop, _scrollBottom, lines, up: false, BlankFill());
            return;
        }

        var console = ConsoleWraps(_scrollTop, _scrollBottom, lines);

        for (int i = 0; i < lines; i++)
        {
            // Calculate absolute positions in the buffer
            var scrollRegionStart = _yBase + _scrollTop;
            var scrollRegionEnd = _yBase + _scrollBottom;

            if (HasMultiRowSizedRuns)
                EraseSizedRunsSplitBy(scrollRegionStart, scrollRegionEnd);

            // Remove line from scroll region bottom
            _lines.Splice(scrollRegionEnd, 1);

            // Add blank line at top of scroll region
            var newLine = GetBlankLine(EraseAttributes());
            _lines.Splice(scrollRegionStart, 0, newLine);
        }

        EndLinesTornBy(_scrollTop, _scrollBottom, lines, console);
    }

    /// <summary>
    /// After whole rows have moved in a part of the screen: a row that has another one above it than before
    /// does not continue that one.
    /// </summary>
    /// <param name="top">The first row of that part, on the screen.</param>
    /// <param name="bottom">Its last row.</param>
    /// <param name="by">How many rows down its text moved; negative is up.</param>
    /// <param name="console">What <see cref="ConsoleWraps"/> gave before the move.</param>
    /// <param name="intoScrollback">Whether the rows that left the top are above the first one now.</param>
    /// <param name="inOneLine">Whether the program took rows out of one line, or put rows into it
    /// (<see cref="IsInsideOneLine"/>). It is one line still, with the new rows in it.</param>
    /// <remarks>
    /// <para>The mark is on the lower row of the two and goes with it, so without this a reflow joins it to
    /// whatever is above it now: the first and last rows of a line whose middle went away, or a blank row and
    /// the text below it. xterm.js does so. VTE ends the line at both edges, and so does this.</para>
    /// <para>Rows that move together stay together.</para>
    /// </remarks>
    internal void EndLinesTornBy(int top, int bottom, int by, bool[]? console, bool intoScrollback = false,
                                 bool inOneLine = false)
    {
        if (console is not null)
        {
            for (var i = intoScrollback ? 1 : 0; i < console.Length; i++)
                Mark(top + i, console[i]);
            return;
        }

        if (by < 0)
            Mark(top, inOneLine);
        else if (top + by <= bottom)
            Mark(top + by, inOneLine);
        for (var row = top; inOneLine && row < Math.Min(top + by, bottom + 1); row++)
            Mark(row, true);
        Mark(bottom + 1, false);

        void Mark(int row, bool wrapped)
        {
            if (row < _rows && GetLine(_yBase + row) is { } line)
                line.IsWrapped = wrapped;
        }
    }

    /// <summary>
    /// Before a program deletes rows (DL) or inserts some (IL): whether the rows from <paramref name="first"/> to
    /// <paramref name="last"/>, on the screen, all continue the one above them.
    /// </summary>
    /// <remarks>
    /// <para>zsh edits a command longer than the screen is wide that way. When an edit moves the text by whole
    /// rows, it deletes the row that went, or inserts one and writes it, and the command is one line still. VTE
    /// ends the line there.</para>
    /// <para>Not from the screen's first row: the program cannot know what is above it.</para>
    /// </remarks>
    internal bool IsInsideOneLine(int first, int last)
    {
        if (first <= 0)
            return false;
        for (var row = first; row <= last; row++)
            if (GetLine(_yBase + row) is not { IsWrapped: true })
                return false;
        return true;
    }

    /// <summary>
    /// Behind ConPTY, before whole rows move: which of them the console host has as continuations afterwards,
    /// from <paramref name="top"/> to the row below <paramref name="bottom"/>. Null anywhere else.
    /// </summary>
    /// <remarks>
    /// <para>Which rows join decides the row the host has its cursor on after a resize, so they have to be the
    /// host's, also where it joins a blank row to a text. It marks the UPPER row of the two. A move
    /// copies each row with its mark (<c>TextBuffer::ScrollRows</c>), and the rows it empties keep the one
    /// they had: only their text is erased.</para>
    /// <para>A line feed in a region from the screen's first row on is the exception. The host then turns its
    /// whole buffer up by one and moves the rows below the region back down, so the emptied row has the mark of
    /// the row below it.</para>
    /// </remarks>
    internal bool[]? ConsoleWraps(int top, int bottom, int by, bool isWrapped = false, bool lineFeed = false)
    {
        if (BehindConPty?.Invoke() != true)
            return null;

        // Entry i is the host's mark on the row above `top + i`. It has nothing above its screen.
        bool Mark(int i) => top + i > 0 && top + i < _rows && GetLine(_yBase + top + i) is { IsWrapped: true };

        var height = bottom - top + 1;
        var marks = new bool[height + 1];
        for (var i = 0; i <= height; i++)
        {
            // The mark that came with the text, or the one an emptied row has kept.
            var from = i > 0 && i - by >= 1 && i - by <= height ? i - by : i;
            // The wrap that scrolls the region has marked its last row first.
            marks[i] = Mark(from) || (from == height && isWrapped);
        }

        if (lineFeed && top == 0)
            marks[height] = Mark(height + 1);
        return marks;
    }

    /// <summary>
    /// Scrolls the display by a specified amount.
    /// This only changes the viewport position, not the buffer content.
    /// </summary>
    public void ScrollDisp(int disp, bool suppressScrollEvent = false)
    {
        _yDisp = Math.Clamp(_yDisp + disp, 0, _yBase);
    }

    /// <summary>
    /// Scrolls the viewport to show a specific line.
    /// </summary>
    /// <param name="line">The absolute line number to scroll to</param>
    public void ScrollToLine(int line)
    {
        _yDisp = Math.Clamp(line, 0, _yBase);
    }

    /// <summary>
    /// Scrolls the display to the bottom (showing active screen).
    /// In xterm.js, yDisp = yBase means showing the active terminal area.
    /// </summary>
    public void ScrollToBottom()
    {
        _yDisp = _yBase;
    }

    /// <summary>
    /// Scrolls the display to the top.
    /// </summary>
    public void ScrollToTop()
    {
        _yDisp = 0;
    }

    /// <summary>
    /// Discards the scrollback — every line above the visible screen — leaving the visible screen and the
    /// cursor untouched.
    /// </summary>
    /// <remarks>
    /// <para>This is what <c>CSI 3 J</c> asks for, and it is a different operation from erasing: the lines
    /// are REMOVED from the buffer rather than blanked, so the history is genuinely gone and cannot be
    /// scrolled back to.</para>
    /// <para><c>_yBase</c> and <c>_yDisp</c> must move with the lines. They are absolute indices into the
    /// buffer, so trimming from the start without adjusting them leaves the visible screen indexed at an
    /// offset that no longer exists, and the next write runs off the end of the list.</para>
    /// </remarks>
    /// <summary>
    /// Drops every image in the buffer, leaving the cells that held them as blanks.
    /// </summary>
    /// <remarks>
    /// The cells keep their attributes, so a picture drawn over a coloured background leaves that
    /// background behind rather than a hole. The images themselves are collected once their last
    /// reference goes.
    /// </remarks>
    public void ClearImages()
    {
        for (int i = 0; i < _lines.Length; i++)
        {
            _lines[i]?.ClearImages();
        }
    }

    /// <summary>
    /// Drops the rows that a resize left below the screen, once the screen scrolls or is erased.
    /// </summary>
    /// <remarks>
    /// The screen keeps the cursor's line, so text below the cursor can end up under its last row. It is
    /// kept there because the next resize, a taller or a wider one, brings it back. To the
    /// program those rows are gone, though: a scroll has to bring up a blank row and not one of these, and
    /// text it has cleared must not return.
    /// </remarks>
    internal void DropRowsBelowScreen()
    {
        while (_lines.Length > _yBase + Math.Max(_rows, 1))
            _lines.Pop();
    }

    public void ClearScrollback()
    {
        if (_yBase == 0)
            return;

        var dropped = _yBase;
        _lines.TrimStart(dropped);
        _yBase = 0;
        _yDisp = 0;

        // Anything tracking absolute rows -- a selection, a search result, a shell-integration
        // mark -- is now pointing above the buffer. Resize's trim path already reports itself;
        // this one did not, so CSI 3 J left the selection highlighting rows that had moved.
        Trimmed?.Invoke(dropped);
    }

    /// <summary>
    /// Scrolls the viewport by a relative number of lines.
    /// </summary>
    /// <param name="lines">Number of lines to scroll (negative = up, positive = down)</param>
    public void ScrollLines(int lines)
    {
        ScrollToLine(_yDisp + lines);
    }

    /// <summary>
    /// Sets the scroll region.
    /// </summary>
    public void SetScrollRegion(int top, int bottom)
    {
        _scrollTop = Math.Clamp(top, 0, _rows - 1);
        _scrollBottom = Math.Clamp(bottom, _scrollTop, _rows - 1);
    }

    /// <summary>
    /// Resets the scroll region to full screen.
    /// </summary>
    public void ResetScrollRegion()
    {
        _scrollTop = 0;
        _scrollBottom = _rows - 1;

        // The columns too. RIS and DECSTR both come through here, and leaving margins in
        // force across a full reset would hand the next application a region it never asked for and
        // has no reason to check.
        ResetLeftRightMargins();
    }

    /// <summary>
    /// Sets the left and right margins (DECSLRM). Both are inclusive and zero-based.
    /// </summary>
    /// <returns>False when the pair is degenerate, in which case nothing is changed.</returns>
    /// <remarks>
    /// A right margin at or left of the left one is refused rather than clamped. DEC requires the
    /// region to be at least two columns wide, and clamping a nonsense pair into a legal one leaves
    /// an application drawing into a region it did not ask for and cannot detect -- whereas ignoring
    /// it leaves the previous margins in force, which the application can at least query.
    /// </remarks>
    public bool SetLeftRightMargins(int left, int right)
    {
        left = Math.Clamp(left, 0, _cols - 1);
        right = Math.Clamp(right, 0, _cols - 1);

        if (right <= left)
            return false;

        _scrollLeft = left;
        _scrollRight = right;
        return true;
    }

    /// <summary>Widens the margins back to the whole screen.</summary>
    public void ResetLeftRightMargins()
    {
        _scrollLeft = 0;
        _scrollRight = _cols - 1;
    }

    /// <summary>
    /// Moves the margin columns of rows <paramref name="top"/>..<paramref name="bottom"/> by
    /// <paramref name="count"/> rows, filling what it vacates. The COLUMNS are not parameters:
    /// they are always the current left/right margins. Only the rows vary, and only because IL
    /// and DL scroll from the cursor's row rather than from the top of the region — which is why
    /// this is internal, not public: the row parameters are an implementation detail of its four
    /// callers (<see cref="ScrollUp"/>, <see cref="ScrollDown"/>, IL and DL), not an API.
    /// </summary>
    /// <remarks>
    /// <para>The narrowed-margin half of all four of those operations, and a different operation
    /// rather than a parameter on them. A full-width scroll moves whole LINES through the ring: the
    /// top line is promoted to scrollback and a blank one appended. Only part of each line moves
    /// here, so the lines stay where they are and their cells are copied between them -- and nothing
    /// reaches the scrollback, because half a line is not a line anyone could scroll back to.</para>
    /// <para>Copying row by row in the direction of travel, so a region taller than the distance
    /// moved does not overwrite what it has yet to read.</para>
    /// </remarks>
    internal void ScrollMarginColumns(int top, int bottom, int count, bool up, BufferCell fill)
    {
        if (count <= 0 || top > bottom)
            return;

        var left = _scrollLeft;
        var width = _scrollRight - _scrollLeft + 1;
        if (width <= 0)
            return;

        var rows = bottom - top + 1;
        count = Math.Min(count, rows);

        // A box scroll moves cells between lines while the runs describing them stay behind, so any
        // OSC 66 block inside the box -- or hanging into it from above -- is erased first. The same
        // rule the line-splicing scrolls follow, applied to the columns this one actually moves.
        if (HasMultiRowSizedRuns || AnySizedRunsIn(top, bottom))
        {
            for (var row = top; row <= bottom; row++)
            {
                EraseSizedRunsCovering(_yBase + row, left, width);
                _lines[_yBase + row]?.EraseSizedRunsReaching(left, width, 0);
            }

            RefreshMultiRowSizedRuns();
        }

        if (up)
        {
            for (var row = top; row <= bottom - count; row++)
                CopyMarginColumns(row + count, row, left, width);

            for (var row = bottom - count + 1; row <= bottom; row++)
                FillMarginColumns(row, left, width, fill);
        }
        else
        {
            for (var row = bottom; row >= top + count; row--)
                CopyMarginColumns(row - count, row, left, width);

            for (var row = top; row < top + count; row++)
                FillMarginColumns(row, left, width, fill);
        }
    }

    /// <summary>Whether any line in the given viewport rows carries a sized run.</summary>
    private bool AnySizedRunsIn(int top, int bottom)
    {
        for (var row = top; row <= bottom; row++)
        {
            if (_lines[_yBase + row] is { HasSizedRuns: true })
                return true;
        }

        return false;
    }

    /// <summary>The blank a scroll leaves behind, matching what the full-width path fills with.</summary>
    private BufferCell BlankFill()
    {
        var cell = BufferCell.Space;
        cell.Attributes = EraseAttributes();
        return cell;
    }

    private AttributeData EraseAttributes()
        => EraseAttributesProvider?.Invoke() ?? AttributeData.Default;

    private void CopyMarginColumns(int fromRow, int toRow, int left, int width)
    {
        var from = _lines[_yBase + fromRow];
        var to = _lines[_yBase + toRow];
        if (from is null || to is null)
            return;

        to.CopyCellsFrom(from, left, left, width, false);
    }

    private void FillMarginColumns(int row, int left, int width, BufferCell fill)
    {
        var line = _lines[_yBase + row];
        line?.Fill(fill, left, left + width);
    }

    /// <summary>
    /// Gets the absolute line index for a viewport-relative y coordinate.
    /// </summary>
    public int GetAbsoluteY(int y)
    {
        return _yBase + y;
    }

    /// <summary>
    /// Whether a block taller than one row has ever been written to this buffer.
    /// </summary>
    /// <remarks>
    /// The guard in front of <see cref="TryGetSizedRunCovering"/>, which the print path asks per
    /// character. Almost no session ever sets it, and one that does pays a bounded walk of at most
    /// <see cref="Common.TextSizing.MaxScale"/> minus one lines. It answers "is this worth looking
    /// for" rather than counting: a stale false would lose the skipping behaviour entirely, so it is
    /// only ever set by writing a tall block and cleared by
    /// <see cref="RefreshMultiRowSizedRuns"/>, which the operations that can remove the last one
    /// call.
    /// </remarks>
    public bool HasMultiRowSizedRuns { get; internal set; }

    /// <summary>
    /// The OSC 66 block, anchored on an EARLIER row, whose cells cover
    /// <paramref name="column"/> of <paramref name="absoluteRow"/>.
    /// </summary>
    /// <remarks>
    /// <para>A block <c>s</c> cells tall occupies <c>s</c> rows growing downwards from the line that
    /// describes it. Only the first of those rows holds the run; this is how the others are found,
    /// and it is what both the print path and a renderer need — the former to skip over cells that
    /// belong to a block, the latter to know not to draw its own text there.</para>
    /// <para>Rows below the first are found by looking UP rather than by marking them, so nothing
    /// has to be kept in step with a buffer that scrolls: scrolling moves a block and the rows it
    /// covers together, and their adjacency is the whole of the relationship.</para>
    /// </remarks>
    /// <param name="absoluteRow">Row to test, as an index into <see cref="Lines"/>.</param>
    /// <param name="column">Column to test.</param>
    /// <param name="run">The covering block.</param>
    /// <param name="anchorRow">The row the block is anchored on, which is always above.</param>
    public bool TryGetSizedRunCovering(int absoluteRow, int column, out LineSizedRun run, out int anchorRow)
    {
        for (var above = 1; above < Common.TextSizing.MaxScale; above++)
        {
            var row = absoluteRow - above;
            if (row < 0)
                break;

            var line = row < _lines.Length ? _lines[row] : null;
            if (line is null || !line.HasSizedRuns)
                continue;

            if (line.TryGetSizedRunAt(column, out var candidate) && candidate.Rows > above)
            {
                run = candidate;
                anchorRow = row;
                return true;
            }
        }

        run = default;
        anchorRow = -1;
        return false;
    }

    /// <summary>
    /// Erases every OSC 66 block anchored ABOVE <paramref name="absoluteRow"/> whose cells reach
    /// into the given columns of that row, blanking what is left of each on its own line.
    /// </summary>
    /// <remarks>
    /// The protocol's erase rule is about the region of the screen erased, not about a line: a block
    /// intersected anywhere -- including on a row it merely hangs over -- is erased whole. The
    /// controls that erase a line's own cells get that for free, because writing over any cell of a
    /// block destroys it; this is the other half, for the rows below the block's own.
    /// </remarks>
    public void EraseSizedRunsCovering(int absoluteRow, int column, int count)
    {
        if (!HasMultiRowSizedRuns || count <= 0)
            return;

        for (var above = 1; above < Common.TextSizing.MaxScale; above++)
        {
            var row = absoluteRow - above;
            if (row < 0)
                break;

            var line = row < _lines.Length ? _lines[row] : null;
            if (line is null || !line.HasSizedRuns)
                continue;

            line.EraseSizedRunsReaching(column, count, above);
        }
    }

    /// <summary>
    /// Erases every OSC 66 block that a splice of the rows <paramref name="regionStart"/> to
    /// <paramref name="regionEnd"/> would tear in half, and re-derives the search flag.
    /// </summary>
    /// <remarks>
    /// <para>A scroll of a PARTIAL region is the same buffer transformation <c>IL</c> and <c>DL</c>
    /// perform: a line is spliced out of the middle of the ring and a blank spliced in. Rows inside
    /// the region move together, so a block wholly inside one keeps its shape; the two blocks that
    /// do not survive are the one hanging INTO the region from above, whose lower rows are about to
    /// move away from it, and the one anchored inside the region that reaches OUT below it, whose
    /// lower rows are about to stay behind. Both are split, and the protocol has a split block
    /// erased.</para>
    /// <para>A full-screen scroll moves every row together and needs none of this, which is why the
    /// call sites ask only for the region they splice.</para>
    /// </remarks>
    internal void EraseSizedRunsSplitBy(int regionStart, int regionEnd)
    {
        if (!HasMultiRowSizedRuns)
            return;

        EraseSizedRunsCovering(regionStart, 0, _cols);

        for (var row = regionStart; row <= regionEnd; row++)
        {
            var line = row >= 0 && row < _lines.Length ? _lines[row] : null;
            if (line is null || !line.HasSizedRuns)
                continue;

            // A block on this row reaches past the region when it is taller than the rows left
            // below it, the last of which is the region's own bottom.
            line.EraseSizedRunsReaching(0, _cols, regionEnd - row + 1);
        }

        RefreshMultiRowSizedRuns();
    }

    /// <summary>
    /// Re-derives <see cref="HasMultiRowSizedRuns"/> from what the buffer actually holds.
    /// </summary>
    /// <remarks>
    /// The flag only ever turns itself on, because turning it off wrongly would lose the skipping
    /// behaviour while turning it on wrongly costs only a lookup. That leaves it to the operations
    /// that plausibly remove the last tall block -- clearing the screen, a reset -- to ask for it to
    /// be worked out again, which is worth doing because a stale true retires the print fast path
    /// for the rest of the session. The scan is bounded by the ring and only runs when the flag is
    /// set, so a session that has never drawn a tall block never pays for it.
    /// </remarks>
    public void RefreshMultiRowSizedRuns()
    {
        if (!HasMultiRowSizedRuns)
            return;

        for (int i = 0; i < _lines.Length; i++)
        {
            var line = _lines[i];
            if (line is null || !line.HasSizedRuns)
                continue;

            foreach (var run in line.SizedRuns)
            {
                if (run.Rows > 1)
                    return;
            }
        }

        HasMultiRowSizedRuns = false;
    }

    /// <summary>
    /// Sets how many lines of history this buffer keeps behind the screen.
    /// </summary>
    /// <remarks>
    /// The ring holds the screen and the history together, so its capacity is rows + scrollback and
    /// the scrollback is whatever the rows do not account for — the same arithmetic
    /// <see cref="Resize"/> uses to carry the history across a change of row count.
    ///
    /// Shrinking drops the OLDEST lines. <see cref="CircularList{T}.Resize"/> keeps the front of
    /// the list, which for a scrollback is precisely backwards: it would discard the screen the
    /// user is looking at and keep the history nobody asked to keep. So the front is trimmed first
    /// and the viewport recomputed against what is left, exactly as the resize path does.
    ///
    /// A buffer with no scrollback of its own — the alternate screen — ignores this.
    /// </remarks>
    public void SetScrollback(int scrollback)
    {
        if (!_hasScrollback)
            return;

        var newMaxLength = Math.Max(_rows, _rows + Math.Max(0, scrollback));
        if (newMaxLength == _lines.MaxLength)
            return;

        if (newMaxLength > _lines.MaxLength)
        {
            _lines.Resize(newMaxLength);
            return;
        }

        var amountToTrim = _lines.Length - newMaxLength;
        if (amountToTrim > 0)
        {
            // Read BEFORE the trim, because afterwards there is nothing left to tell it from.
            var wasFollowingBottom = _yDisp == _yBase;

            _lines.TrimStart(amountToTrim);
            Trimmed?.Invoke(amountToTrim);

            _yBase = Math.Max(0, _lines.Length - _rows);
            _yDisp = wasFollowingBottom
                ? _yBase
                : Math.Clamp(_yDisp - amountToTrim, 0, _yBase);
            SavedCursorState.Y = Math.Max(SavedCursorState.Y - amountToTrim, 0);
        }

        _lines.Resize(newMaxLength);
    }

    /// <summary>
    /// Resizes the buffer.
    /// </summary>
    public void Resize(int newCols, int newRows)
    {
        // Only a wrap chain drops its pictures now. Reflow re-wraps a logical line by copying
        // ranges of cells between lines, and a run anchored to a column would end up describing
        // content that is no longer there.
        //
        // Every other width change is free. A run keeps its NATURAL width and the renderer draws as
        // much of it as the line allows, so narrowing shows less of a picture and widening shows
        // more — with nothing destroyed and nothing to restore. Dropping every image on any width
        // change, as this did, lost pictures on the most common resize there is.
        if (newCols != _cols)
        {
            for (int i = 0; i < _lines.Length; i++)
            {
                var line = _lines[i];
                if (line is null)
                    continue;

                var next = i + 1 < _lines.Length ? _lines[i + 1] : null;
                // The cell a wide character left at the row's end is a blank once that character is
                // gone. It has to be told now: at the new width it is no longer in the last column.
                if (line.HadWrapGap && line.Length == _cols && !BufferReflow.EndsInWrapGap(line, next, _cols))
                    line.BlankWrapGap(_cols - 1);

                // Half a wide character counts as two columns, and in the last one that is one more than
                // the line has: the reflow would run past the end of its rows. Nothing here leaves
                // one any more, but a scroll or a copy inside margins still can.
                if (line.Length == _cols)
                    line.BlankHalfAtEnd();

                if (line.HasImages && (line.IsWrapped || next is { IsWrapped: true }))
                    line.ClearImages();
            }
        }

        var asConsole = ResizeAsConPty && _cols > 0 && newCols > 0 && newRows > 0 && _lines.Length > _yBase + _y;
        // The console host does the width first, at the old height, and then takes rows off
        // (ConhostInternalGetSet::ResizeWindow). Blank rows that were left of a line count in the first step only.
        if (asConsole && _hasScrollback && newCols != _cols && newRows < _rows)
            Resize(newCols, _rows);

        ConsoleScreen? console = asConsole ? ReflowConsole(newCols, newRows) : null;
        var following = _yDisp == _yBase;
        var savedRow = SavedCursorState.Y;
        var cursorLine = console is null ? null : _lines[_yBase + _y];

        var nullCell = BufferCell.Space;
        var newMaxLength = newRows + (_lines.MaxLength - _rows);

        if (newMaxLength > _lines.MaxLength)
        {
            _lines.Resize(newMaxLength);
        }

        if (_lines.Length > 0 && _cols < newCols)
        {
            for (int i = 0; i < _lines.Length; i++)
            {
                _lines[i]?.Resize(newCols, nullCell);
            }

            // One column holds the first half of a wide character. A reflow put the other in the next
            // row and joins them again. One that was written there gets its other half now, and a
            // second half whose first has been written over is a blank.
            if (_cols == 1)
            {
                for (int i = 0; i < _lines.Length; i++)
                {
                    if (_lines[i] is not { } line)
                        continue;

                    if (line.GetWidth(0) == 2)
                    {
                        if (!BufferReflow.HasSecondHalf(i + 1 < _lines.Length ? _lines[i + 1] : null))
                            line[1] = new BufferCell(0, 0, line[0].Attributes);
                    }
                    else if (line.GetWidth(0) == 0
                        && !(line.IsWrapped && i > 0 && _lines[i - 1]!.GetWidth(0) == 2))
                    {
                        line[0] = new BufferCell(BufferCell.Space.CodePoint, 1, line[0].Attributes);
                    }
                }
            }
        }

        // Outside the "has lines" guard on purpose. A buffer built with zero rows -- which the
        // constructor allows -- could never be brought to life by a later resize while this sat
        // inside it: Lines.Length stayed 0 and the next write indexed an empty list.
        while (console is null && _lines.Length < newRows)
        {
            _lines.Push(new BufferLine(newCols, nullCell));
        }

        // Growing the window pulls scrollback lines back into view, which is this clamp forcing
        // YBase down. The CURSOR has to ride along: its position is YBase + Y, so every line YBase
        // gives back must be added to Y, or the cursor slides UP the content by that much. A window
        // dragged taller then has the shell's SIGWINCH redraws stamping prompts down through
        // whatever the cursor slid over, one line per resize event.
        var savedIsCursor = SavedCursorState.Designations is not null
            && (SavedCursorState.X, SavedCursorState.Y, SavedCursorState.PendingWrap) == (_x, _y, PendingWrap);
        var fullRow = -1;
        if (console is null)
        {
            var yBaseBefore = _yBase;
            _yBase = Math.Min(_yBase, Math.Max(0, _lines.Length - newRows));
            _y += yBaseBefore - _yBase;
            _yDisp = Math.Clamp(_yDisp, 0, _yBase);
        }
        else
        {
            // Nothing comes back behind ConPTY. The blank rows below the text go now and are added again
            // at the end: in a full buffer they would push out text that has room.
            DropBlankRowsBelow(_yBase + _y);
            if (_hasScrollback)
                fullRow = EndLastLine();
        }

        CursorAnchor? anchor = null;
        Stack<BufferCell>? blankRows = null;
        if (_lines.Length > 0)
        {
            // No text fits in no columns: the reflow would add rows without end. The lines are cut.
            if (IsReflowEnabled && newCols != _cols && newCols > 0)
            {
                anchor = ReflowCursorLine || console is not null ? CaptureCursorAnchor() : null;
                blankRows = console is not null ? HoldBlankLastRows(fullRow) : null;
                if (newCols > _cols)
                {
                    ReflowLarger(newCols, newRows, skipCursorLine: anchor is null);
                }
                else
                {
                    ReflowSmaller(newCols, newRows, skipCursorLine: anchor is null);
                }
            }

            if (_cols > newCols)
            {
                for (int i = 0; i < _lines.Length; i++)
                {
                    _lines[i]?.Resize(newCols, nullCell);
                    // A line that did not reflow is cut, through a wide character if one is there.
                    _lines[i]?.BlankHalfAtEnd();
                }
            }
            // Not before the lines are cut: past the new width there can be a second one of these cells.
            if (blankRows is not null)
                ReleaseBlankLastRows(blankRows);
        }

        var oldRows = _rows;
        var oldCols = _cols;
        _cols = newCols;
        _rows = newRows;

        if (_scrollBottom == oldRows - 1)
        {
            _scrollBottom = newRows - 1;
        }
        else
        {
            _scrollBottom = Math.Min(_scrollBottom, newRows - 1);
        }
        _scrollTop = Math.Min(_scrollTop, newRows - 1);

        // The same for the columns. A right margin that reached the old edge follows the new one --
        // an application that asked for "everything" should keep getting everything -- and a
        // narrower one is clamped in. If the clamp makes the pair degenerate, the margins go back to
        // the whole screen rather than leaving a region no write could land in.
        if (_scrollRight >= oldCols - 1)
            _scrollRight = newCols - 1;
        else
            _scrollRight = Math.Min(_scrollRight, Math.Max(0, newCols - 1));

        _scrollLeft = Math.Min(_scrollLeft, Math.Max(0, newCols - 1));

        if (_scrollRight <= _scrollLeft)
            ResetLeftRightMargins();

        // Clamp, not Min. Moving to the NEW column count was the point of this change, but dropping
        // the lower bound with it meant a negative cursor -- which SetCursorRaw exists to allow --
        // survived the resize and left the buffer reporting an out-of-bounds position.
        //
        // One past it with a pending wrap, though: the wrap is as due after the resize as before it, and
        // on the last column the next character would replace the one that is there. Wider, the cursor
        // is on the column after its text and no wrap is due.
        _x = Math.Clamp(_x, 0, PendingWrap ? newCols : Math.Max(0, newCols - 1));
        PendingWrap = PendingWrap && newCols > 0 && _x > _scrollRight;
        // The mirror case. A cursor below the new bottom is NOT simply clamped into place -- its
        // overflow is pushed into scrollback, so the cursor stays on the LINE it was on. Clamping
        // alone moved the cursor onto earlier content: shrink a window with a prompt at row 22 down
        // to ten rows and the cursor landed on absolute row 9, where the next write destroyed
        // whatever lived there.
        // Floored, because newRows can be zero: a bare "newRows - 1" is -1 there, which makes the
        // test true for any cursor and inflates the overflow by one, scrolling the buffer during a
        // resize that has no viewport at all.
        var newBottom = Math.Max(0, newRows - 1);

        // Blank rows the shrink cut off below the cursor are dropped, as xterm.js does. The shift
        // below cannot move them: it stops at the cursor, so with the cursor near the top -- a new
        // terminal sized down before its first screenful -- they stayed below the screen for good.
        // Each one took a slot of the ring, so the scrollback kept that many lines fewer than asked,
        // and every scroll trimmed one line more than it showed. A row with content, or a picture,
        // stays.
        if (console is null)
            DropBlankRowsBelow(Math.Max(_yBase + _y, _yBase + newRows - 1));

        // The screen is the last `rows` lines of the buffer, so a shrink has to move the difference
        // into scrollback. Shifting only enough to bring the cursor on screen left lines stranded
        // BELOW the screen, where scrolling cannot reach them -- the viewport tops out at _yBase.
        // So shift as far toward the tail as there is room for, stopping at the cursor: the cursor
        // must not end up above the screen, and keeping it on its line is what this is all for.
        if (console is { } screen)
        {
            if (anchor is { } held)
                RestoreCursorAnchor(held, newCols, newRows);
            else if (IndexOfLine(cursorLine!) is >= 0 and var row)
                _y = row - _yBase;   // a line that does not reflow, whose rows are as they were
            anchor = null;
            PlaceScreen(screen, newRows, newMaxLength, following);
        }
        else if (_y > newBottom)
        {
            var overflow = _y - newBottom;
            var room = Math.Max(0, _lines.Length - newRows - _yBase);
            var wasFollowing = _yDisp == _yBase;

            // At least enough to bring the cursor back on screen. But when the viewport was
            // following the tail, take all the room there is -- bounded by the cursor, which must
            // not end up above the screen. Shifting the bare minimum left lines stranded BELOW the
            // screen, where scrolling cannot reach them, because the viewport tops out at _yBase.
            var shift = Math.Min(room, wasFollowing ? _y : overflow);

            _yBase += shift;
            _y -= shift;
            if (wasFollowing)
                _yDisp = _yBase;
        }

        _y = Math.Clamp(_y, 0, newBottom);
        SavedCursorState.X = Math.Clamp(SavedCursorState.X, 0,
            SavedCursorState.PendingWrap ? newCols : Math.Max(0, newCols - 1));
        SavedCursorState.PendingWrap = SavedCursorState.PendingWrap && newCols > 0 && SavedCursorState.X > _scrollRight;
        SavedCursorState.Y = Math.Max(SavedCursorState.Y, 0);

        if (newMaxLength < _lines.MaxLength)
        {
            var amountToTrim = _lines.Length - newMaxLength;
            if (amountToTrim > 0)
            {
                // Whether the viewport was following the bottom has to be read BEFORE the trim,
                // because afterwards there is nothing left to tell from.
                var wasFollowingBottom = _yDisp == _yBase;

                _lines.TrimStart(amountToTrim);
                Trimmed?.Invoke(amountToTrim);

                // Recomputed against the trimmed buffer rather than shifted by the trim amount.
                // Shifting kept the viewport a fixed distance from rows that are no longer there:
                // a 5-row buffer with 5 of scrollback resized to 3 rows ended up showing rows 3..5
                // of 8, with the live bottom sitting unseen at row 7, and everything written
                // afterwards landing outside the visible area.
                _yBase = Math.Max(0, _lines.Length - _rows);
                _yDisp = wasFollowingBottom
                    ? _yBase
                    : Math.Clamp(_yDisp - amountToTrim, 0, _yBase);
                SavedCursorState.Y = Math.Max(SavedCursorState.Y - amountToTrim, 0);
            }
            _lines.Resize(newMaxLength);
        }

        // Last, after every clamp above: those keep the cursor on its old ROW, and a reflowed
        // cursor line has moved its text to other rows.
        if (anchor is { } a)
            RestoreCursorAnchor(a, newCols, newRows);

        // A full-screen program saves the cursor as it starts and restores it as it ends. That is the
        // cursor this screen still has, so the two stay one through the resizes in between. A row
        // below the screen, which the saved one could be left on, has no line to write to.
        //
        // The console host keeps the row and the column that were saved, wherever the text has gone.
        if (console is not null)
        {
            SavedCursorState.Y = savedRow;
        }
        else if (savedIsCursor)
        {
            SavedCursorState.X = _x;
            SavedCursorState.Y = _y;
            SavedCursorState.PendingWrap = PendingWrap;
        }
        SavedCursorState.Y = Math.Clamp(SavedCursorState.Y, 0, newBottom);
    }

    private void ReflowLarger(int newCols, int newRows, bool skipCursorLine = true)
    {
        var nullCell = BufferCell.Space;
        var toRemove = BufferReflow.ReflowLargerGetLinesToRemove(
            _lines, _cols, newCols, skipCursorLine ? _yBase + _y : -1, nullCell);
        if (toRemove.Length > 0)
        {
            var newLayoutResult = BufferReflow.ReflowLargerCreateNewLayout(_lines, toRemove);
            BufferReflow.ReflowLargerApplyNewLayout(_lines, newLayoutResult.Layout);
            ReflowLargerAdjustViewport(newCols, newRows, newLayoutResult.CountRemoved);
        }
    }

    private void ReflowLargerAdjustViewport(int newCols, int newRows, int countRemoved)
    {
        var nullCell = BufferCell.Space;
        var viewportAdjustments = countRemoved;
        while (viewportAdjustments-- > 0)
        {
            if (_yBase == 0)
            {
                if (_y > 0)
                {
                    _y--;
                }
                if (_lines.Length < newRows)
                {
                    _lines.Push(new BufferLine(newCols, nullCell));
                }
            }
            else
            {
                if (_yDisp == _yBase)
                {
                    _yDisp--;
                }
                _yBase--;
            }
        }
        SavedCursorState.Y = Math.Max(SavedCursorState.Y - countRemoved, 0);
    }

    private void ReflowSmaller(int newCols, int newRows, bool skipCursorLine = true)
    {
        var nullCell = BufferCell.Space;
        var toInsert = new List<(int Start, List<BufferLine> NewLines)>();
        var countToInsert = 0;
        // The row after the lowest line that has grown. The rows above it hold text, or have it coming.
        var firstFree = 0;

        for (var y = _lines.Length - 1; y >= 0; y--)
        {
            // Bounds-checked, because this loop's own body shrinks _lines: the viewport adjustment
            // below calls Pop, so y can be past the end by the next iteration. The reference
            // implementation is JavaScript, where reading past the end yields undefined and lands in
            // the null check underneath; in C# the same read throws.
            var nextLine = y < _lines.Length ? _lines[y] : null;
            if (nextLine == null || (!nextLine.IsWrapped && nextLine.GetTrimmedLength() <= newCols))
            {
                continue;
            }

            var wrappedLines = new List<BufferLine> { nextLine };
            while (nextLine.IsWrapped && y > 0)
            {
                nextLine = _lines[--y]!;
                wrappedLines.Insert(0, nextLine);
            }

            if (BufferReflow.IsUnreflowable(wrappedLines))
            {
                continue;
            }

            var absoluteY = _yBase + _y;
            if (skipCursorLine && absoluteY >= y && absoluteY < y + wrappedLines.Count)
            {
                continue;
            }

            var lastLineLength = wrappedLines[^1].GetTrimmedLength();
            var destLineLengths = BufferReflow.ReflowSmallerGetNewLineLengths(wrappedLines, _cols, newCols);
            if (destLineLengths.Length == 0)
            {
                // A wrapped group holding nothing at all. ReflowSmallerGetNewLineLengths loops while
                // cellsAvailable < cellsNeeded, so a group whose trimmed length is zero produces an
                // EMPTY array, and reading [Length - 1] from it below throws.
                //
                // Only a one-row group can be empty: GetWrappedLineTrimmedLength returns cols for
                // every row of a group except the last, so anything with two rows already counts a
                // full row of cells. A one-row group means a continuation row sitting at index 0
                // with an unwrapped row beneath it, which is what is left once the row it continued
                // has been trimmed out of the scrollback -- and it is blank whenever the wrap was
                // over whitespace. There is nothing to redistribute either way.
                continue;
            }
            var metadata = BufferReflow.CaptureMetadata(wrappedLines, _cols);
            var linesToAdd = destLineLengths.Length - wrappedLines.Count;
            int trimmedLines;
            if (_yBase == 0 && _y != _lines.Length - 1)
            {
                trimmedLines = Math.Max(0, _y - _lines.MaxLength + linesToAdd);
            }
            else
            {
                trimmedLines = Math.Max(0, _lines.Length - _lines.MaxLength + linesToAdd);
            }

            var newLines = new List<BufferLine>();
            for (var i = 0; i < linesToAdd; i++)
            {
                newLines.Add(GetBlankLine(AttributeData.Default, isWrapped: true));
            }

            if (newLines.Count > 0)
            {
                if (toInsert.Count == 0)
                    firstFree = y + wrappedLines.Count;
                toInsert.Add((y + wrappedLines.Count + countToInsert, newLines));
                countToInsert += newLines.Count;
            }

            wrappedLines.AddRange(newLines);

            var destLineIndex = destLineLengths.Length - 1;
            var destCol = destLineLengths[destLineIndex];
            if (destCol == 0)
            {
                destLineIndex--;
                destCol = destLineLengths[destLineIndex];
            }

            var srcLineIndex = wrappedLines.Count - linesToAdd - 1;
            var srcCol = lastLineLength;
            while (srcLineIndex >= 0)
            {
                var cellsToCopy = Math.Min(srcCol, destCol);
                if (wrappedLines[destLineIndex] == null)
                {
                    break;
                }

                wrappedLines[destLineIndex].CopyCellsFrom(
                    wrappedLines[srcLineIndex], srcCol - cellsToCopy, destCol - cellsToCopy, cellsToCopy, true);
                destCol -= cellsToCopy;
                if (destCol == 0)
                {
                    destLineIndex--;
                    if (destLineIndex < 0)
                    {
                        break;
                    }
                    destCol = destLineLengths[destLineIndex];
                }
                srcCol -= cellsToCopy;
                if (srcCol == 0)
                {
                    srcLineIndex--;
                    var wrappedLinesIndex = Math.Max(srcLineIndex, 0);
                    srcCol = BufferReflow.GetWrappedLineTrimmedLength(wrappedLines, wrappedLinesIndex, _cols);
                }
            }

            for (var i = 0; i < wrappedLines.Count && i < destLineLengths.Length; i++)
            {
                if (destLineLengths[i] < newCols)
                {
                    // Every row but the last is short only for a wide character with no room there.
                    var leavesGap = i < destLineLengths.Length - 1;
                    wrappedLines[i].ReplaceCells(destLineLengths[i], newCols,
                        leavesGap ? BufferReflow.WrapGap(nullCell) : nullCell);
                    wrappedLines[i].HadWrapGap |= leavesGap;
                }
            }
            if (metadata is not null)
                BufferReflow.RestoreMetadata(wrappedLines, destLineLengths, metadata);

            var viewportAdjustments = linesToAdd - trimmedLines;
            while (viewportAdjustments-- > 0)
            {
                if (_yBase == 0)
                {
                    // Popping assumes the bottom row is blank, and it need not be: text can be below
                    // the cursor, and the cursor's own line can reach the bottom. Nor is a row
                    // free that only looks blank because its line begins with spaces, and has the
                    // rest of it in the rows still to be inserted. Scroll instead, then.
                    if (_y < newRows - 1 && _lines.Length > firstFree && IsBlankLine(_lines[_lines.Length - 1]))
                    {
                        _y++;
                        _lines.Pop();
                    }
                    else
                    {
                        _yBase++;
                        _yDisp++;
                    }
                }
                else
                {
                    if (_yBase < Math.Min(_lines.MaxLength, _lines.Length + countToInsert) - newRows)
                    {
                        if (_yBase == _yDisp)
                        {
                            _yDisp++;
                        }
                        _yBase++;
                    }
                }
            }

            SavedCursorState.Y = Math.Min(SavedCursorState.Y + linesToAdd, _yBase + newRows - 1);
        }

        if (toInsert.Count > 0)
        {
            var originalLines = new List<BufferLine>(_lines.Length);
            for (var i = 0; i < _lines.Length; i++)
            {
                originalLines.Add(_lines[i]!);
            }

            var originalLinesLength = originalLines.Count;
            RebuildWithInsertions(originalLines, toInsert, countToInsert);

            var amountToTrim = Math.Max(0, originalLinesLength + countToInsert - _lines.MaxLength);
            if (amountToTrim > 0)
            {
                _yBase = Math.Max(_yBase - amountToTrim, 0);
                _yDisp = Math.Max(_yDisp - amountToTrim, 0);
                SavedCursorState.Y = Math.Max(SavedCursorState.Y - amountToTrim, 0);
                Trimmed?.Invoke(amountToTrim);
            }
        }
    }

    private void RebuildWithInsertions(
        IReadOnlyList<BufferLine> originalLines,
        IReadOnlyList<(int Start, List<BufferLine> NewLines)> toInsert,
        int countInserted)
    {
        var originalLinesLength = originalLines.Count;
        _lines.SetLength(Math.Min(_lines.MaxLength, originalLinesLength + countInserted));

        var originalLineIndex = originalLinesLength - 1;
        var nextToInsertIndex = 0;
        var nextToInsert = nextToInsertIndex < toInsert.Count ? toInsert[nextToInsertIndex] : ((int Start, List<BufferLine> NewLines)?)null;
        var countInsertedSoFar = 0;

        for (var i = Math.Min(_lines.MaxLength - 1, originalLinesLength + countInserted - 1); i >= 0; i--)
        {
            if (nextToInsert.HasValue && nextToInsert.Value.Start > originalLineIndex + countInsertedSoFar)
            {
                var insert = nextToInsert.Value;

                // i >= 0 guards the destination. A line that expands by more than the remaining
                // capacity produces more rows than there are slots, and without this the loop ran
                // i down past zero and threw. Rows that do not fit are the OLDEST, which is what
                // capacity trimming discards anyway.
                for (var nextI = insert.NewLines.Count - 1; nextI >= 0 && i >= 0; nextI--)
                {
                    _lines[i--] = insert.NewLines[nextI];
                }
                i++;

                countInsertedSoFar += insert.NewLines.Count;
                nextToInsertIndex++;
                nextToInsert = nextToInsertIndex < toInsert.Count ? toInsert[nextToInsertIndex] : null;
            }
            else
            {
                // Same guard on the source. Once the originals are exhausted there is nothing left
                // to place, and the remaining slots already hold inserted rows.
                if (originalLineIndex < 0)
                {
                    break;
                }

                _lines[i] = originalLines[originalLineIndex--];
            }
        }
    }

    /// <summary>
    /// True while the cursor's position is the residue of PRINTING — which is the only way it
    /// comes to rest one past the last column it wrote, the pending-wrap state.
    /// </summary>
    /// <remarks>
    /// Exists because that one-past column is otherwise two different states with one
    /// representation: X == ScrollRight + 1 is both "just filled the region's last column, wrap
    /// due at the margin" and "deliberately placed at the first column right of the margin" — an
    /// ordinary place for a cursor in the split layouts DECSLRM exists for. xterm keeps a
    /// separate wrap flag so its column is never ambiguous; this is that flag, mapped onto the
    /// existing seam: <see cref="SetCursorRaw"/> is how printing advances the cursor and sets it,
    /// <see cref="SetCursor"/> is how everything else moves the cursor and clears it, matching
    /// xterm's rule that any explicit movement cancels a pending wrap. When X is inside the
    /// margins the flag is meaningless and harmlessly stale; only the boundary column reads it.
    /// </remarks>
    public bool PendingWrap { get; private set; }

    /// <summary>
    /// Restores the pending-wrap flag, for DECRC. Nothing else may set it: it is otherwise a
    /// consequence of printing, and a caller inventing one would put the cursor in a state no
    /// write produced.
    /// </summary>
    internal void SetPendingWrap(bool pending) => PendingWrap = pending;

    /// <summary>
    /// Moves the cursor to the line’s start as CR defines it: the LEFT MARGIN when the cursor is
    /// at or right of it, column 0 when the cursor is left of it. xterm’s rule (CarriageReturn in
    /// charproc.c), independent of origin mode — a cursor inside the region cannot escape it
    /// leftward, and one already left of the margin was never in the region to begin with. Every
    /// operation that “returns the carriage” — CR itself, NEL, CNL/CPL, and a line feed under
    /// ConvertEol — routes through this so none of them can disagree about where a line starts.
    /// Clears the pending wrap, as any deliberate movement does.
    /// </summary>
    public void CarriageReturn() => SetCursor(_x < _scrollLeft ? 0 : _scrollLeft, _y);

    /// <summary>
    /// Sets the cursor position — the deliberate, clamped move every cursor-addressing sequence
    /// uses, which is why it cancels a pending wrap.
    /// </summary>
    public void SetCursor(int x, int y)
    {
        _x = Math.Clamp(x, 0, _cols - 1);
        _y = Math.Clamp(y, 0, _rows - 1);
        PendingWrap = false;
    }

    /// <summary>
    /// Moves the cursor without clamping — the print-path move, which is what may leave X one
    /// past the last written column and therefore sets <see cref="PendingWrap"/>.
    /// </summary>
    public void SetCursorRaw(int x, int y)
    {
        _x = x;
        _y = y;
        // TRUE only at the phantom column. Setting it on every raw advance relied on "only the
        // boundary column reads it" -- and the moment CUB and SettleForEditing started reading
        // it away from the boundary, every backward move or edit right after a print acted one
        // column left of the cursor. The flag now states a fact instead of trusting its readers.
        PendingWrap = x > _scrollRight;
    }

    public string PrintViewport()
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < _rows; i++)
        {
            var line = GetLine(_yDisp + i);
            if (line != null)
            {
                foreach (var cell in line)
                {
                    sb.Append(cell.Content);
                }
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
