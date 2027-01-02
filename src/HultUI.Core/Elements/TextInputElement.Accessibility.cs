using HultUI.Core.Accessibility;
using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

public partial class TextInputElement
{
    // ── For a screen reader: the value as text, with its caret (docs/design/TALKBACK.md §10) ──
    //
    // The field offers its value as text a reader moves through by character and word (UIA's text
    // pattern, AT-SPI's Text, TalkBack's granularities), with the caret and the selection in it, as a
    // native edit control and a browser's <input> do. Before, its node had a value only, and no reader
    // knew where its caret was: TalkBack could not read it by character.
    //
    // As the text area's (TextAreaElement.Accessibility.cs), a tree takes a version — the string, the
    // caret and the anchor — which the differ compares, and the text is made from it when a reader
    // asks. Unlike the text area's, an edit is told as a value change as well as a text change: a
    // one-line value is short, and a browser tells an <input>'s value (AccessibleTextVersion.TellsValue).
    // A masked field offers its bullets as its text, as a browser's password field does: what the
    // screen shows, never the value. Its version holds the length, the caret and the anchor, not the
    // string. The mask going on or off is a version of another kind, so it tells no text change, which
    // would have told the secret as deleted or inserted.
    // With atomic runs the text is what is shown (an escape, never the lone surrogate it stands
    // for), and the caret and the anchor are offsets in it (TextInputElement.AtomicRuns.cs).
    //
    // A move of the caret or the selection is told where it is made (CaretMoved), as the text area's
    // is: the keys, the pointer and its drag, the touch handles, a word selected by touch, a reader's
    // selection, CursorPosition and SelectAll. An edit tells its value, which takes the caret with it.
    // (Telling it from Render came a frame late, after the frame's accessibility pass, and not at all
    // for CursorPosition, which paints nothing.)
    //
    // Where the characters are (plan 17, round 21, the user's word on question 86): a magnifier or a
    // caret tracker reads the caret's box, a selection's or a character's (UIA's range rectangles, the
    // caret range of TextPattern2; AT-SPI's character and range extents). The text answers from the x
    // of each character boundary of the value as shown, laid out once, and where the line is in the
    // window, scrolled as the field scrolls it. The x array is made on the UI thread, and only once a
    // reader has asked where something is: the first ask answers no boxes and has it made, and while
    // a reader keeps asking, each next version's is made as the version is taken. A field no reader
    // asks pays nothing; one a reader asks pays an array of 4(n+1) bytes a version.

    private InputTextSource? _textSource;

    /// <summary>The version the tree took last: written on the UI thread, read by the bridges'.</summary>
    private volatile FieldTextVersion? _textVersion;

    internal override IAccessibleTextSource? AccessibleTextSource => _textSource ??= new InputTextSource(this);

    /// <summary>How many times the field laid its value out for a reader asking where its characters
    /// are: for tests, which pin that a field no reader asks never does.</summary>
    internal int CaretXArraysMade => _textSource?.Made ?? 0;

    /// <summary>The version of the text as it is now: the last one when nothing in it changed. On
    /// the UI thread, as a tree is built.</summary>
    private FieldTextVersion TakeTextVersion()
    {
        var source = _textSource ??= new InputTextSource(this);
        source.NoteUiThread();
        var version = _textVersion;
        var misspelled = _spelling is null ? null : ChecksSpelling ? _spelling.Tell(_text, _cursorPos, _focused) : [];
        if (version is not null && version.Holds(this) && ReferenceEquals(version.Misspelled, misspelled)) return version;
        _textVersion = version = Masked
            ? new MaskedTextVersion(source, _text.Length, _cursorPos, _selectionStart, ReadOnly) { Misspelled = misspelled }
            : new InputTextVersion(source, Map?.Shown ?? _text, ToShown(_cursorPos), ToShown(_selectionStart), ReadOnly) { Misspelled = misspelled };
        // A reader asked where something was since the last version: this one's places are made now.
        source.MakeIfAsked();
        return version;
    }

