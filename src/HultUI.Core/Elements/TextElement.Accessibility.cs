using HultUI.Core.Accessibility;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

public partial class TextElement
{
    // ── For a screen reader: a selectable label's text, and what is selected in it ──
    //
    // A selectable label offers its text to be read by character, word and line, with its caret and its
    // selection (UIA's text pattern, AT-SPI's Text), as WinUI's TextBlock and GTK's label do when their
    // text can be selected. A plain label is its name and nothing more, as it was: a reader reads that.
    //
    // As a text field's (TextInputElement.Accessibility.cs), a tree takes a version — the string, the
    // caret and the selection — which the differ compares, and the text is made from it when a reader
    // asks. A label in a TextSelectionGroup tells its own share of the group's selection, and the caret
    // only where the loose end is in it.
    //
    // The lines are the paragraph the label draws and hit-tests with, handed over by Render, so what is a
    // line to a reader is a line on screen. A bridge's thread reads the lines' own numbers. Where each
    // character is on a line is asked of the shaper, on the UI thread, and only for a line a reader has asked
    // about: that first ask is answered with the characters spread evenly over the line, whose ends are
    // right already, and has the line measured.

    // Made with the first tree that has the label's node, while it is selectable.
    private LabelTextSource? _textSource;

    internal override IAccessibleTextSource? AccessibleTextSource =>
        _selectable ? _textSource ??= new LabelTextSource(this) : null;

    /// <summary>How many of the label's lines were measured for a reader: for tests, which pin that a label
    /// no reader asks about measures none.</summary>
    internal int ReaderLinesMeasured => _textSource?.Measured ?? 0;

    /// <summary>The label's selection, or its caret, moved: painted, and told while a reader listens.</summary>
    internal void SelectionMoved()
    {
        MarkPaintDirty();
        TellSelection();
    }

