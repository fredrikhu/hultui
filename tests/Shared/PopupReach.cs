using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Headless;

namespace HultUI.Testing;

/// <summary>How a popup's parts are looked for.</summary>
public enum By { Wheel, Finger, Keys }

/// <summary>
/// Whether every part of what is open in a window can be seen: inside the window as it stands, or after
/// scrolling, by the wheel, by a finger or by the keys alone. A part is a control, a text, a menu's
/// or a list's item, a calendar's day. One larger than the window counts when its first and its last
/// corner were each seen.
/// </summary>
internal sealed class PopupReach
{
    /// <summary>800 × 600 with text at 400 %, 1280 × 1024 at 400 % (WCAG 1.4.10), and 800 × 600 at 200 % (1.4.4).</summary>
    public static readonly (int Width, int Height)[] Windows = [(200, 120), (320, 256), (400, 300)];

    private sealed class Part
    {
        public required string Name;
        public bool Start, End;
        public Rect Last;
    }

    private readonly HeadlessSession _session;
    private readonly Func<IReadOnlyList<Element>> _roots;
    // By place in the tree: a list makes its rows again as they come back, and a rebuild may too.
    private readonly Dictionary<string, Part> _parts = [];
    private readonly SortedSet<string> _wrong = [];
    private readonly Size _window;
    private double _places;

    private PopupReach(HeadlessSession session, Func<IReadOnlyList<Element>>? roots)
    {
        _session = session;
        _roots = roots ?? (() => session.Window.OverlayContents);
        _window = new Size(session.Window.Window.LayoutWidth, session.Window.Window.LayoutHeight);
    }

    /// <summary>What was not seen, one a line; empty when everything was.</summary>
    /// <param name="roots">What to look at; null is every open overlay.</param>
    public static string Missing(HeadlessSession session, By by, Func<IReadOnlyList<Element>>? roots = null)
    {
        var reach = new PopupReach(session, roots);
        reach.Look();
        if (reach._parts.Count == 0) return "nothing is open";
        if (!reach.AllSeen)
            switch (by)
            {
                case By.Wheel: reach.ByWheel(); break;
                case By.Finger: reach.ByFinger(); break;
                default: reach.ByKeys(); break;
            }
        return string.Join('\n', reach._wrong.Concat(reach.Unseen()));
    }

    /// <summary>What is not whole in the window as it stands: for what does not scroll.</summary>
    public static string Outside(HeadlessSession session, Func<IReadOnlyList<Element>>? roots = null)
    {
        var reach = new PopupReach(session, roots);
        reach.Look();
        return reach._parts.Count == 0 ? "nothing is open" : string.Join('\n', reach._wrong.Concat(reach.Unseen()));
    }

    private bool AllSeen => _parts.Values.All(p => p.Start && p.End);

    private List<string> Unseen() => [.. _parts.Values.Where(p => !p.Start || !p.End)
        .Select(p => $"{p.Name}: {(p.Start ? "end" : p.End ? "start" : "all")} out of reach, last at {p.Last.X:0},{p.Last.Y:0} {p.Last.Width:0}x{p.Last.Height:0}")];

    // ── Moving ──

    private void ByWheel()
    {
        foreach (var at in Points())
            foreach (var (dx, dy) in new[] { (0f, -1f), (0f, 1f), (-1f, 0f), (1f, 0f) })
                Repeat(1, () => _session.Window.Wheel(at.X, at.Y, dx, dy));
    }

    private void ByFinger()
    {
        foreach (var at in Points())
            foreach (var (dx, dy) in new[] { (0f, -50f), (0f, 50f), (-50f, 0f), (50f, 0f) })
                Repeat(1, () => _session.Window.Swipe(at, new Point(at.X + dx, at.Y + dy), TimeSpan.FromMilliseconds(300), steps: 4));
    }

    private void ByKeys()
    {
        var visited = new HashSet<Element?>();
        do
        {
            foreach (var key in new[] { KeyCode.Down, KeyCode.Up, KeyCode.Right, KeyCode.Left, KeyCode.PageDown, KeyCode.PageUp })
                Repeat(12, () => _session.Window.PressKey(key));
            if (_roots().Count == 0) return;
            _session.Window.PressKey(KeyCode.Tab);
            _session.PumpFrames(2);
            Look();
        }
        while (!AllSeen && _roots().Count > 0 && visited.Add(_session.Window.Window.FocusedElement) && visited.Count < 20);
    }