    /// <summary>Tells the window the caret or the selection moved, while a reader listens: the
    /// applied tree takes the new version of the text and the bridge tells the move. A move there and
    /// back in one frame tells nothing: the version is the same.</summary>
    private void CaretMoved()
    {
        if (AccessibilityClients.Active && _textVersion is { } version
            && (version.Cursor != ToShown(_cursorPos) || version.Anchor != ToShown(_selectionStart)))
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.TextSelection);
    }

    /// <summary>From Render, once the scroll is settled: where the line is in the window, kept only
    /// once a reader has asked where a character is.</summary>
    /// <param name="lineLeft">Its left end, in the layout.</param>
    /// <param name="lineTop">Its top, from the content box's.</param>
    /// <param name="lineHeight">Its height.</param>
    private void NoteReaderLine(float lineLeft, float lineTop, float lineHeight)
    {
        if (_textSource is not { Wanted: true } source || !AccessibilityClients.Active) return;
        var window = WindowContentBox;
        source.NoteLine(window.X + (lineLeft - Layout.AbsoluteContentBox.X), window.Y + lineTop, lineHeight);
    }

    /// <summary>The scroll that keeps the caret in view: what Render applies, and what a reader's
    /// boxes are placed with before Render has applied it. Clamped so a value that shrank snaps back.</summary>
    private static float ScrollToShow(float scroll, float caretX, float textWidth, float boxWidth, float caretWidth,
        float padding)
    {
        float maxScroll = Math.Max(0, textWidth + padding - boxWidth);
        if (caretX - scroll > boxWidth - caretWidth)
            scroll = caretX - boxWidth + caretWidth + padding;
        if (caretX - scroll < 0)
            scroll = caretX;
        return Math.Clamp(scroll, 0, maxScroll);
    }

    /// <summary>
    /// The field's text for the bridges, and where its characters are. One per field, made with the
    /// first tree a reader's bridge builds; every text made of the field's versions answers its boxes
    /// through it. The boundaries' x are of the value as shown (the bullets of a masked one), laid out
    /// on the UI thread when a reader has asked; the line's place is the field's in the window less its
    /// scroll. Both are replaced, never changed, so a bridge's thread reads each whole.
    /// </summary>
    private sealed class InputTextSource(TextInputElement owner) : AccessibleTextGeometry, IVersionedAccessibleTextSource
    {
        private volatile Boundaries? _boundaries;
        private volatile Line? _line;

        /// <summary>A reader asked where something is since the field last took a new version.</summary>
        private volatile bool _asked;

        /// <summary>A reader has asked where something is: Render keeps the line's place.</summary>
        private volatile bool _wanted;

        private int _posted;
        private volatile SynchronizationContext? _uiContext;
        private int _uiThread = -1;

        public bool Wanted => _wanted;

        /// <summary>The x arrays made (UI thread).</summary>
        public int Made { get; private set; }

        public AccessibleTextVersion CurrentVersion => owner.TakeTextVersion();

        /// <summary>The text as the tree took it last, on any thread.</summary>
        public AccessibleText? AccessibleText => owner._textVersion?.Text;

        /// <summary>The x of each boundary of one string as the field shows it.</summary>
        private sealed class Boundaries(string shown, float[] xs)
        {
            public readonly string Shown = shown;
            public readonly float[] Xs = xs;
        }

        /// <summary>Where the line is in the window: the x of the value's start (its scroll applied),
        /// the line's top and height.</summary>
        private sealed record Line(float X, float Top, float Height);

        public void NoteUiThread()
        {
            _uiContext = SynchronizationContext.Current;
            _uiThread = Environment.CurrentManagedThreadId;
        }

        public void MakeIfAsked()
        {
            if (!_asked) return;
            _asked = false;
            Make();
        }

        /// <summary>A new place only when it moved: a steady repaint allocates nothing.</summary>
        public void NoteLine(float x, float top, float height)
        {
            if (_line is not { } line || line.X != x || line.Top != top || line.Height != height)
                _line = new Line(x, top, height);
        }

        /// <summary>On the UI thread: the boundaries of the value as shown now, laid out once, and the
        /// line's place with the scroll Render will give it for the caret as it is now, which a reader
        /// told of a keystroke may read before the frame is drawn.</summary>
        private void Make()
        {
            if (owner._renderCtx is not { } ctx) return;
            var style = owner.ResolvedInherited;
            string shown = owner.ShownText;
            var boundaries = _boundaries;
            if (boundaries is null || boundaries.Shown != shown)
            {
                var xs = new float[shown.Length + 1];
                if (shown.Length > 0) ctx.TextCaretXs(shown, style, xs);
                _boundaries = boundaries = new Boundaries(shown, xs);
                Made++;
            }
            var box = owner.TextBox;
            var reach = owner.ReachOf(ctx, shown, style);
            float caret = boundaries.Xs[Math.Clamp(owner.ToShown(owner._cursorPos), 0, shown.Length)];
            float scroll = owner._composition.IsActive
                ? owner._scrollOffset
                : ScrollToShow(owner._scrollOffset, owner.AlongLine(reach, caret), reach.Width, box.Width, owner.CursorWidth, style.FontSize);
            float height = ctx.MeasureText("X", style).Height;
            var window = owner.WindowContentBox;
            NoteLine(window.X + (owner.LineLeft(box, reach, scroll) - owner.Layout.AbsoluteContentBox.X), window.Y + (box.Height - height) / 2, height);
        }

        /// <summary>The boundaries of <paramref name="text"/> and where its line is; false while they
        /// are not made, and then they are asked for: made now on the UI thread, posted to it from a
        /// bridge's.</summary>
        private bool TryPlaces(AccessibleText text, out float[] xs, out Line line)
        {
            _asked = true;
            _wanted = true;
            if (Find(text, out xs, out line)) return true;
            if (Environment.CurrentManagedThreadId == _uiThread)
            {
                Make();
                return Find(text, out xs, out line);
            }
            if (_uiContext is { } context && Interlocked.Exchange(ref _posted, 1) == 0)
                context.Post(static state =>
                {
                    var source = (InputTextSource)state!;
                    Volatile.Write(ref source._posted, 0);
                    source.Make();
                }, this);
            return false;
        }

        private bool Find(AccessibleText text, out float[] xs, out Line line)
        {
            var (boundaries, at) = (_boundaries, _line);
            xs = boundaries?.Xs ?? [];
            line = at!;
            return boundaries is not null && at is not null && boundaries.Shown == text.Text;
        }

        private static float X(float[] xs, int offset) => xs[Math.Clamp(offset, 0, xs.Length - 1)];

        public override Rect CharacterBounds(AccessibleText text, int offset)
        {
            if (!TryPlaces(text, out var xs, out var line)) return default;
            offset = Math.Clamp(offset, 0, text.Length);
            // At the end, a box of no width where a caret there stands.
            int next = offset >= text.Length ? offset : text.NextCharacter(offset);
            float x0 = X(xs, offset), x1 = X(xs, next);
            return new Rect(line.X + Math.Min(x0, x1), line.Top, Math.Abs(x1 - x0), line.Height);
        }

        /// <summary>One box: the value is one line however it is cut. An empty range is the caret's
        /// place, where the field draws it (the far side of a right-to-left character, not its left
        /// edge); a range runs from the leftmost to the rightmost of its boundaries.</summary>
        public override IReadOnlyList<Rect> RangeBounds(AccessibleText text, int start, int end)
        {
            if (!TryPlaces(text, out var xs, out var line)) return [];
            if (end <= start) return [new Rect(line.X + X(xs, start), line.Top, 0, line.Height)];
            float left = float.MaxValue, right = float.MinValue;
            for (int k = start; k <= end; k++)
            {
                float x = X(xs, k);
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
            return [new Rect(line.X + left, line.Top, right - left, line.Height)];
        }

        /// <summary>The character whose box holds the point's x, or the nearest boundary beside the
        /// value: every point of the field is on its one line.</summary>
        public override int OffsetAt(AccessibleText text, Point point)
        {
            if (!TryPlaces(text, out var xs, out var line)) return -1;
            float x = point.X - line.X;
            for (int at = 0; at < text.Length; at = text.NextCharacter(at))
            {
                float a = X(xs, at), b = X(xs, text.NextCharacter(at));
                if (x >= Math.Min(a, b) && x < Math.Max(a, b)) return at;
            }
            int nearest = 0;
            float best = float.MaxValue;
            for (int k = 0; k <= text.Length; k++)
            {
                float d = Math.Abs(X(xs, k) - x);
                if (d < best) { best = d; nearest = k; }
            }
            return nearest;
        }
    }

    /// <summary>The field's value as one tree was built with it: the caret, the anchor, and the text
    /// a reader is given, made when one asks.</summary>
    private abstract class FieldTextVersion(InputTextSource source, int cursor, int anchor, bool readOnly) : AccessibleTextVersion
    {
        protected readonly bool ReadOnly = readOnly;
        public readonly int Cursor = cursor;
        public readonly int Anchor = anchor;
        private AccessibleText? _text;

        protected abstract int Length { get; }

        /// <summary>Whether <paramref name="field"/> is as this version has it. UI thread.</summary>
        public abstract bool Holds(TextInputElement field);

        public override int Caret => Math.Clamp(Cursor, 0, Length);

        public override int SelectionStart => Cursor != Anchor ? Math.Clamp(Math.Min(Cursor, Anchor), 0, Length) : 0;

        public override int SelectionEnd => Cursor != Anchor ? Math.Clamp(Math.Max(Cursor, Anchor), 0, Length) : 0;

        /// <summary>A one-line value, told as its value too (UIA's ValueValue), as a browser tells an
        /// &lt;input&gt;'s.</summary>
        public override bool TellsValue => true;

        // Made once, on whichever thread asks first; both make the same.
        public override AccessibleText Text =>
            Volatile.Read(ref _text) ?? Interlocked.CompareExchange(ref _text, Make(), null) ?? _text!;

        // A reader may move the caret, and set the value unless it is read-only. Its boxes come from the source.
        private AccessibleText Make() => new(Characters, Cursor, Anchor, Cursor, source, isReadOnly: ReadOnly) { Misspelled = Misspelled };
    }

    /// <summary>An unmasked field's version: the string as shown, and the caret and the anchor in it.</summary>
    private sealed class InputTextVersion(InputTextSource source, string text, int cursor, int anchor, bool readOnly)
        : FieldTextVersion(source, cursor, anchor, readOnly)
    {
        public readonly string String = text;

        protected override int Length => String.Length;

        public override bool Holds(TextInputElement field) =>
            !field.Masked && ReferenceEquals(String, field.Map?.Shown ?? field._text) && Cursor == field.ToShown(field._cursorPos)
            && Anchor == field.ToShown(field._selectionStart) && ReadOnly == field.ReadOnly;

        // Every edit makes a new string; the same string is the same text.
        public override bool SameText(AccessibleTextVersion other) =>
            other is InputTextVersion o && (ReferenceEquals(String, o.String) || string.Equals(String, o.String, StringComparison.Ordinal));

        public override string? Value => String;

        public override string Characters => String;
    }

    /// <summary>A masked field's version: its length, never its string. Its text is the bullets the
    /// field draws, so an edit that leaves them as they were (a character typed over another) tells
    /// nothing, as the screen shows nothing.</summary>
    private sealed class MaskedTextVersion(InputTextSource source, int length, int cursor, int anchor, bool readOnly)
        : FieldTextVersion(source, cursor, anchor, readOnly)
    {
        private readonly int _length = length;
        private string? _bullets;

        protected override int Length => _length;

        public override bool Holds(TextInputElement field) =>
            field.Masked && field._text.Length == _length && Cursor == field._cursorPos && Anchor == field._selectionStart
            && ReadOnly == field.ReadOnly;

        public override bool SameText(AccessibleTextVersion other) => other is MaskedTextVersion o && o._length == _length;

        public override string? Value => Characters;

        protected override int[] FindSurrogatePairs() => [];   // bullets, not made to look

        // Made once (two threads may each make it; both make the same).
        public override string Characters => _bullets ??= new string(MaskGlyph, _length);
    }
}