    /// <summary>Tells the window that the selection is another than the applied tree has. A move there and
    /// back in one frame tells nothing: the version is the same.</summary>
    private void TellSelection()
    {
        if (AccessibilityClients.Active && _selectable && _textSource?.Version is { } version && !version.HasSelectionOf(this))
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.TextSelection);
    }

    /// <summary>From Render, while a reader listens: the lines the label draws, and where. And its selection,
    /// should it have changed with nobody telling the label: a group's, which the app can set or clear.</summary>
    private void NoteDrawnForReader(TextParagraph paragraph)
    {
        _textSource!.NoteDrawn(paragraph);
        TellSelection();
    }

    /// <summary>A reader's selection, from <paramref name="anchor"/> to <paramref name="caret"/> (offsets in
    /// the text, clamped, and kept off the middle of a surrogate pair), as the mouse's would leave it: in a
    /// group, the group's. The window repaints the group's other labels.</summary>
    internal void SetSelectionFromAssistiveTool(int anchor, int caret)
    {
        SelectLocalRange(SnapToBoundary(Math.Clamp(anchor, 0, _content.Length)), SnapToBoundary(Math.Clamp(caret, 0, _content.Length)));
        SelectionMoved();
    }

    /// <summary>The caret (-1 where a group's loose end is in another label) and the selection (both 0 for
    /// none), as offsets in the text.</summary>
    private (int Caret, int Start, int End) SelectionForReader()
    {
        int length = _content.Length;
        int start = Math.Clamp(SelectionStart, 0, length), end = Math.Clamp(SelectionEnd, 0, length);
        int caret = !InGroup || SelectionGroup!.FocusIndex < 0 ? _caret
            : SelectionGroup.FocusIndex == SelectionIndex ? SelectionGroup.FocusOffset : -1;
        return (Math.Min(caret, length), end > start ? start : 0, end > start ? end : 0);
    }

    /// <summary>
    /// The label's text for the bridges, and where its characters are. One for each selectable label a tree
    /// was built with; every text made of the label's versions answers its boxes through it. The lines and
    /// the corner are replaced, never changed, so a bridge's thread reads each whole.
    /// </summary>
    private sealed class LabelTextSource(TextElement owner) : AccessibleTextGeometry, IVersionedAccessibleTextSource
    {
        private volatile LabelTextVersion? _version;
        private volatile Lines? _lines;
        private volatile Corner? _corner;
        private volatile Made? _made;

        /// <summary>A reader has asked where something is: Render keeps the label's place.</summary>
        private volatile bool _wanted;

        private volatile SynchronizationContext? _uiContext;
        private int _uiThread = -1;
        private int _layoutPosted;

        /// <summary>The version the last tree took: written on the UI thread, read by the bridges'.</summary>
        public LabelTextVersion? Version => _version;

        /// <summary>The lines measured (UI thread).</summary>
        public int Measured { get; private set; }

        /// <summary>The lines a paragraph was laid out in, and the x of each character boundary of those a
        /// reader has asked about.</summary>
        private sealed class Lines(TextParagraph paragraph)
        {
            public readonly TextParagraph Paragraph = paragraph;
            public readonly IReadOnlyList<TextLineBox> Boxes = paragraph.Lines;
            public readonly float[]?[] Xs = new float[paragraph.Lines.Count][];

            /// <summary>The lines whose measuring is on its way to the UI thread: asked for once.</summary>
            public readonly bool[] Asked = new bool[paragraph.Lines.Count];

            public int[] Starts
            {
                get
                {
                    var starts = new int[Boxes.Count];
                    for (int i = 0; i < starts.Length; i++) starts[i] = Boxes[i].Start;
                    return starts;
                }
            }

            /// <summary>Past the last character drawn: a label of so many lines may hold more text.</summary>
            public int End => Boxes[^1].Start + Boxes[^1].Length;

            /// <summary>The x of a boundary from the paragraph's left edge. Spread evenly over a line not
            /// measured yet.</summary>
            public float X(int line, int offset)
            {
                var box = Boxes[line];
                int k = Math.Clamp(offset - box.Start, 0, box.Length);
                if (Volatile.Read(ref Xs[line]) is { } xs) return xs[k];
                return Paragraph.LineLeft(line) + (box.Length == 0 ? 0 : box.Width * k / box.Length);
            }
        }

        /// <summary>Where the paragraph's corner is in the window.</summary>
        private sealed record Corner(float X, float Y);

        /// <summary>A text, and the lines it was made with (null for none).</summary>
        private sealed record Made(Lines? Lines, AccessibleText Text);

        // ── The versions ──

        /// <summary>The version of the text as it is now: the last one when nothing in it changed. On the
        /// UI thread, as a tree is built or walked, which is also when the label may have moved.</summary>
        public AccessibleTextVersion CurrentVersion
        {
            get
            {
                _uiContext = SynchronizationContext.Current;
                _uiThread = Environment.CurrentManagedThreadId;
                NoteCorner();
                var version = _version;
                if (version is not null && ReferenceEquals(version.String, owner._content) && version.HasSelectionOf(owner)) return version;
                var (caret, start, end) = owner.SelectionForReader();
                return _version = new LabelTextVersion(this, owner._content, caret, start, end)
                {
                    SurrogatePairsFrom = ReferenceEquals(version?.String, owner._content) ? version : null,
                };
            }
        }

        /// <summary>The text as the tree took it last, on any thread.</summary>
        public AccessibleText? AccessibleText
        {
            get
            {
                if (_version is not { } version) return null;
                if (LinesOf(version.String) is null) AskForLines();
                return version.Text;
            }
        }

        /// <summary>The text of a version, made when one asks, and again when the label's lines are others:
        /// any thread, and two that ask at once make the same. One that differs from the last in its caret or its
        /// selection alone shares that one's lines.</summary>
        public AccessibleText TextOf(LabelTextVersion version)
        {
            var lines = LinesOf(version.String);
            var made = _made;
            AccessibleText text;
            if (made is not null && ReferenceEquals(made.Lines, lines) && ReferenceEquals(made.Text.Text, version.String))
            {
                text = made.Text;
                if (text.Caret == version.Caret && text.SelectionStart == version.SelectionStart && text.SelectionEnd == version.SelectionEnd)
                    return text;
                text = new AccessibleText(text, version.Caret, version.SelectionStart, version.SelectionEnd);
            }
            else
                text = new AccessibleText(version.String, version.Caret, version.SelectionStart, version.SelectionEnd, this,
                    visibleEnd: lines?.End ?? -1, lineStarts: lines?.Starts);
            _made = new Made(lines, text);
            return text;
        }

        // ── The lines ──

        /// <summary>From Render: the paragraph the label draws, and where, once a reader has asked.</summary>
        public void NoteDrawn(TextParagraph paragraph)
        {
            NoteLines(paragraph);
            if (_wanted) NoteCorner();
        }

        private void NoteLines(TextParagraph paragraph)
        {
            if (!ReferenceEquals(_lines?.Paragraph, paragraph)) _lines = new Lines(paragraph);
        }

        /// <summary>A new corner only when it moved: a steady repaint allocates nothing.</summary>
        private void NoteCorner()
        {
            var box = owner.WindowContentBox;
            if (_corner is not { } corner || corner.X != box.X || corner.Y != box.Y) _corner = new Corner(box.X, box.Y);
        }

        /// <summary>The lines <paramref name="text"/> was laid out in; null while it was not.</summary>
        private Lines? LinesOf(string text) => _lines is { } lines && lines.Paragraph.Text == text ? lines : null;

        /// <summary>Has a label never drawn (it is scrolled out of view), or not since its text changed, laid
        /// out: now on the UI thread, posted to it from a bridge's.</summary>
        private void AskForLines()
        {
            if (Environment.CurrentManagedThreadId == _uiThread) LayOut();
            else if (_uiContext is { } context && Interlocked.Exchange(ref _layoutPosted, 1) == 0)
                context.Post(static state =>
                {
                    var source = (LabelTextSource)state!;
                    Volatile.Write(ref source._layoutPosted, 0);
                    source.LayOut();
                }, this);
        }

        private void LayOut()
        {
            if (owner.ParagraphNow() is { } paragraph) NoteLines(paragraph);
        }

        // ── Where the characters are ──

        /// <summary>The lines of <paramref name="text"/> and the label's corner; false while the text is not
        /// laid out, and then it is asked for.</summary>
        private bool TryPlaces(AccessibleText text, out Lines lines, out Corner corner)
        {
            _wanted = true;
            var found = LinesOf(text.Text);
            if (found is null)
            {
                AskForLines();
                found = LinesOf(text.Text);
            }
            (lines, corner) = (found!, _corner!);
            return found is not null && corner is not null;
        }

        /// <summary>Has the lines from <paramref name="first"/> to <paramref name="last"/> measured: now on the
        /// UI thread, posted to it from a bridge's, whose answer is the even spread this once.</summary>
        private void Measure(Lines lines, int first, int last)
        {
            bool needed = false;
            for (int i = first; i <= last && !needed; i++) needed = Volatile.Read(ref lines.Xs[i]) is null && !lines.Asked[i];
            if (!needed) return;
            if (Environment.CurrentManagedThreadId == _uiThread) MeasureNow(lines, first, last);
            else if (_uiContext is { } context)
            {
                Array.Fill(lines.Asked, true, first, last - first + 1);
                context.Post(_ => MeasureNow(lines, first, last), null);
            }
        }

        private void MeasureNow(Lines lines, int first, int last)
        {
            for (int line = first; line <= last; line++)
            {
                if (lines.Xs[line] is not null) continue;
                var box = lines.Boxes[line];
                var xs = new float[box.Length + 1];
                for (int k = 0; k < xs.Length; k++) xs[k] = lines.Paragraph.CaretX(line, box.Start + k);
                Volatile.Write(ref lines.Xs[line], xs);
                Measured++;
            }
        }

        public override Rect CharacterBounds(AccessibleText text, int offset)
        {
            if (!TryPlaces(text, out var lines, out var corner)) return default;
            offset = Math.Clamp(offset, 0, text.Length);
            int line = lines.Paragraph.LineOf(offset);
            Measure(lines, line, line);
            var box = lines.Boxes[line];
            // At the line's end a box of no width, where a caret there stands.
            float x0 = lines.X(line, offset);
            float x1 = offset >= box.Start + box.Length ? x0 : lines.X(line, text.NextCharacter(offset));
            return new Rect(corner.X + Math.Min(x0, x1), corner.Y + box.OffsetY, Math.Abs(x1 - x0), box.Height);
        }

        /// <summary>A box a line, from the leftmost to the rightmost of the range's boundaries on it: a line
        /// may read both ways.</summary>
        public override IReadOnlyList<Rect> RangeBounds(AccessibleText text, int start, int end)
        {
            if (!TryPlaces(text, out var lines, out var corner)) return [];
            int first = lines.Paragraph.LineOf(start), last = lines.Paragraph.LineOf(end);
            // A range ending at the start of a line does not reach into it.
            if (last > first && end == lines.Boxes[last].Start) last--;
            Measure(lines, first, last);
            var boxes = new Rect[last - first + 1];
            for (int line = first; line <= last; line++)
            {
                var box = lines.Boxes[line];
                int from = Math.Clamp(start, box.Start, box.Start + box.Length), to = Math.Clamp(end, from, box.Start + box.Length);
                float left = float.MaxValue, right = float.MinValue;
                for (int k = from; k <= to; k++)
                {
                    float x = lines.X(line, k);
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
                boxes[line - first] = new Rect(corner.X + left, corner.Y + box.OffsetY, right - left, box.Height);
            }
            return boxes;
        }

        /// <summary>The character whose box holds the point, or the nearest boundary of its line beside the
        /// text; -1 above the first line and below the last.</summary>
        public override int OffsetAt(AccessibleText text, Point point)
        {
            if (!TryPlaces(text, out var lines, out var corner)) return -1;
            float x = point.X - corner.X, y = point.Y - corner.Y;
            if (y < 0 || y >= lines.Paragraph.Size.Height) return -1;
            int line = lines.Paragraph.LineAt(y);
            Measure(lines, line, line);
            var box = lines.Boxes[line];
            int end = box.Start + box.Length, nearest = box.Start;
            float distance = float.MaxValue;
            for (int at = box.Start; ; at = text.NextCharacter(at))
            {
                float a = lines.X(line, at);
                if (Math.Abs(a - x) < distance) (nearest, distance) = (at, Math.Abs(a - x));
                if (at >= end) return nearest;
                float b = lines.X(line, text.NextCharacter(at));
                if (x >= Math.Min(a, b) && x < Math.Max(a, b)) return at;
            }
        }
    }

    /// <summary>The label's text as one tree was built with it.</summary>
    private sealed class LabelTextVersion(LabelTextSource source, string text, int caret, int start, int end) : AccessibleTextVersion
    {
        public readonly string String = text;

        public override int Caret => caret;
        public override int SelectionStart => start;
        public override int SelectionEnd => end;

        /// <summary>Whether <paramref name="label"/> has the caret and the selection as this version does. UI
        /// thread.</summary>
        public bool HasSelectionOf(TextElement label) => label.SelectionForReader() == (caret, start, end);

        public override bool SameText(AccessibleTextVersion other) =>
            other is LabelTextVersion o && string.Equals(String, o.String, StringComparison.Ordinal);

        /// <summary>A label's text is its name, not a value it is set to.</summary>
        public override string? Value => null;

        public override string Characters => String;

        public override bool IsLabel => true;

        public override AccessibleText Text => source.TextOf(this);
    }
}
