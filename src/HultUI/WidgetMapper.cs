using HultUI.Core.Widgets;

namespace HultUI;

/// <summary>
/// Turns a widget's tree into the views Android shows (docs/design/WIDGETS.md §4): one small layout of
/// HultUI's per part, nested, with the calls to make on each. <c>HultUI.Platform.Android</c> replays the
/// result onto <c>RemoteViews</c>; this half has no Android in it, so the mapping is tested on the
/// desktop, as the TalkBack bridge's is.
/// </summary>
/// <remarks>
/// <para><b>Every container is emptied before it is filled</b> (<see cref="WidgetCall.Empty"/>, first). A
/// launcher that already shows a tree of the same layout keeps its views and replays the new tree's calls
/// on them: without it, the new children land under the old ones (the widgets spike, finding 1).</para>
/// <para><b>A call is made only where the part differs from its layout's default.</b> A part added to a
/// container is inflated afresh, so nothing of an earlier tree's survives in it.</para>
/// </remarks>
internal static class WidgetMapper
{
    /// <summary>The deepest nesting of rows, columns and stacks Android takes under HultUI's root, the
    /// top one counted (the spike: the tenth is refused with <c>Too many nested views</c>).</summary>
    internal const int MaxDepth = 9;

    /// <summary>The first Android level with a real check box (<c>setCompoundButtonChecked</c>) and a
    /// size map.</summary>
    internal const int CheckBoxLevel = 31;

    // Android's Gravity values.
    internal const int Start = 0x00800003, End = 0x00800005, CenterHorizontal = 0x01;
    internal const int Top = 0x30, Bottom = 0x50, CenterVertical = 0x10;

    /// <summary>The root HultUI puts every tree in: the widget's background (Android's
    /// <c>@android:id/background</c>, which the launcher clips to its corners from 12), its padding, and
    /// the app's top part.</summary>
    internal const string RootLayout = "hultui_widget_root";

    /// <summary>One child of an aligned stack: a cell as big as the stack, whose gravity places the child.
    /// A FrameLayout's children can't be placed from code, and a RelativeLayout's gravity moves them all
    /// as one group (seen on the emulator: a caption stayed at a poster's corner).</summary>
    internal const string StackCellLayout = "hultui_widget_stack_cell";

    /// <summary>The views for a tree, under HultUI's root.</summary>
    /// <param name="top">The content's tree for one size.</param>
    /// <param name="androidLevel">The device's API level: before 31 a check box is drawn.</param>
    /// <param name="widgetName">For messages: the content's type name.</param>
    /// <exception cref="ArgumentException">The tree nests deeper than <see cref="MaxDepth"/>.</exception>
    public static MappedView Map(WidgetNode top, int androidLevel, string widgetName = "the widget")
    {
        ArgumentNullException.ThrowIfNull(top);
        var mapper = new Walk(androidLevel, widgetName);
        return new MappedView(WidgetViewKind.Root, RootLayout, [WidgetCall.Empty.Instance], [mapper.Node(top, Parent.Root, 0, [])]);
    }

    /// <summary>
    /// The size whose tree shows in <paramref name="width"/> × <paramref name="height"/> dp, as Android 12's
    /// size map picks it: the largest by area that fits, or the smallest where none does. HultUI uses it
    /// before 12, for the portrait and landscape trees.
    /// </summary>
    public static WidgetSize Choose(IReadOnlyList<WidgetSize> sizes, float width, float height)
    {
        ArgumentOutOfRangeException.ThrowIfZero(sizes.Count);
        WidgetSize? best = null;
        foreach (var size in sizes)
            if (size.Width <= width + 0.5f && size.Height <= height + 0.5f && (best is not { } b || Area(size) > Area(b)))
                best = size;
        return best ?? sizes.MinBy(Area);
    }

