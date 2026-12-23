using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// The menu beside an app's own <c>Draggable()</c>, as docs/DRAG-AND-DROP.md writes it ("Without Dragging: the
/// Menu Pattern"): the list is reordered by a drag, by clicks alone and by keys alone (plan 25, step 2.7).
/// </summary>
public class DragMenuPatternTests
{
    private sealed class Reordered : Component
    {
        public readonly List<string> _items = ["one", "two", "three"];

        // As in the docs from here.
        void MoveTo(int from, int to)
        {
            if (to < 0 || to >= _items.Count || to == from) return;
            var item = _items[from];
            _items.RemoveAt(from);
            _items.Insert(to, item);
            MarkDirty();
        }

        Element Row(int index)
        {
            var row = Box.New()
                .Draggable()
                .OnDragStart(e => e.DragData.Set("row", index))
                .OnDragOver(e => e.Accepted = e.DragData.Has("row"))
                .OnDrop(e => { if (e.DragData.TryGet<int>("row", out var from)) MoveTo(from, index); })
                .ContextMenu(() =>
                [
                    new ContextMenuItem { Label = "Move up", IsDisabled = index == 0, Action = () => MoveTo(index, index - 1) },
                    new ContextMenuItem { Label = "Move down", IsDisabled = index == _items.Count - 1, Action = () => MoveTo(index, index + 1) },
                ])
                .Children(Text.New(_items[index]));
            row.Key = _items[index];
            row.IsFocusable = true;
            row.ShowsFocusVisual = true;
            return row;
        }
        // To here.

        public override Element Build() => Flex.Column().Children([.. _items.Select((_, i) => Row(i))]);
    }

    private static (HeadlessSession Session, Reordered App, Func<string, Element> Row) Show()
    {
        var session = HeadlessSession.Create(300, 200);
        var app = new Reordered();
        var host = app.Mount();
        session.Window.SetRoot(host);
        session.PumpFrames(2);
        return (session, app, item => LayoutProbe.Descendants<Element>(host).Single(e => e.Key == item));
    }

    private static Point Centre(Element e)
    {
        var box = e.WindowBorderBox;
        return new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    [Fact]
    public void ByADrag()
    {
        var (session, app, row) = Show();
        using var _ = session;
        session.Window.Drag(Centre(row("one")), Centre(row("three")));
        session.PumpFrames(2);
        Assert.Equal(["two", "three", "one"], app._items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ByClicksAlone_OrByAFinger(bool finger)
    {
        var (session, app, row) = Show();
        using var _ = session;
        if (finger) session.Window.LongPress(row("one"));
        else session.Window.RightClick(row("one"));
        session.PumpFrames(2);
        var item = Walk(session.Window.AccessibilityTree).Single(n => n.Role == AccessibilityRole.MenuItem && n.Name == "Move down").BoundingRect;
        var (x, y) = (item.X + item.Width / 2, item.Y + item.Height / 2);
        if (finger) session.Window.Tap(x, y);
        else session.Window.Click(x, y);
        session.PumpFrames(2);
        Assert.Equal(["two", "one", "three"], app._items);
    }

    [Fact]
    public void ByKeysAlone_AndTheFocusGoesAlong()
    {
        var (session, app, row) = Show();
        using var _ = session;
        void Press(KeyCode key)
        {
            session.Window.PressKey(key);
            session.PumpFrames(2);
        }
        Press(KeyCode.Tab);
        for (int i = 0; i < 2; i++)
        {
            Press(KeyCode.Menu);
            Press(KeyCode.End);
            Press(KeyCode.Enter);
        }
        // Down once; the second menu's last choice that can be made is again down.
        Assert.Equal(["two", "three", "one"], app._items);
        Assert.True(row("one").IsFocused);
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) => node.Children.SelectMany(Walk).Prepend(node);
}
