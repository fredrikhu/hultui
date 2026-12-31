using HultUI.Core.Elements;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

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
internal sealed class FieldSpelling(Element owner) : ISpellingFollower
{
    // A line longer than this is no prose, and checking it would be felt at every key.
    private const int LongestLine = 20_000;

    private sealed class Line
    {
        // Of the field's text it was last seen in: the field's own string, not a copy.
        public string Text = "";
        public int Start, Length;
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
    // The lines of the last drawing and of this one, in their order, and those to use again.
    private List<Line> _before = [], _now = [];
    private readonly Stack<Line> _spare = new();
    private Point[] _wave = [];

    /// <summary>A field's <c>SpellCheck</c> is set.</summary>
    public static void Turn(ref FieldSpelling? spelling, Element field, bool on)
    {
        if (on == spelling is not null) return;
        spelling?.Leave();
        spelling = on ? new FieldSpelling(field) : null;
        // For its colour, where the field has been themed already.
        if (on) field.MarkStyleDirty();
        field.MarkPaintDirty();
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
            owner.MarkPaintDirty();
        }
    }

    /// <summary>The colour of the marks: the theme's error colour.</summary>
    public Color Color { get; set; }

    /// <summary>The field's text was edited. A word being typed, or shortened, is not marked until the caret
    /// leaves it; a paste, an undo or a correction is marked at once.</summary>
    public void Edited(TextUndoHistory.EditKind kind, int caret) => _typedAt = kind switch
    {
        TextUndoHistory.EditKind.Other => -1,
        // The character, not the place after it: a space typed before a word is not in that word.
        TextUndoHistory.EditKind.Typing => caret - 1,
        _ => caret,
    };

    /// <summary>Nothing is being typed any more: the field lost the focus, or a press went elsewhere.</summary>
    public void DoneTyping()
    {
        if (_typedAt < 0) return;
        _typedAt = -1;
        owner.MarkPaintDirty();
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
    public bool Begin()
    {
        var service = (owner.OverlayHost as ISpellingHost)?.Spelling;
        if (!ReferenceEquals(service, _service))
        {
            Leave();
            _service = service;
            service?.Follow(this);
        }
        if (service?.Checker is null) return false;

        var language = owner.LanguageInForce;
        if (_language != language || _rightCount != (_right?.Count ?? 0))
        {
            _language = language;
            _rightCount = _right?.Count ?? 0;
            Forget();
        }
        foreach (var line in _before)
        {
            line.Text = "";   // or a text long gone would stay
            _spare.Push(line);
        }
        _before.Clear();
        (_before, _now) = (_now, _before);
        return true;
    }

    /// <summary>
    /// The misspelled words of the line [<paramref name="start"/>, <paramref name="end"/>) of
    /// <paramref name="text"/>, from the line's start. A whole line of the text, whatever part of it shows.
    /// Good until the next line is asked for. After <see cref="Begin"/>, in the order of the text.
    /// </summary>
    /// <param name="text">The field's text.</param>
    /// <param name="start">Where the line starts.</param>
    /// <param name="end">Where it ends, before its line break.</param>
    /// <param name="caret">Where the caret is in the text; -1 in a field without the focus.</param>
    public List<(int Start, int Length)> MarksOf(string text, int start, int end, int caret)
    {
        bool typedHere = _typedAt >= start && _typedAt <= end;
        var line = typedHere ? null : TakeSame(text, start, end - start);
        if (line is null)
        {
            line = _spare.TryPop(out var spare) ? spare : new Line();
            line.Marks.Clear();
            line.Settled = true;
            if (end - start <= LongestLine)
            {
                line.Settled = _service!.FindMarks(text.AsSpan(start, end - start), _language, _right,
                    typedHere ? _typedAt - start : -1, caret - start, line.Marks, out bool typing);
                if (typing) line.Settled = false;
                else if (typedHere) _typedAt = -1;   // the caret has left the word
            }
        }
        (line.Text, line.Start, line.Length) = (text, start, end - start);
        _now.Add(line);
        return line.Marks;
    }

    // Most lines are where they were, or as far from it as the lines above grew. A drawing has a few dozen.
    private Line? TakeSame(string text, int start, int length)
    {
        var wanted = text.AsSpan(start, length);
        for (int i = 0; i < _before.Count; i++)
        {
            var line = _before[i];
            if (line.Length != length || !line.Settled) continue;
            if (!(ReferenceEquals(line.Text, text) && line.Start == start)
                && !line.Text.AsSpan(line.Start, line.Length).SequenceEqual(wanted)) continue;
            _before.RemoveAt(i);
            return line;
        }
        return null;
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
        Action<int, string, string> replace)
    {
        if (selectionStart < lineStart || selectionEnd > lineEnd || lineEnd - lineStart > LongestLine || !Begin()) return [];
        var service = _service!;
        var line = text.AsSpan(lineStart, lineEnd - lineStart);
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
        owner.MarkPaintDirty();
    }

    private void Forget()
    {
        foreach (var line in _now) line.Settled = false;
    }
}