    /// <summary>A content's sizes, checked: one to <see cref="WidgetContent.MaxSizes"/>, each positive
    /// and finite, none twice.</summary>
    /// <exception cref="ArgumentException">They break a rule; the message names the content.</exception>
    public static IReadOnlyList<WidgetSize> CheckSizes(IReadOnlyList<WidgetSize>? sizes, string widgetName)
    {
        if (sizes is null || sizes.Count is 0 or > WidgetContent.MaxSizes)
            throw new ArgumentException($"{widgetName} lists {sizes?.Count ?? 0} sizes; a widget has 1 to {WidgetContent.MaxSizes}.");
        for (int i = 0; i < sizes.Count; i++)
        {
            var s = sizes[i];
            if (!(float.IsFinite(s.Width) && float.IsFinite(s.Height) && s.Width > 0 && s.Height > 0))
                throw new ArgumentException($"{widgetName}'s size {i} is {s.Width} × {s.Height} dp; a size is above 0 both ways.");
            for (int j = 0; j < i; j++)
                if (sizes[j] == s) throw new ArgumentException($"{widgetName} lists {s.Width} × {s.Height} dp twice.");
        }
        return sizes;
    }

    /// <summary>
    /// The description of the drawn check box (before Android 12) whose action is <paramref name="name"/>
    /// with <paramref name="argument"/>, which says whether it is ticked; null where the tree has none.
    /// HultUI has the screen reader say it after a press on one: the update replaces the row the screen
    /// reader had focused, which then says nothing.
    /// </summary>
    public static string? DrawnCheckDescription(MappedView view, string name, string? argument)
    {
        ArgumentNullException.ThrowIfNull(view);
        foreach (var v in view.All())
        {
            if (v.Kind != WidgetViewKind.Check) continue;
            bool pressed = v.Calls.Any(c => c is WidgetCall.Click { CheckedAfter: not null, Action: { OpensApp: false } action }
                && action.Name == name && action.Argument == argument);
            if (pressed && v.Calls.OfType<WidgetCall.Description>().FirstOrDefault() is { } description) return description.Value;
        }
        return null;
    }

    private static float Area(WidgetSize s) => s.Width * s.Height;

    private enum Parent { Root, Column, Row, Stack }

    private sealed class Walk(int level, string widgetName)
    {
        public MappedView Node(WidgetNode node, Parent parent, int depth, string[] path)
        {
            var calls = new List<WidgetCall>();
            MappedView view = node switch
            {
                WidgetContainer c => Container(c, parent, depth, path, calls),
                WidgetText t => Text(t, calls),
                WidgetButton b => Leaf(WidgetViewKind.Button, "hultui_widget_button", calls, new WidgetCall.Text(b.Label), new WidgetCall.Click(b.Action, null)),
                WidgetCheck k => Check(k, calls),
                WidgetPicture p => Leaf(WidgetViewKind.Image, "hultui_widget_image_" + Lower(p.Size), calls, new WidgetCall.Image(p.Image, p.Size)),
                WidgetProgress g => Leaf(WidgetViewKind.Progress, parent == Parent.Row ? "hultui_widget_progress_row" : "hultui_widget_progress", calls,
                    new WidgetCall.Progress((int)Math.Round(g.Value * 100))),
                WidgetSpacer => Leaf(WidgetViewKind.Spacer, parent == Parent.Row ? "hultui_widget_spacer_row" : "hultui_widget_spacer_column", calls),
                _ => throw new ArgumentException($"{widgetName} has a part HultUI can't show: {node.GetType().Name}."),
            };
            // What every part takes, after its own calls.
            if (node.PaddingDp is { } padding) calls.Add(new WidgetCall.Padding(padding));
            if (node.BackgroundColor is { } background) calls.Add(new WidgetCall.Background(background));
            if (node.ContentDescription is { } description && !calls.Any(c => c is WidgetCall.Description))
                calls.Add(new WidgetCall.Description(description));
            // A button's and a check box's own action wins over a tap set on them.
            if (node.TapAction is { } tap && node is not (WidgetButton or WidgetCheck)) calls.Add(new WidgetCall.Click(tap, null));
            return view;
        }

