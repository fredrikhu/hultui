using HultUI.Core.Printing;
using HultUI.Core.Rendering;
using HultUI.Core.RichText;

namespace HultUI.Core.Elements;

public partial class RichTextEditorElement
{
    // Between blocks, lines and table rows, when the whole document shows. One that scrolls is the part in view.
    protected internal override void AddPageParts(PageParts parts, IRenderContext ctx)
    {
        var content = Layout.AbsoluteContentBox;
        EnsureLayout(ctx, content.Width);
        if (_documentHeight > content.Height + 0.5f) return;
        float origin = content.Y - Layout.AbsoluteY;
        for (int i = 0; i < _blocks.Count; i++)
        {
            var bl = _blocks[i];
            if (bl.Table is { } table)
            {
                // The first row is the header.
                var rows = table.RowY;
                for (int r = 0; r < rows.Length - 1; r++)
                {
                    float top = table.Top + rows[r], bottom = r == rows.Length - 2 ? table.Top + table.Height : table.Top + rows[r + 1];
                    parts.Add(origin + top, bottom - top, withNext: r == 0 && rows.Length > 2);
                }
                i = table.Range.End - 1;
                continue;
            }
            bool heading = bl.Block.Kind == BlockKind.Heading;
            if (bl.Paragraph is not { Lines: { Count: > 1 } lines })
            {
                parts.Add(origin + bl.Top, bl.Height, heading);
                continue;
            }
            // The padding around its lines goes with the first and the last.
            bool prose = IsProse(bl.Block);
            for (int k = 0; k < lines.Count; k++)
            {
                float top = k == 0 ? 0f : bl.TextY + lines[k].OffsetY;
                float bottom = k == lines.Count - 1 ? bl.Height : bl.TextY + lines[k].OffsetY + lines[k].Height;
                parts.Add(origin + bl.Top + top, Math.Max(0f, bottom - top), heading || prose && (k == 0 || k == lines.Count - 2));
            }
        }
    }
}
