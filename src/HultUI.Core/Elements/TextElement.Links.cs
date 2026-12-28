using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

// Links in a label (docs/FOCUS.md, "Links in text"): a pointer's click, the keyboard's stops, a
// reader's nodes and the underline of a link the app gave no look of its own.
public partial class TextElement
{
    private LabelLinks? _links;
    private bool _clickWired, _keysWired;

    /// <summary>
    /// Ranges of <see cref="Content"/> that act as links. A click on one, or Enter with the keyboard on
    /// it, calls <see cref="LinkActivated"/> with its target. Tab stops at each, inside the label, and a
    /// screen reader finds each as a link of its own under the label. Independent of
    /// <see cref="Selectable"/>: a plain label can carry links, and a selectable one can still be
    /// dragged across them.
    /// </summary>
    /// <remarks>
    /// <para>A link is underlined, in the text's own colour, unless one of the label's
    /// <see cref="Spans"/> gives any of its range a colour or a decoration: that is then its look. One
    /// told from the text around it by its colour alone is lost to who cannot see the difference
    /// (WCAG 1.4.1), so give it an underline too.</para>
    /// <para>A label with links is focusable, for them. Set <see cref="Element.TabIndex"/> to -1, or
    /// <see cref="Element.IsFocusable"/> to false, after the links, in a place where Tab must not stop at
    /// them (the rows of a list the arrows walk) and where they are reached another way.</para>
    /// </remarks>
    public IReadOnlyList<TextLink>? Links
    {
        get => _links?.Ranges;
        set
        {
            if (ReferenceEquals(Links, value) || LinksEqual(Links, value)) return;
            if (value is not { Count: > 0 })
            {
                if (_links is null) return;
                _links = null;
                IsFocusable = _selectable;
            }
            else if (_links is { } links) links.Take(value);
            else
            {
                _links = new LabelLinks(this, value);
                IsFocusable = true;
                WireLinks();
            }
            _drawnSpansStale = true;
            // Underlined ranges change no metric, but one that splits a bold span shapes it in two.
            // Not marked again while marked: a new label is built on any thread (WrapChanged).
            if (AnyMetricAffecting(_spans) && (DirtyFlags & DirtyFlags.Layout) == 0) MarkLayoutDirty();
            if ((DirtyFlags & DirtyFlags.Paint) == 0) MarkPaintDirty();
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Content);
        }
    }

    /// <summary>Runs with the <see cref="TextLink.Target"/> of a link that was clicked, or followed with
    /// Enter or by a screen reader.</summary>
    public Action<string>? LinkActivated { get; set; }

    internal override IAccessibleContentSource? ContentSource => _links;

    private static bool LinksEqual(IReadOnlyList<TextLink>? a, IReadOnlyList<TextLink>? b)
    {
        if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
        for (int i = 0; i < (a?.Count ?? 0); i++)
            if (a![i] != b![i]) return false;
        return true;
    }

    // One click handler serves links and selection, whichever turns up first, and one for the keys.
    private void WireClick()
    {
        if (_clickWired) return;
        _clickWired = true;
        OnOwn(ClickHandler);
    }

    private void WireKeys()
    {
        if (_keysWired) return;
        _keysWired = true;
        OnOwn(KeyDownHandler);
    }

    private void WireLinks()
    {
        if (_clickWired && _keysWired) return;
        ReserveHandlers((_clickWired ? 0 : 1) + (_keysWired ? 0 : 1));
        WireClick();
        WireKeys();
    }

    // ──── The lines, before they are drawn ────

    /// <summary>
    /// The label's lines as they are laid out now: the ones the last render drew, or, when the label
    /// has changed since or was never drawn (a reader's tree is built before a new label's first frame,
    /// and Tab goes to a link a scroll view has not shown yet), laid out again. Null with no text, and
    /// where the measure context makes no paragraphs (a test's own).
    /// </summary>
    private TextParagraph? ParagraphNow()
    {
        if (string.IsNullOrEmpty(_content)) return null;
        var style = ResolvedInherited;
        float width = Layout.AbsoluteContentBox.Width;
        if (_paragraph is { } drawn && StillLaidOutAs(drawn, style, width)) return drawn;
        if (TextMeasure.Context is not IParagraphContext ctx) return null;
        return _paragraph = ctx.LayoutParagraph(_content, style, width, DrawnSpans, MaxLines, Overflow);
    }

    // ──── The underline ────

    private IReadOnlyList<TextSpan>? _drawnSpans;
    private bool _drawnSpansStale;

    /// <summary>The spans the label is measured and drawn with: <see cref="Spans"/>, and an underline for
    /// each link they give no look. The same list until the text, the links or the spans change.</summary>
    private IReadOnlyList<TextSpan>? DrawnSpans
    {
        get
        {
            if (_links is not { } links) return _spans;
            if (_drawnSpansStale)
            {
                _drawnSpansStale = false;
                _drawnSpans = links.Underlined(_spans);
            }
            return _drawnSpans;
        }
    }

    /// <summary>A label's links, in the order they stand in the text and inside it.</summary>
    private sealed class LabelLinks : LinkNodes
    {
        private readonly TextElement _label;
        private TextLink[]? _inOrder;

        public LabelLinks(TextElement label, IReadOnlyList<TextLink> ranges) : base(label)
        {
            _label = label;
            Ranges = ranges;
        }

        /// <summary>The links as the app gave them.</summary>
        public IReadOnlyList<TextLink> Ranges { get; private set; }

        /// <summary>The label has other links: the keyboard stays on the one with the same target, or on
        /// the one in the same place.</summary>
        public void Take(IReadOnlyList<TextLink> ranges)
        {
            string? was = CurrentTarget;
            Ranges = ranges;
            _inOrder = null;
            Forget();
            if (was is not null) Keep(was);
        }

        /// <summary>The text changed: a link past its end is cut to it, or is none.</summary>
        public void TextChanged() => Take(Ranges);

        /// <summary>The links that have text, each cut to the text's length, by where they start.</summary>
        private TextLink[] InOrder
        {
            get
            {
                if (_inOrder is { } kept) return kept;
                int length = _label._content.Length;
                var links = new List<TextLink>(Ranges.Count);
                for (int i = 0; i < Ranges.Count; i++)
                {
                    var link = Ranges[i];
                    int start = Math.Clamp(link.Start, 0, length), end = Math.Clamp(link.End, start, length);
                    if (end > start) links.Add(link with { Start = start, Length = end - start });
                }
                // Stable, and mostly in order already.
                for (int i = 1; i < links.Count; i++)
                    for (int j = i; j > 0 && links[j - 1].Start > links[j].Start; j--)
                        (links[j - 1], links[j]) = (links[j], links[j - 1]);
                return _inOrder = [.. links];
            }
        }

        internal override int Count => InOrder.Length;
        internal override bool OnlyStops => !_label._selectable;
        protected override string TargetOf(int link) => InOrder[link].Target;

        protected override int FirstFromCaret
        {
            get
            {
                if (!_label._selectable) return 0;
                int link = 0;
                while (link < InOrder.Length && InOrder[link].Start < _label._caret) link++;
                return link;
            }
        }

        protected override string NameOf(int link)
        {
            var range = InOrder[link];
            return range.Length == _label._content.Length ? _label._content : _label._content.Substring(range.Start, range.Length);
        }

        protected override void AddBoxesOf(int link, List<Rect> boxes)
        {
            var range = InOrder[link];
            _label.ParagraphNow()?.SelectionBoxes(range.Start, range.End, boxes);
        }

        protected override object? NodesOf => _label.ParagraphNow();

        protected override bool Open(int link)
        {
            if (_label.LinkActivated is not { } activate) return false;
            activate(InOrder[link].Target);
            return true;
        }

        /// <summary><paramref name="spans"/> with an underline added over each link that none of them gives
        /// a colour or a decoration. A span partly under such a link is cut at the link's ends.</summary>
        public IReadOnlyList<TextSpan>? Underlined(IReadOnlyList<TextSpan>? spans)
        {
            List<TextSpan>? drawn = null;
            int from = 0;
            foreach (var link in InOrder)
            {
                if (link.Start < from || HasLook(link, spans)) continue;   // over the link before, or the app's
                drawn = Underline(drawn ?? (spans is null ? [] : [.. spans]), link);
                from = link.End;
            }
            return drawn ?? spans;
        }

        private static bool HasLook(TextLink link, IReadOnlyList<TextSpan>? spans)
        {
            for (int i = 0; i < (spans?.Count ?? 0); i++)
            {
                var span = spans![i];
                if (span.Start < link.End && span.End > link.Start
                    && (span.Color.A > 0 || span.Decoration != TextDecoration.None))
                    return true;
            }
            return false;
        }

        private static List<TextSpan> Underline(List<TextSpan> spans, TextLink link)
        {
            var result = new List<TextSpan>(spans.Count + 2);
            int at = link.Start;   // how far the link is underlined
            foreach (var span in spans)
            {
                int start = Math.Max(span.Start, link.Start), end = Math.Min(span.End, link.End);
                if (end <= start)
                {
                    if (span.Start >= link.End) Fill(link.End);
                    result.Add(span);
                    continue;
                }
                Fill(start);
                if (span.Start < start) result.Add(span with { Length = start - span.Start });
                result.Add(span with { Start = start, Length = end - start, Decoration = TextDecoration.Underline });
                if (span.End > end) result.Add(span with { Start = end, Length = span.End - end });
                at = end;
            }
            Fill(link.End);
            return result;

            void Fill(int to)
            {
                if (to > at) result.Add(new TextSpan(at, to - at, default, Decoration: TextDecoration.Underline));
                at = Math.Max(at, to);
            }
        }
    }
}