        private MappedView Container(WidgetContainer c, Parent parent, int depth, string[] path, List<WidgetCall> calls)
        {
            depth++;
            path = [.. path, $"{c.Layout}"];
            if (depth > MaxDepth)
                throw new ArgumentException(
                    $"{widgetName} nests {depth} rows, columns and stacks at {string.Join(" > ", path)}; Android takes {MaxDepth}.");
            string kind = c.Layout switch
            {
                WidgetLayout.Column => "column",
                WidgetLayout.Row => "row",
                _ => "stack",
            };
            // The top part fills the widget; in a row a container takes its own width; elsewhere the
            // width it is given.
            string fit = parent switch
            {
                Parent.Root => "_fill",
                Parent.Row => "_wrap",
                _ => "",
            };
            calls.Add(WidgetCall.Empty.Instance);
            bool cells = c.Layout == WidgetLayout.Stack && c.Alignment != WidgetAlign.Start;
            if (c.Alignment != WidgetAlign.Start && !cells) calls.Add(new WidgetCall.Gravity(Gravity(c.Layout, c.Alignment)));
            var self = c.Layout switch
            {
                WidgetLayout.Column => Parent.Column,
                WidgetLayout.Row => Parent.Row,
                _ => Parent.Stack,
            };
            // An aligned stack puts each child in a cell as big as itself, whose gravity places it: a level
            // of nesting more.
            if (cells && depth + 1 > MaxDepth)
                throw new ArgumentException(
                    $"{widgetName} nests {depth + 1} rows, columns and stacks at {string.Join(" > ", path)} (an aligned stack counts twice); Android takes {MaxDepth}.");
            var children = new MappedView[c.Children.Count];
            for (int i = 0; i < children.Length; i++)
            {
                var child = Node(c.Children[i], self, cells ? depth + 1 : depth, [.. path[..^1], $"{path[^1]}[{i}]"]);
                children[i] = cells
                    ? new MappedView(WidgetViewKind.Container, StackCellLayout, [WidgetCall.Empty.Instance, new WidgetCall.Gravity(Gravity(c.Layout, c.Alignment))], [child])
                    : child;
            }
            return new MappedView(WidgetViewKind.Container, $"hultui_widget_{kind}{fit}", calls, children);
        }

        private static MappedView Text(WidgetText t, List<WidgetCall> calls)
        {
            calls.Add(new WidgetCall.Text(t.Text));
            if (t.Lines != 1) calls.Add(new WidgetCall.MaxLines(t.Lines));
            return new MappedView(WidgetViewKind.Text, $"hultui_widget_text_{Lower(t.TextStyle)}_{Lower(t.TextColor)}", calls, []);
        }

        private MappedView Check(WidgetCheck k, List<WidgetCall> calls)
        {
            calls.Add(new WidgetCall.Text(k.Label));
            if (level >= CheckBoxLevel)
            {
                // A CheckBox (layout-v31): the launcher flips it and adds the new state to the intent.
                calls.Add(new WidgetCall.Checked(k.IsChecked));
                calls.Add(new WidgetCall.CheckedChange(k.Action));
            }
            else
            {
                // A TextView with a drawn box: a tap carries the state it turns into.
                calls.Add(new WidgetCall.Box(k.IsChecked));
                calls.Add(new WidgetCall.Click(k.Action, !k.IsChecked));
                calls.Add(new WidgetCall.Description(k.ContentDescription ?? $"{k.Label}, {(k.IsChecked ? "ticked" : "not ticked")}"));
            }
            return new MappedView(WidgetViewKind.Check, "hultui_widget_check", calls, []);
        }

        private static MappedView Leaf(WidgetViewKind kind, string layout, List<WidgetCall> calls, params WidgetCall[] own)
        {
            calls.AddRange(own);
            return new MappedView(kind, layout, calls, []);
        }