    /// <summary>Until <paramref name="act"/> has moved nothing <paramref name="idle"/> times in a row,
    /// twice: what is round a list goes on when the list is at its end and a second has passed.</summary>
    private void Repeat(int idle, Action act)
    {
        for (int again = 0; again < 2 && !AllSeen; again++)
        {
            for (int i = 0, still = 0; i < 120 && still < idle && !AllSeen; i++)
            {
                double before = _places;
                act();
                _session.PumpFrame();
                Look();
                still = _places == before ? still + 1 : 0;
            }
            _session.PumpFrame(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Nine points inside what is open, away from its edges.</summary>
    private List<Point> Points()
    {
        var points = new List<Point>();
        foreach (var root in _roots())
        {
            var box = (root is DialogScrimElement ? root.Children[0] : root).WindowBorderBox.Intersect(new Rect(0, 0, _window.Width, _window.Height));
            foreach (float y in new[] { 0.5f, 0.2f, 0.85f })
                foreach (float x in new[] { 0.5f, 0.1f, 0.9f })
                    points.Add(new Point(box.X + box.Width * x, box.Y + box.Height * y));
        }
        return points;
    }

    // ── Looking ──

    private void Look()
    {
        _places = 0;
        var window = new Rect(0, 0, _window.Width, _window.Height);
        var roots = _roots();
        for (int i = 0; i < roots.Count; i++) Walk(roots[i], window, $"{i}");
    }

    private void Walk(Element element, Rect clip, string path)
    {
        var box = element.WindowBorderBox;
        var layout = element.Layout.AbsoluteBorderBox;
        Rect InWindow(Rect r) => new(r.X - layout.X + box.X, r.Y - layout.Y + box.Y, r.Width, r.Height);
        var content = InWindow(element.Layout.AbsoluteContentBox);

        if (element is CalendarElement calendar)
        {
            var first = calendar.DateAt(0, 0);
            for (int i = 0; i < 42; i++)
            {
                var cell = calendar.CellBox(first.AddDays(i));
                See(path, i, $"day {i + 1}", new Rect(content.X + cell.X, content.Y + cell.Y, cell.Width, cell.Height), clip);
            }
            var corner = calendar.CellBox(first);
            See(path, 42, "previous month", new Rect(content.X + corner.X, content.Y + 8, corner.Width, 20), clip);
            See(path, 43, "next month", new Rect(content.X + corner.X + 6 * corner.Width, content.Y + 8, corner.Width, 20), clip);
            return;
        }
        if (element is Core.Accessibility.IAccessibleItemSource { PublishesItemNodes: true } items)
        {
            var scrolled = element is ScrollViewElement view ? new Point(view.ScrollOffsetX, view.ScrollOffsetY) : default;
            for (int i = 0; i < items.ItemCount; i++)
            {
                var at = items.ItemRect(i) ?? (items.ItemBounds(i) is { } b ? new Rect(0, b.Top, content.Width, b.Height)
                    : new Rect(0, i * items.ItemHeight, content.Width, items.ItemHeight));
                See(path, i, $"item {items.GetItemLabel(i)}", new Rect(content.X + at.X - scrolled.X, content.Y + at.Y - scrolled.Y, at.Width, at.Height), Cut(clip, content));
            }
            return;
        }

        var children = element.Children;
        bool part = element.IsFocusable || (children.Count == 0 && element.GetType() != typeof(BoxElement)) || element.HasEventHandler<ClickEvent>();
        if (part && element is not (DialogScrimElement or TextElement { Content: "" }))
        {
            string name = $"{element.GetType().Name} '{element.AccessibleName ?? (element as TextElement)?.Content ?? FirstText(element)}'";
            See(path, -1, name, box, clip);
            // Squeezed, it draws its lines over what is under it.
            if (element is TextElement text && text.Layout.Height < text.ResolvedInherited.FontSize) _wrong.Add($"{name}: squeezed to {text.Layout.Height:0.#}");
        }

        for (int i = 1; i < children.Count; i++)
        {
            if (children[i].PositionRead.Type == PositionType.Absolute || children[i - 1].PositionRead.Type == PositionType.Absolute) continue;
            var both = children[i].Layout.AbsoluteBorderBox.Intersect(children[i - 1].Layout.AbsoluteBorderBox);
            if (both.Width > 1.5f && both.Height > 1.5f) _wrong.Add($"{FirstText(children[i])}: laid out over {FirstText(children[i - 1])}");
        }

        if (element is ScrollViewElement { ContentClip: { } seen }) clip = Cut(clip, InWindow(seen));
        else if (element is not ScrollViewElement && element.BoxRead is { OverflowX: Overflow.Hidden } or { OverflowY: Overflow.Hidden }) clip = Cut(clip, content);
        for (int i = 0; i < children.Count; i++)
        {
            int item = element is Core.Accessibility.IAccessibleItemSource list ? list.ItemOfRow(children[i]) : -1;
            Walk(children[i], clip, item >= 0 ? $"{path}/item {item}" : $"{path}/{i}");
        }
    }

    private static Rect Cut(Rect a, Rect b) => a.Intersect(b);

    private static string FirstText(Element element)
    {
        if (element is TextElement text) return text.Content;
        foreach (var child in element.Children)
            if (FirstText(child) is { Length: > 0 } found) return found;
        return "";
    }

    private void See(string path, int item, string name, Rect box, Rect clip)
    {
        if (item >= 0) path = $"{path}#{item}";
        if (!_parts.TryGetValue(path, out var part)) _parts[path] = part = new Part { Name = name };
        part.Last = box;
        _places += box.X * 31 + box.Y * 17 + (item + 2) * 0.01;
        if (box.Width <= 0 || box.Height <= 0) { part.Start = part.End = true; _wrong.Add($"{name}: no size"); return; }
        float inX = Math.Min(1f, box.Width / 2), inY = Math.Min(1f, box.Height / 2);
        part.Start |= In(box.X + inX, box.Y + inY);
        part.End |= In(box.Right - inX, box.Bottom - inY);

        bool In(float x, float y) => x >= clip.X - 0.1f && y >= clip.Y - 0.1f && x <= clip.Right + 0.1f && y <= clip.Bottom + 0.1f;
    }
}
