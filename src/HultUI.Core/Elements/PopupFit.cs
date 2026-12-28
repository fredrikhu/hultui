using HultUI.Core.Components;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// A popup's content that has a say in how it fits a small window: what scrolls in it, what it cuts
/// short. Any other content is held to the room where it is larger than the window, and no more
/// (<see cref="PopupFit"/>).
/// </summary>
internal interface IFitsWindow
{
    /// <summary>Asked before the popup is laid out: hold what there is to hold
    /// (<see cref="PopupFit.Hold"/>).</summary>
    void FitTo(PopupFit fit);

    /// <summary>Asked after each pass over the layout. True when it changed something, and the popup
    /// is to be laid out again. <paramref name="pass"/> is 0 after the first.</summary>
    bool Refit(PopupFit fit, int pass);
}

/// <summary>
/// Lays one popup out in its window, no larger than the window less a margin. Every overlay goes
/// through here (<c>Window.LayOutOverlay</c>), on opening, when something in it changed and at each new
/// size of the window, so one that is open when the window shrinks fits again.
/// </summary>
/// <remarks>
/// <para>An overlay was laid out against the window's size, and nothing said it may not be larger: a
/// dialog's panel of 400 kept its 400 in a window of 240, both of its buttons outside. The limit is
/// the popup's own <see cref="BoxStyle.MaxWidth"/> and <see cref="BoxStyle.MaxHeight"/>, the smaller of
/// what the app gave and the room, set before the layout: the layout engine has nothing new to ask of
/// every element. A popup that is smaller than the room lays out as it did.</para>
/// <para>A rebuild writes the app's own maximum over the one held, and a window that grows gives it
/// back, so both are kept here: a maximum that is not the one last set is the app's.</para>
/// </remarks>
internal sealed class PopupFit
{
    /// <summary>The least a popup keeps from the window's edges once it is as large as the window
    /// allows. A smaller one goes where it is placed, to the edge if that is where it belongs.</summary>
    public const float Margin = 8f;

    /// <summary>The most passes over one popup: a dialog moved up, its wide parts narrowed level by
    /// level, then scrolled as a whole. One that fits takes one.</summary>
    private const int MostPasses = 8;

    private struct Held
    {
        public Dimension OwnWidth, SetWidth, OwnHeight, SetHeight;
        public int Round;
    }

    private readonly Dictionary<Element, Held> _held = new(ReferenceEqualityComparer.Instance);
    private readonly List<(ScrollViewElement View, float X, float Y)> _offsets = [];
    private int _round;

    /// <summary>The window's size, less the keyboard.</summary>
    public Size Window { get; private set; }

    /// <summary>What a popup keeps clear at each side: the margin, or the window's safe area where the
    /// system's bars take more.</summary>
    public Thickness Clear { get; private set; }

    /// <summary>The most a popup may be: the window less <see cref="Clear"/>.</summary>
    public Size Room => new(
        Math.Max(0f, Window.Width - Clear.Horizontal), Math.Max(0f, Window.Height - Clear.Vertical));

    /// <summary>Lays <paramref name="content"/> out in <paramref name="window"/>, whose
    /// <paramref name="safeArea"/> edges the system draws over.</summary>
    public void LayOut(Element content, LayoutEngine engine, Size window, Thickness safeArea)
    {
        Window = window;
        Clear = new Thickness(Math.Max(Margin, safeArea.Top), Math.Max(Margin, safeArea.Right),
            Math.Max(Margin, safeArea.Bottom), Math.Max(Margin, safeArea.Left));
        _round++;

        // A pass on the way to the last may leave a view less to scroll through than it has in the
        // end: where the user had scrolled to is put back after it.
        _offsets.Clear();
        NoteOffsets(content);

        var fits = Inner(content) as IFitsWindow;
        fits?.FitTo(this);
        LetGoOfTheRest();

        engine.PerformLayout(content, window.Width, window.Height, forceRootFill: false);
        int pass = 0;
        while (pass < MostPasses && (fits?.Refit(this, pass) ?? HoldWhatIsTooLarge(content)))
        {
            pass++;
            engine.PerformLayout(content, window.Width, window.Height, forceRootFill: false);
        }
        if (pass > 0)
            foreach (var (view, x, y) in _offsets) view.RestoreOffsets(x, y);
        _offsets.Clear();
    }

    /// <summary>An app's own overlay: as it is while it fits the window, all of it or a pixel less.</summary>
    private bool HoldWhatIsTooLarge(Element content)
    {
        bool wide = content.Layout.Width > Window.Width + 0.5f, tall = content.Layout.Height > Window.Height + 0.5f;
        if (!wide && !tall) return false;
        var (width, height) = (float.PositiveInfinity, float.PositiveInfinity);
        if (wide || IsHeld(content.BoxRead.MaxWidth, Room.Width)) width = Room.Width;
        if (tall || IsHeld(content.BoxRead.MaxHeight, Room.Height)) height = Room.Height;
        var (maxWidth, maxHeight) = (content.BoxRead.MaxWidth, content.BoxRead.MaxHeight);
        HoldThrough(content, new Size(width, height));
        return maxWidth != content.BoxRead.MaxWidth || maxHeight != content.BoxRead.MaxHeight;

        static bool IsHeld(Dimension max, float room) => max == Dimension.Px(room);
    }

    /// <summary>Where a popup of <paramref name="size"/> goes that was to go to
    /// (<paramref name="x"/>, <paramref name="y"/>): one that takes all the room there is has the margin
    /// at both sides.</summary>
    public (float X, float Y) Inset(float x, float y, Size size) => (
        Math.Abs(size.Width - Room.Width) < 0.5f ? Clear.Left : x,
        Math.Abs(size.Height - Room.Height) < 0.5f ? Clear.Top : y);

