using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// The window, as a text control sees it when its caret has moved: the scroll views round the control are to
/// show the caret. Asked for at the edit and done after the frame's layout, when a control that is as tall as
/// its text has its new height. docs/FOCUS.md, "Scrolled into view".
/// </summary>
internal interface ICaretFollower
{
    /// <param name="control">The control, an <see cref="IFollowedCaret"/>.</param>
    /// <param name="unfocused">Also when something else has the focus: a find bar shows its match in a text it
    /// is not in. Otherwise a control without the focus when the frame is made is not followed.</param>
    void FollowCaret(Element control, bool unfocused);
}

/// <summary>A text control whose caret the window keeps in view.</summary>
internal interface IFollowedCaret
{
    /// <summary>Scrolls the control's own view to the caret, where that is due, and answers what the scroll
    /// views round it are to show: the caret's box where it is then, in the space of
    /// <see cref="Element.Layout"/>. Null while the control cannot say, before its first frame.</summary>
    Rect? CaretToFollow();
}
