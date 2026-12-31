using System.Collections.Immutable;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.RichText;

namespace HultUI.Core.Spelling;

/// <summary>A window, for the fields in it: its application's spell-checking.</summary>
internal interface ISpellingHost
{
    SpellingService Spelling { get; }
}

/// <summary>
/// A field's spell-checking, made when the app turns it on: the marks of the lines it shows, and what its menu
/// offers for the word at the caret. Marks are worked out from the text and never moved along with it: an
/// insertion, an undo or a new value needs nothing done to them (docs/design/SPELL-CHECK.md §3.5).
/// </summary>
internal sealed class FieldSpelling : ISpellingFollower
{
    private readonly Element _owner;

    public FieldSpelling(Element field)
    {
        _owner = field;
        _pass = _drawn;
    }

    // A line longer than this is no prose, and checking it would be felt at every key.
    private const int LongestLine = 20_000;

    private sealed class Line
    {
        // Of the field's text it was last seen in: the field's own string, not a copy.
        public string Text = "";
        public int Start, Length;
        /// <summary>A rich text block's formats, which say what in it is code.</summary>
        public ImmutableArray<RichSpan> Spans = [];
        public readonly List<(int Start, int Length)> Marks = [];
        /// <summary>All its words were known, and none was being typed: good for as long as the line reads so.</summary>
        public bool Settled;
    }

    private SpellingService? _service;
    private IReadOnlySet<string>? _right;
    private int _rightCount;
    private string? _language;
    // Where the last edit by hand was, until the caret leaves the word there: the character typed, or the
    // place of the one deleted. -1 for nowhere.
    private int _typedAt = -1;
    private int _typedIn;
    /// <summary>The lines looked at the last time and this time, in their order.</summary>
    private sealed class Pass
    {
        public List<Line> Before = [], Now = [];
    }

    // What is drawn, and what a screen reader is told, which is more than what shows.
    private readonly Pass _drawn = new(), _told = new();
    private Pass _pass;
    private readonly Stack<Line> _spare = new();   // to use again
    private readonly List<(int Start, int Length)> _telling = [];
    private (int Start, int Length)[] _tells = [];
    private Point[] _wave = [];
    private char[] _prose = [];

    /// <summary>A field's <c>SpellCheck</c> is set.</summary>
    public static void Turn(ref FieldSpelling? spelling, Element field, bool on)
    {
        if (on == spelling is not null) return;
        spelling?.Leave();
        spelling = on ? new FieldSpelling(field) : null;
        // For its colour, where the field has been themed already.
        if (on) field.MarkStyleDirty();
        Changed(field);
    }

    // Drawn again, and told a screen reader.
    private static void Changed(Element field)
    {
        field.MarkPaintDirty();
        if (AccessibilityClients.Active) field.NotifyAccessibilityPropertyChanged(AccessibilityProperties.TextAttributes);
    }

    /// <summary>Words that are right in this field whatever a dictionary says. The app's own set, which may
    /// grow while the field shows.</summary>
    public IReadOnlySet<string>? Right
    {
        get => _right;
        set
        {
            if (ReferenceEquals(_right, value)) return;
            _right = value;
            Forget();
            Changed(_owner);
        }
    }

    /// <summary>The colour of the marks: the theme's error colour.</summary>
    public Color Color { get; set; }

    /// <summary>The field's text was edited. A word being typed, or shortened, is not marked until the caret
    /// leaves it; a paste, an undo or a correction is marked at once.</summary>
    /// <param name="kind">What the edit was.</param>
    /// <param name="caret">Where it left the caret.</param>
    /// <param name="block">In which block, in a rich text.</param>
    public void Edited(TextUndoHistory.EditKind kind, int caret, int block = 0)
    {
        _typedIn = block;
        _typedAt = kind switch
        {
            TextUndoHistory.EditKind.Other => -1,
            // The character, not the place after it: a space typed before a word is not in that word.
            TextUndoHistory.EditKind.Typing => caret - 1,
            _ => caret,
        };
    }

    /// <summary>Nothing is being typed any more: the field lost the focus, or a press went elsewhere.</summary>
    public void DoneTyping()
    {
        if (_typedAt < 0) return;
        _typedAt = -1;
        Changed(_owner);
    }

    /// <summary>The field left the tree.</summary>
    public void Leave()
    {
        if (_service is null) return;
        _service.Unfollow(this);
        _service = null;
        Forget();
    }

    /// <summary>Before the lines of a drawing. False when there is nobody to ask.</summary>
    public bool Begin() => Begin(_drawn);

    private bool Begin(Pass pass)
    {
        _pass = pass;
        var service = (_owner.OverlayHost as ISpellingHost)?.Spelling;
        if (!ReferenceEquals(service, _service))
        {
            Leave();
            _service = service;
            service?.Follow(this);
        }
        if (service?.Checker is null) return false;

        var language = _owner.LanguageInForce;
        if (_language != language || _rightCount != (_right?.Count ?? 0))
        {
            _language = language;
            _rightCount = _right?.Count ?? 0;
            Forget();
        }
        foreach (var line in pass.Before)
        {
            (line.Text, line.Spans) = ("", []);   // or a text long gone would stay
            _spare.Push(line);
        }
        pass.Before.Clear();
        (pass.Before, pass.Now) = (pass.Now, pass.Before);
        return true;
    }

