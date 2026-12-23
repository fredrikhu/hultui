using System.Collections.Immutable;
using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

// The document's links, its pictures' too (docs/FOCUS.md, "Links in text"): a reader's nodes, the hand
// over them and, in the viewer, the keyboard's stops. An editable document's Tab and Enter are the
// text's: its links open by Ctrl+click, the context menu and a reader.
public partial class RichTextEditorElement
{
    private DocumentLinks? _links;
    private RichDocument? _linksOf;   // the document they were found in

    /// <summary>Counts the layouts made: with the scroll offset, where the links are.</summary>
    private int _layouts;

    internal override IAccessibleContentSource? ContentSource => LinksNow();

    /// <summary>The links of the document as it is now; null when it has none.</summary>
    private DocumentLinks? LinksNow()
    {
        if (!ReferenceEquals(_state.Document, _linksOf)) FindLinks(_state.Document);
        return _links is { Count: > 0 } links ? links : null;
    }

    // An edit shares the blocks it did not touch, so those at either end keep the links they had, and the
    // blocks between are looked through: a key typed in 5,000 blocks looks through one, and copies none of
    // the others' links while the block keeps as many as it had.
    private void FindLinks(RichDocument doc)
    {
        ImmutableArray<RichBlock> was = _linksOf?.Blocks ?? [], now = doc.Blocks;
        _linksOf = doc;
        int shared = Math.Min(was.Length, now.Length), start = 0, end = 0;
        while (start < shared && ReferenceEquals(was[start], now[start])) start++;
        while (end < shared - start && ReferenceEquals(was[^(end + 1)], now[^(end + 1)])) end++;

        List<DocumentLink>? found = null;
        for (int i = start; i < now.Length - end; i++) AddLinksOf(now[i], i, ref found);
        if (_links is null && found is null) return;
        (_links ??= new DocumentLinks(this)).Replace(start, was.Length - end, found, now.Length - was.Length);
    }

    private static void AddLinksOf(RichBlock block, int index, ref List<DocumentLink>? links)
    {
        if (block.Image is { Link: { } target })
        {
            (links ??= []).Add(new DocumentLink(index, 0, 0, target));
            return;
        }
        if (block.IsPreformatted) return;   // drawn without its marks (SpansOf)
        int from = links?.Count ?? 0;
        foreach (var span in block.Spans)
        {
            if (span.Marks.Link is not { } link) continue;
            // A word in bold inside a link is a span of its own, and the same link.
            if (links is not null && links.Count > from && links[^1] is var last && last.End == span.Start && last.Target == link)
                links[^1] = last with { Length = span.End - last.Start };
            else (links ??= []).Add(new DocumentLink(index, span.Start, span.Length, link));
        }
    }

    /// <summary>Where the links were when the tree was last asked to look; nothing for no links.</summary>
    private (int Layout, float ScrollY) _linksTold;

