using System.Text;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Terminal.Emulation;

namespace HultUI.Terminal;

/// <summary>
/// OSC 8 links. Under the pointer a link is underlined, every stretch of it (a link that wrapped
/// is one link when the program gave it an id), and the pointer becomes a hand. Ctrl+click
/// raises <see cref="TerminalController.LinkActivated"/>; a plain click selects, as it does
/// anywhere else. Ctrl+click is the element's even while the program tracks the mouse. A screen
/// reader finds the links on the screen as nodes of their own, by the text the program gave them, and
/// opens one as Ctrl+click does. The keyboard's way to them is not here: Tab and Enter are the program's.
/// </summary>
public sealed partial class TerminalElement
{
    /// <summary>The cell under the pointer, while it is over the element.</summary>
    private (int Column, int Row)? _pointerCell;
    private LinkSpan? _hoverLink;

    private LinkSpan? LinkAtCell(int column, int row)
    {
        foreach (var link in _snapshot.Links)
            if (link.Covers(column, row)) return link;
        return null;
    }

    /// <summary>Follows the pointer: the hovered link, and the hand over it.</summary>
    private void TrackHover(Point position)
    {
        var cell = CellAt(position);
        _pointerCell = cell;
        SetHoverLink(LinkAtCell(cell.Column, cell.Row));
    }

    private void OnPointerLeave(PointerLeaveEvent e)
    {
        _pointerCell = null;
        SetHoverLink(null);
    }

    private void SetHoverLink(LinkSpan? link)
    {
        if (link == _hoverLink) return;
        bool wasOver = _hoverLink is not null;
        _hoverLink = link;
        if (wasOver != link is not null)
        {
            Inherited.Cursor = link is not null ? CursorType.Pointer : CursorType.Text;
            MarkStyleDirty(); // the window puts the new cursor up without the pointer moving
        }
        MarkPaintDirty();
    }

    /// <summary>Ctrl+click on a link: tells the application. Returns whether it was one.</summary>
    private bool ActivateLink(PointerDownEvent e, int column, int row)
    {
        if ((e.Modifiers & KeyModifiers.Ctrl) == 0 || e.Button != PointerEvent.LeftButton) return false;
        if (LinkAtCell(column, row) is not { } link) return false;
        _controller!.RaiseLinkActivated(new TerminalLink(link.Url, link.Id));
        return true;
    }

    private ScreenLinks? _screenLinks;

    // The links as last drawn. A reader is told of others with the screen they are on, once it settles.
    internal override IAccessibleContentSource? ContentSource =>
        _controller is null || _snapshot.Links.Count == 0 ? null : (_screenLinks ??= new ScreenLinks(this)).Now();

    /// <summary>The links on the screen, a link in several stretches as one.</summary>
    private sealed class ScreenLinks(TerminalElement terminal) : LinkNodes(terminal)
    {
        private readonly List<List<LinkSpan>> _links = [];
        private (long Generation, long Top, float CellWidth, float CellHeight) _of = (-1, 0, 0, 0);

        public ScreenLinks Now()
        {
            var s = terminal._snapshot;
            var now = (s.Generation, s.LinesDropped + s.ViewportTop, terminal._cellWidth, terminal._cellHeight);
            if (now == _of) return this;
            _of = now;
            Forget();
            _links.Clear();
            foreach (var span in s.Links)
            {
                var link = span.Id is null ? null : _links.Find(l => l[0].SameLinkAs(span));
                if (link is null) _links.Add([span]);
                else link.Add(span);
            }
            return this;
        }

        internal override int Count => _links.Count;
        internal override bool KeyboardStops => false;
        internal override CursorType? CursorAt(Point pointer, KeyModifiers modifiers) => null;   // SetHoverLink's
        protected override string TargetOf(int link) => _links[link][0].Url;
        protected override object NodesOf => _of;

        protected override string NameOf(int link)
        {
            var s = terminal._snapshot;
            var name = new StringBuilder();
            LinkSpan? before = null;
            foreach (var span in _links[link])
            {
                // One that wraps goes on in the next row; another stretch of it is another word.
                if (before is { } b && !(b.End == s.Columns && span.Row == b.Row + 1 && span.Start == 0)) name.Append(' ');
                before = span;
                foreach (var cell in s.Row(span.Row)[span.Start..Math.Min(span.End, s.Columns)])
                    if (cell.Width != 0) name.Append(cell.Cluster ?? (cell.CodePoint == 0 ? " " : terminal.TextOf(cell.CodePoint)));
            }
            return name.ToString().Trim();
        }

        protected override void AddBoxesOf(int link, List<Rect> boxes)
        {
            foreach (var span in _links[link])
                boxes.Add(new Rect(span.Start * terminal._cellWidth, span.Row * terminal._cellHeight,
                    (span.End - span.Start) * terminal._cellWidth, terminal._cellHeight));
        }

        protected override bool Open(int link)
        {
            var span = _links[link][0];
            terminal._controller!.RaiseLinkActivated(new TerminalLink(span.Url, span.Id));
            return true;
        }
    }

    /// <summary>The hovered link's underline on one row, after the text. Recomputed from this
    /// frame's snapshot, so a link that scrolled away is not underlined where it was.</summary>
    private void DrawLinkUnderline(IRenderContext ctx, TerminalSnapshot s, int row, float left, float y,
        float underlineY, float t, float scale)
    {
        if (_pointerCell is not { } p || LinkAtCell(p.Column, p.Row) is not { } hovered) return;
        var cells = s.Row(row);
        foreach (var link in s.Links)
        {
            if (link.Row != row || !link.SameLinkAs(hovered)) continue;
            float x0 = Snap(left + link.Start * _cellWidth, scale), x1 = Snap(left + link.End * _cellWidth, scale);
            var color = Rgb(cells[Math.Clamp(link.Start, 0, cells.Length - 1)].Foreground);
            ctx.DrawRect(new Rect(x0, underlineY, x1 - x0, t), color);
        }
    }
}