    /// <summary>The first element under <paramref name="content"/> that is not a component's host: an
    /// app's dialog or popover is often a component.</summary>
    public static Element Inner(Element content)
    {
        while (content is ComponentHost { Children.Count: > 0 } host) content = host.Children[0];
        return content;
    }

    /// <summary><see cref="Hold"/> for <paramref name="content"/> and, when it is a component's host,
    /// what the component built: the host is as large as that.</summary>
    /// <param name="content">The popup's content.</param>
    /// <param name="room">The most it may be; an infinite side is not held.</param>
    /// <param name="keepShares">Leave a side given in percent as it is: the app asked for that share of
    /// the window (a layer of its own over all of it).</param>
    public void HoldThrough(Element content, Size room, bool keepShares = false)
    {
        while (true)
        {
            var box = content.BoxRead;
            Hold(content,
                keepShares && box.Width.Unit == DimensionUnit.Percent ? float.PositiveInfinity : room.Width,
                keepShares && box.Height.Unit == DimensionUnit.Percent ? float.PositiveInfinity : room.Height);
            if (content is not ComponentHost { Children.Count: > 0 } host) return;
            content = host.Children[0];
        }
    }

    /// <summary>Holds <paramref name="element"/> to <paramref name="width"/> by <paramref name="height"/>,
    /// or to its own maximum where that is less; an infinite side is its own again.</summary>
    /// <returns>Whether that changed anything.</returns>
    public bool Hold(Element element, float width, float height)
    {
        var box = element.BoxRead;
        bool known = _held.TryGetValue(element, out var held);
        if (!known || box.MaxWidth != held.SetWidth) held.OwnWidth = box.MaxWidth;
        if (!known || box.MaxHeight != held.SetHeight) held.OwnHeight = box.MaxHeight;
        held.SetWidth = Least(held.OwnWidth, width, Window.Width);
        held.SetHeight = Least(held.OwnHeight, height, Window.Height);
        held.Round = _round;
        _held[element] = held;
        return Set(element, held.SetWidth, held.SetHeight);
    }

    private static Dimension Least(Dimension own, float most, float whole)
    {
        if (float.IsPositiveInfinity(most)) return own;
        return own.Resolve(whole) is { } given && given <= most ? own : Dimension.Px(most);
    }

    private static bool Set(Element element, Dimension maxWidth, Dimension maxHeight)
    {
        var box = element.BoxRead;
        if (box.MaxWidth == maxWidth && box.MaxHeight == maxHeight) return false;
        element.Box.MaxWidth = maxWidth;
        element.Box.MaxHeight = maxHeight;
        element.MarkLayoutDirty();
        return true;
    }

    /// <summary>What an earlier round held and this one does not is its own size again.</summary>
    private void LetGoOfTheRest()
    {
        List<Element>? gone = null;
        foreach (var (element, held) in _held)
            if (held.Round != _round) (gone ??= []).Add(element);
        if (gone is null) return;
        foreach (var element in gone)
        {
            var held = _held[element];
            var box = element.BoxRead;
            _held.Remove(element);
            Set(element, box.MaxWidth == held.SetWidth ? held.OwnWidth : box.MaxWidth,
                box.MaxHeight == held.SetHeight ? held.OwnHeight : box.MaxHeight);
        }
    }

    /// <summary>
    /// Narrows what is too wide for the column it stands in, under <paramref name="popup"/>: a field
    /// given 300 pixels in a dialog that is 184 wide now. A row's parts shrink by themselves; a
    /// column's keep the width they were given, and the popup would have to be scrolled sideways to
    /// read it.
    /// </summary>
    /// <returns>Whether it narrowed anything. What is inside that is found on the next pass.</returns>
    public bool NarrowWideParts(Element popup)
    {
        bool narrowed = false;
        Walk(popup);
        return narrowed;

        void Walk(Element parent)
        {
            float room = parent.Layout.AbsoluteContentBox.Width;
            var flex = parent.FlexRead;
            bool column = !parent.GridRead.HasTemplate && flex.Direction is FlexDirection.Column or FlexDirection.ColumnReverse;
            var children = parent.Children;
            for (int i = 0; i < children.Count; i++)
            {
                var child = children[i];
                if (child.PositionRead.Type == PositionType.Absolute) continue;
                // What scrolls sideways itself is as wide inside as it likes.
                if (child is ScrollViewElement && child.BoxRead.OverflowX == Overflow.Scroll) continue;
                float margin = child.BoxRead.Margin.Horizontal;
                if (column && child.BoxRead.Width.Unit == DimensionUnit.Pixels && child.Layout.Width + margin > room + 0.5f)
                    narrowed |= Hold(child, Math.Max(0f, room - margin), HeldHeight(child));
                Walk(child);
            }
        }
    }

    private float HeldHeight(Element element) =>
        _held.TryGetValue(element, out var held) && held.SetHeight != held.OwnHeight && held.SetHeight.Resolve(Window.Height) is { } most
            ? most : float.PositiveInfinity;

    private void NoteOffsets(Element element)
    {
        if (element is ScrollViewElement view && (view.ScrollOffsetX != 0f || view.ScrollOffsetY != 0f))
            _offsets.Add((view, view.ScrollOffsetX, view.ScrollOffsetY));
        var children = element.Children;
        for (int i = 0; i < children.Count; i++) NoteOffsets(children[i]);
    }
}