    // Called from Render, as NoteViewFrame: the tree is built before the frame is drawn, so it has the
    // links' boxes as they were then, none before the first. When they are drawn somewhere else it is
    // brought up to date, on the schedule of a scroll view's.
    private void NoteLinks()
    {
        if (!AccessibilityClients.Active) return;
        var now = LinksNow() is null ? default : (_layouts, _scrollY);
        if (now == _linksTold) return;
        _linksTold = now;
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.BoundingRect);
    }

    /// <summary>The link of block <paramref name="Block"/>'s characters from <paramref name="Start"/>, or its
    /// picture's, which has none.</summary>
    private readonly record struct DocumentLink(int Block, int Start, int Length, string Target)
    {
        public int End => Start + Length;
    }

    private sealed class DocumentLinks(RichTextEditorElement editor) : LinkNodes(editor)
    {
        /// <summary>In document order.</summary>
        public DocumentLink[] Items { get; private set; } = [];

        /// <summary>Puts <paramref name="found"/> in place of the links of the blocks from
        /// <paramref name="fromBlock"/> up to <paramref name="toBlock"/>, and moves those after by
        /// <paramref name="moved"/> blocks.</summary>
        public void Replace(int fromBlock, int toBlock, List<DocumentLink>? found, int moved)
        {
            string? was = CurrentTarget;
            int head = FirstIn(fromBlock), tail = FirstIn(toBlock), count = found?.Count ?? 0;
            var links = Items;
            if (count != tail - head || moved != 0)
            {
                links = new DocumentLink[head + count + Items.Length - tail];
                Items.AsSpan(0, head).CopyTo(links);
                for (int i = tail, to = head + count; i < Items.Length; i++, to++)
                    links[to] = Items[i] with { Block = Items[i].Block + moved };
            }
            found?.CopyTo(links, head);
            Items = links;
            Forget();
            if (was is not null) Keep(was);
        }

        /// <summary>The first link in <paramref name="block"/> or a later one; how many there are, for none.</summary>
        private int FirstIn(int block)
        {
            int from = 0, to = Items.Length;
            while (from < to)
            {
                int mid = (from + to) >> 1;
                if (Items[mid].Block < block) from = mid + 1; else to = mid;
            }
            return from;
        }

        internal override int Count => Items.Length;
        internal override bool KeyboardStops => editor._readOnly;
        protected override bool OwnerIsStop => true;
        internal override bool RingsOwner => false;   // the field shows its focus itself
        protected override string TargetOf(int link) => Items[link].Target;

        protected override string NameOf(int link)
        {
            var item = Items[link];
            var block = editor._state.Document[item.Block];
            return item.Length == 0 ? PictureWords(block.Image, HultUIStrings.Current.Picture)
                : block.Text.Substring(item.Start, item.Length);
        }

        protected override bool Open(int link)
        {
            if (editor.LinkActivated is not { } activate) return false;
            activate(Items[link].Target);
            return true;
        }

        protected override int FirstFromCaret
        {
            get
            {
                var caret = editor._state.Selection.Focus;
                int link = 0;
                while (link < Items.Length && new RichPosition(Items[link].Block, Items[link].Start) < caret) link++;
                return link;
            }
        }

        protected override object NodesOf => (editor._layouts, editor._scrollY);

        /// <summary>The link's boxes as they are drawn: scrolled, and cut to what the editor shows.</summary>
        protected override void AddBoxesOf(int link, List<Rect> boxes)
        {
            if (LayoutOf(link) is not { } block) return;
            var content = editor.Layout.AbsoluteContentBox;
            var view = new Rect(0, 0, content.Width, content.Height);
            float top = block.Top - editor._scrollY;
            if (top >= view.Height || top + block.Height <= 0) return;
            int from = boxes.Count, to = from;
            AddDocumentBoxes(link, block, boxes);
            for (int i = from; i < boxes.Count; i++)
            {
                var box = boxes[i].Translate(0, -editor._scrollY).Intersect(view);
                if (box.Width > 0 && box.Height > 0) boxes[to++] = box;
            }
            boxes.RemoveRange(to, boxes.Count - to);
        }

        private void AddDocumentBoxes(int link, BlockLayout block, List<Rect> boxes)
        {
            var item = Items[link];
            if (block.Paragraph is not { } text)
            {
                boxes.Add(block.PictureRect.Translate(0, block.Top));
                return;
            }
            int from = boxes.Count;
            text.SelectionBoxes(item.Start, item.End, boxes);
            for (int i = from; i < boxes.Count; i++)
                boxes[i] = boxes[i].Translate(block.TextX, block.Top + block.TextY);
        }

        /// <summary>Its block as laid out now; null before the editor was first drawn.</summary>
        private BlockLayout? LayoutOf(int link) =>
            editor.EnsureFreshLayout() && Items[link].Block < editor._blocks.Count ? editor._blocks[Items[link].Block] : null;

        protected override (int From, int To) Near(Point at)
        {
            if (!editor.EnsureFreshLayout()) return (0, 0);
            int block = editor.BlockAt(at.X, at.Y + editor._scrollY);
            return (FirstIn(block), FirstIn(block + 1));
        }

        /// <summary>A hand where a click follows the link: with Ctrl held, in an editable document.</summary>
        internal override CursorType? CursorAt(Point pointer, KeyModifiers modifiers) =>
            editor.FollowsLinks(modifiers) ? base.CursorAt(pointer, modifiers) : null;

        internal override void Reveal(int link)
        {
            if (LayoutOf(link) is not { } block)
            {
                editor._needsScrollToLink = true;   // not drawn yet: when it is
                editor.MarkPaintDirty();
                return;
            }
            var boxes = new List<Rect>();
            AddDocumentBoxes(link, block, boxes);
            if (boxes.Count > 0) editor.ScrollIntoView(boxes[0].Y, boxes[^1].Bottom);
        }
    }

    /// <summary>Whether a press with <paramref name="modifiers"/> follows a link: any in the viewer, with Ctrl
    /// in an editor, where a plain one puts the caret in it.</summary>
    private bool FollowsLinks(KeyModifiers modifiers) => _readOnly || modifiers.HasFlag(KeyModifiers.Ctrl);

    private bool _needsScrollToLink;

    /// <summary>Scrolls the editor the least that shows the document from <paramref name="top"/> to
    /// <paramref name="bottom"/>; from its top, for what is taller than the editor.</summary>
    private void ScrollIntoView(float top, float bottom)
    {
        float viewport = Layout.AbsoluteContentBox.Height;
        if (top < _scrollY || bottom - top >= viewport) ScrollOffsetY = top;
        else if (bottom > _scrollY + viewport) ScrollOffsetY = bottom - viewport;
    }
}
