using HultUI.Core.Layout;
using HultUI.Core.Styling;

namespace HultUI.Core.Rendering;

/// <summary>
/// A measure context that lays a paragraph out outside a render
/// (<see cref="IRenderContext.LayoutParagraph"/>): the same lines, from the same pipeline. The boxes of
/// a label's links are asked for before it is drawn, by a reader's tree and by the scroll that brings
/// one into view.
/// </summary>
internal interface IParagraphContext
{
    TextParagraph LayoutParagraph(string text, ResolvedInheritedStyle style, float maxWidth,
        IReadOnlyList<TextSpan>? spans, int? maxLines, TextOverflow overflow);
}