    // ──── For a screen reader ────

    /// <summary>
    /// The misspelled words of a plain text, for a screen reader: of all of it, since a reader reads ahead of
    /// what shows, or of the caret's line in one too long for that. The same array as last time when they are
    /// the same.
    /// </summary>
    /// <param name="text">The field's text.</param>
    /// <param name="caret">Where the caret is.</param>
    /// <param name="focused">Whether the field has the focus.</param>
    public (int Start, int Length)[] Tell(string text, int caret, bool focused)
    {
        if (!BeginTelling()) return [];
        bool all = TellsAll(text.Length);
        for (int start = 0; start <= text.Length;)
        {
            int end = text.IndexOf('\n', start) is >= 0 and var at ? at : text.Length;
            if (all || (caret >= start && caret <= end)) TellMarks(MarksOf(text, start, end, focused ? caret : -1), start);
            start = end + 1;
        }
        return EndTelling();
    }

    /// <summary>Before the blocks of a rich text; then <see cref="TellMarks"/> for each, and
    /// <see cref="EndTelling"/>. False when there is nobody to ask.</summary>
    public bool BeginTelling()
    {
        _telling.Clear();
        if (Begin(_told)) return true;
        _tells = [];
        return false;
    }

    /// <summary>Whether all of a text that long is told, or the caret's line only.</summary>
    public static bool TellsAll(int length) => length <= LongestLine;

    /// <summary>The marks of a line that is at <paramref name="at"/> in what a reader reads.</summary>
    public void TellMarks(List<(int Start, int Length)> marks, int at)
    {
        foreach (var (start, length) in marks) _telling.Add((at + start, length));
    }