        private static int Gravity(WidgetLayout layout, WidgetAlign align) => (layout, align) switch
        {
            (WidgetLayout.Column, WidgetAlign.Center) => CenterHorizontal,
            (WidgetLayout.Column, WidgetAlign.End) => End,
            (WidgetLayout.Column, _) => Start,
            (WidgetLayout.Row, WidgetAlign.Center) => CenterVertical,
            (WidgetLayout.Row, WidgetAlign.End) => Bottom,
            (WidgetLayout.Row, _) => Top,
            (_, WidgetAlign.Center) => CenterHorizontal | CenterVertical,
            (_, WidgetAlign.End) => End | Bottom,
            _ => Start | Top,
        };

        private static string Lower<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
    }
}

/// <summary>What a mapped view is, which says which of its layout's views the calls go to.</summary>
internal enum WidgetViewKind { Root, Container, Text, Button, Check, Image, Progress, Spacer }

/// <summary>One view of a mapped widget: the layout to inflate, the calls to make on its view, and the
/// children to add to it, in order.</summary>
internal sealed record MappedView(WidgetViewKind Kind, string Layout, IReadOnlyList<WidgetCall> Calls, IReadOnlyList<MappedView> Children)
{
    /// <summary>The deepest nesting of views under this one, this one counted.</summary>
    public int Depth => 1 + (Children.Count == 0 ? 0 : Children.Max(c => c.Depth));

    /// <summary>Every view, this one first, depth first.</summary>
    public IEnumerable<MappedView> All() => Children.SelectMany(c => c.All()).Prepend(this);
}

/// <summary>A call on a mapped view, as <c>RemoteViews</c> makes it.</summary>
internal abstract record WidgetCall
{
    private WidgetCall() { }

    /// <summary><c>removeAllViews</c>: a container, before its children are added.</summary>
    public sealed record Empty : WidgetCall
    {
        public static readonly Empty Instance = new();
    }

    /// <summary><c>setTextViewText</c>.</summary>
    public sealed record Text(string Value) : WidgetCall;

    /// <summary><c>setMaxLines</c>, where it isn't the layout's one line.</summary>
    public sealed record MaxLines(int Lines) : WidgetCall;

    /// <summary><c>setGravity</c> on a container, Android's value.</summary>
    public sealed record Gravity(int Value) : WidgetCall;

    /// <summary><c>setViewPadding</c>, in dp: Android turns it into pixels.</summary>
    public sealed record Padding(float Dp) : WidgetCall;

    /// <summary><c>setBackgroundResource</c> with the role's colour.</summary>
    public sealed record Background(WidgetColor Color) : WidgetCall;

    /// <summary><c>setContentDescription</c>.</summary>
    public sealed record Description(string Value) : WidgetCall;

    /// <summary><c>setOnClickPendingIntent</c>. <paramref name="CheckedAfter"/>: a drawn check box's state
    /// after the tap, before Android 12.</summary>
    public sealed record Click(WidgetAction Action, bool? CheckedAfter) : WidgetCall;

    /// <summary><c>setCompoundButtonChecked</c> (Android 12 and later).</summary>
    public sealed record Checked(bool Value) : WidgetCall;

    /// <summary><c>setOnCheckedChangeResponse</c> with a mutable intent Android adds the new state to
    /// (Android 12 and later).</summary>
    public sealed record CheckedChange(WidgetAction Action) : WidgetCall;

    /// <summary><c>setTextViewCompoundDrawables</c> with the drawn box, ticked or not (before Android 12).</summary>
    public sealed record Box(bool Ticked) : WidgetCall;

    /// <summary><c>setImageViewBitmap</c>, decoded once per update and scaled to the view's pixels.</summary>
    public sealed record Image(WidgetImage Source, WidgetImageSize Size) : WidgetCall;

    /// <summary><c>setProgressBar</c>, out of 100.</summary>
    public sealed record Progress(int Percent) : WidgetCall;
}