    /// <summary>All that was told, by its place in what a reader reads.</summary>
    public (int Start, int Length)[] EndTelling() =>
        _telling.Count == _tells.Length && _tells.AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_telling))
            ? _tells : _tells = [.. _telling];

    // ──── A line ────

    /// <summary>
    /// The misspelled words of the line [<paramref name="start"/>, <paramref name="end"/>) of
    /// <paramref name="text"/>, from the line's start. A whole line of the text, whatever part of it shows.
    /// Good until the next line is asked for. After <see cref="Begin"/>, in the order of the text.
    /// </summary>
    /// <param name="text">The field's text.</param>
    /// <param name="start">Where the line starts.</param>
    /// <param name="end">Where it ends, before its line break.</param>
    /// <param name="caret">Where the caret is in the text; -1 in a field without the focus, or when it is in
    /// another block.</param>
    public List<(int Start, int Length)> MarksOf(string text, int start, int end, int caret) =>
        MarksOf(text, start, end, caret, 0, []);

    /// <summary>The misspelled words of a rich text's block; as for a line of a plain one.</summary>
    /// <param name="block">The block, whole.</param>
    /// <param name="index">Which one it is.</param>
    /// <param name="caret">Where the caret is in it; -1 when it is not.</param>
    public List<(int Start, int Length)> MarksOf(RichBlock block, int index, int caret) =>
        MarksOf(block.Text, 0, block.Text.Length, caret, index, block.Spans);

    private List<(int Start, int Length)> MarksOf(string text, int start, int end, int caret, int block, ImmutableArray<RichSpan> spans)
    {
        bool typedHere = _typedIn == block && _typedAt >= start && _typedAt <= end;
        var line = typedHere ? null : TakeSame(text, start, end - start, spans);
        if (line is null)
        {
            line = _spare.TryPop(out var spare) ? spare : new Line();
            line.Marks.Clear();
            line.Settled = true;
            if (end - start <= LongestLine)
            {
                line.Settled = _service!.FindMarks(Prose(text.AsSpan(start, end - start), spans), _language, _right,
                    typedHere ? _typedAt - start : -1, caret - start, line.Marks, out bool typing,
                    askTyped: _pass == _told);   // a reader asks for the word right after the key that ended it
                if (typing) line.Settled = false;
                else if (typedHere) _typedAt = -1;   // the caret has left the word
            }
        }
        (line.Text, line.Start, line.Length, line.Spans) = (text, start, end - start, spans);
        _pass.Now.Add(line);
        return line.Marks;
    }

    // Most lines are where they were, or as far from it as the lines above grew. A drawing has a few dozen.
    private Line? TakeSame(string text, int start, int length, ImmutableArray<RichSpan> spans)
    {
        var wanted = text.AsSpan(start, length);
        var before = _pass.Before;
        for (int i = 0; i < before.Count; i++)
        {
            var line = before[i];
            if (line.Length != length || !line.Settled) continue;
            if (!(ReferenceEquals(line.Text, text) && line.Start == start)
                && !line.Text.AsSpan(line.Start, line.Length).SequenceEqual(wanted)) continue;
            if (line.Spans != spans && !line.Spans.AsSpan().SequenceEqual(spans.AsSpan())) continue;
            before.RemoveAt(i);
            return line;
        }
        return null;
    }

    // Inline code is no prose. Digits stand for it: what has one in it is not looked at, nor is what is joined to
    // it, and every other word stays where it was. A block's spans are its own, from its start.
    private ReadOnlySpan<char> Prose(ReadOnlySpan<char> text, ImmutableArray<RichSpan> spans)
    {
        bool copied = false;
        foreach (var span in spans)
        {
            if (!span.Marks.Has(InlineStyle.Code)) continue;
            if (!copied)
            {
                if (_prose.Length < text.Length) _prose = new char[text.Length + 64];
                text.CopyTo(_prose);
                copied = true;
            }
            _prose.AsSpan(span.Start, span.Length).Fill('0');
        }
        return copied ? _prose.AsSpan(0, text.Length) : text;
    }

    /// <summary>A wavy line under a mark, from <paramref name="x0"/> to <paramref name="x1"/>, for text of
    /// <paramref name="fontSize"/> on <paramref name="baseline"/>.</summary>
    public void Draw(IRenderContext ctx, float x0, float x1, float baseline, float fontSize)
    {
        float thickness = Math.Max(1f, fontSize * 0.075f), height = thickness * 0.9f, step = thickness * 1.5f;
        float y = baseline + fontSize * 0.17f;
        int count = Math.Max(2, (int)MathF.Ceiling((x1 - x0) / step) + 1);
        if (_wave.Length < count) _wave = new Point[count + 32];
        for (int i = 0; i < count; i++)
            _wave[i] = new Point(Math.Min(x0 + i * step, x1), y + ((i & 1) == 0 ? height : -height));
        ctx.DrawPolyline(_wave.AsSpan(0, count), Color, thickness);
    }

    /// <summary>
    /// What the menu begins with when the caret is at a misspelled word: what it may have been meant to be,
    /// and the two ways to say that it is right. Nothing otherwise, nor when the selection holds more than the word.
    /// </summary>
    /// <param name="text">The field's text.</param>
    /// <param name="lineStart">Where the caret's line starts.</param>
    /// <param name="lineEnd">Where it ends.</param>
    /// <param name="selectionStart">The selection's start; with nothing selected, the caret.</param>
    /// <param name="selectionEnd">The selection's end; with nothing selected, the caret.</param>
    /// <param name="replace">Puts the last in the place of the word that starts at the first, as one edit.</param>
    public IReadOnlyList<ContextMenuItem> MenuItems(string text, int lineStart, int lineEnd, int selectionStart, int selectionEnd,
        Action<int, string, string> replace) => MenuItems(text, lineStart, lineEnd, selectionStart, selectionEnd, replace, []);

    /// <summary>The same in a rich text's block.</summary>
    public IReadOnlyList<ContextMenuItem> MenuItems(RichBlock block, int selectionStart, int selectionEnd, Action<int, string, string> replace) =>
        MenuItems(block.Text, 0, block.Text.Length, selectionStart, selectionEnd, replace, block.Spans);

    private IReadOnlyList<ContextMenuItem> MenuItems(string text, int lineStart, int lineEnd, int selectionStart, int selectionEnd,
        Action<int, string, string> replace, ImmutableArray<RichSpan> spans)
    {
        if (selectionStart < lineStart || selectionEnd > lineEnd || lineEnd - lineStart > LongestLine || !Begin()) return [];
        var service = _service!;
        var line = Prose(text.AsSpan(lineStart, lineEnd - lineStart), spans);
        var marks = new List<(int Start, int Length)>();
        // A word just typed has not been asked about: now it is.
        if (!service.FindMarks(line, _language, _right, -1, -1, marks, out _))
        {
            service.Settle();
            service.FindMarks(line, _language, _right, -1, -1, marks, out _);
        }
        foreach (var (start, length) in marks)
        {
            int from = lineStart + start, to = from + length;
            if (selectionStart < from || selectionEnd > to) continue;
            var word = text[from..to];
            var strings = HultUIStrings.Current;
            var items = new List<ContextMenuItem>();
            foreach (var suggestion in service.Suggest(word, _language))
                items.Add(new() { Label = suggestion, Action = () => replace(from, word, suggestion) });
            if (items.Count == 0) items.Add(new() { Label = strings.NoSpellingSuggestions, IsDisabled = true });
            var language = _language;
            items.Add(ContextMenuItem.Separator());
            items.Add(new() { Label = strings.AddToDictionary, Action = () => service.Learn(word, language) });
            items.Add(new() { Label = strings.IgnoreSpelling, Action = () => service.Ignore(word) });
            items.Add(ContextMenuItem.Separator());
            return items;
        }
        return [];
    }

    void ISpellingFollower.SpellingChanged()
    {
        Forget();
        Changed(_owner);
    }

    private void Forget()
    {
        foreach (var line in _drawn.Now) line.Settled = false;
        foreach (var line in _told.Now) line.Settled = false;
    }
}
