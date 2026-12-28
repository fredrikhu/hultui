using HultUI.Core.Animation;
using HultUI.Core.Primitives;
using HultUI.Diagrams.Layout;

namespace HultUI.Diagrams;

// Drilling down (DIAGRAMS.md §7): the app shows a container's contents as a view of its own and
// says so with the path it has drilled along. Going in, the camera zooms onto the container, the
// picture fades out and the new view, placed afresh, fades in. Going back up, the level the user
// left comes back as they left it (its placement and camera), zoomed onto the container they came
// out of, and the camera moves out to where it was. One picture at a time: it fades through rather
// than cross-fading two. Reduced motion is asked first (Jumps), so the tweens are essential.
public sealed partial class DiagramSurfaceElement
{
    /// <summary>How long each half of the fade between levels takes, in seconds (§7: about 150 ms for both).</summary>
    private const float DrillFade = 0.075f;

    private IReadOnlyList<string> _drillPath = [];
    private IReadOnlyList<string> _shownPath = [];
    private Drill? _drill;
    private DiagramView? _pendingView;
    private readonly Dictionary<string, Level> _levels = new(StringComparer.Ordinal);
    private Level? _restore;

    private enum DrillWay { In, Out, Jump }

    private enum DrillPhase { Zooming, FadingOut, Placing, FadingIn, ZoomingOut }

    private sealed class Drill(DrillWay way, string? through, IReadOnlyList<string> path)
    {
        public DrillWay Way { get; } = way;

        /// <summary>The container gone into, or come out of.</summary>
        public string? Through { get; } = through;

        public IReadOnlyList<string> Path { get; } = path;

        public DrillPhase Phase { get; set; }

        public TweenHandle Tween { get; set; }
    }

    /// <summary>What a level looked like when the user drilled out of it.</summary>
    private sealed record Level(DiagramView View, DiagramLayout Layout, Dictionary<string, Size> Nodes, Dictionary<string, Size> Titles,
        float Scale, Point Offset);

    /// <summary>
    /// The containers (or nodes standing for them) the app has drilled into, outermost first: the
    /// view is what it shows inside the last. One more than before zooms in on it; fewer zooms back
    /// out to the level the user left; any other change fades from one to the other.
    /// </summary>
    public DiagramSurfaceElement DrillPath(IReadOnlyList<string> path)
    {
        _drillPath = path ?? [];
        return this;
    }

    /// <summary>The drill path the picture shows: the one given, once the move to it is over.</summary>
    public IReadOnlyList<string> ShownPath => _shownPath;

    /// <summary>Whether the picture is moving between levels.</summary>
    public bool IsDrilling => _drill is not null;

    /// <summary>A patch brought <paramref name="view"/> with <paramref name="path"/>: true when it is
    /// the drill's to show (now or when the move gets there), false to show it now.</summary>
    private bool TakeDrill(IReadOnlyList<string> path, DiagramView view)
    {
        if (_drill is { } running)
        {
            if (SamePath(path, running.Path))
            {
                if (running.Phase < DrillPhase.Placing) _pendingView = view;
                else return false;
                return true;
            }
            EndDrill();
        }
        if (SamePath(path, _shownPath)) return false;
        BeginDrill(path, view);
        return true;
    }

    private void BeginDrill(IReadOnlyList<string> path, DiagramView view)
    {
        var old = _shownPath;
        DrillWay way;
        string? through;
        if (path.Count == old.Count + 1 && Starts(path, old)) (way, through) = (DrillWay.In, path[^1]);
        else if (path.Count < old.Count && Starts(old, path)) (way, through) = (DrillWay.Out, old[path.Count]);
        else (way, through) = (DrillWay.Jump, null);

        // What the user leaves, to come back to.
        if (_placedView is { } shown && _layout is { } placed && _placedNodeSizes is { } nodes && _placedTitleSizes is { } titles)
            _levels[LevelKey(old)] = new Level(shown, placed, nodes, titles, Camera.Scale, Camera.Offset);
        _restore = way == DrillWay.Jump || !_levels.TryGetValue(LevelKey(path), out var level) ? null : level;
        _pendingView = view;
        var drill = new Drill(way, through, path);
        _drill = drill;
        FinishMove();

        if (Jumps || !IsMounted || _layout is null)
        {
            Swap();
            return;
        }
        if (way == DrillWay.In && ItemBox(_layout, through!) is { } box)
        {
            drill.Phase = DrillPhase.Zooming;
            Camera.ZoomTo(new Rect(box.X + Margin, box.Y + Margin, box.Width, box.Height), padding: 24, animate: true);
            drill.Tween = Animate.Value(0f, 1f, _ => { }).Duration(Camera.Duration).OnComplete(() => FadeOut(drill)).Essential().Start();
        }
        else FadeOut(drill);
    }

    private void FadeOut(Drill drill)
    {
        if (!ReferenceEquals(drill, _drill)) return;
        drill.Phase = DrillPhase.FadingOut;
        float from = _content.Opacity;
        drill.Tween = Animate.Value(from, 0f, v => _content.Opacity = v).Duration(DrillFade * from).OnComplete(() =>
        {
            if (ReferenceEquals(drill, _drill)) Swap();
        }).Essential().Start();
    }

    /// <summary>Puts the new level's view in, at once: the old level's elements go, the new one is
    /// measured and placed (or, coming back, given the placement it had), with nothing moving.</summary>
    private void Swap()
    {
        if (_drill is not { } drill) return;
        drill.Phase = DrillPhase.Placing;
        _shownPath = drill.Path;
        _placedView = null;
        _layout = null;
        _routes = null;
        _shownEdges = null;
        _index = null;
        _fitted = true;   // the drill sets the camera
        _hoverNode = null;
        _hoverEdge = null;
        _described = null;
        if (_pendingView is { } view) _view = view;
        _pendingView = null;
        if (_assembled) Sync();
    }

    /// <summary>The level placed in a swap may be the one the user left: the same view at the same
    /// sizes keeps the placement it had.</summary>
    private DiagramLayout? Restored(DiagramView view)
    {
        if (_restore is not { } r || !view.SameShape(r.View)) return null;
        if (!SameSizes(r.Nodes, _placedNodeSizes) || !SameSizes(r.Titles, _placedTitleSizes)) return null;
        return r.Layout;
    }

    private static bool SameSizes(Dictionary<string, Size> a, Dictionary<string, Size>? b)
    {
        if (b is null || a.Count != b.Count) return false;
        foreach (var (k, s) in a)
            if (!b.TryGetValue(k, out var t) || MathF.Abs(s.Width - t.Width) > 0.01f || MathF.Abs(s.Height - t.Height) > 0.01f) return false;
        return true;
    }

    /// <summary>The swapped-in level is placed: the camera goes where the drill has it, and the
    /// picture fades in.</summary>
    private void DrillPlaced(DiagramLayout layout)
    {
        if (_drill is not { Phase: DrillPhase.Placing } drill) return;
        var restore = _restore;
        _restore = null;
        bool back = drill.Way == DrillWay.Out;
        if (back && drill.Through is { } from && ItemBox(layout, from) is { } box)
            Camera.ZoomTo(new Rect(box.X + Margin, box.Y + Margin, box.Width, box.Height), padding: 24, animate: false);
        else if (restore is not null) Camera.Set(restore.Scale, restore.Offset);
        else Camera.Fit();

        if (Jumps || !IsMounted)
        {
            if (back) ZoomBack(restore, animate: false);
            _content.Opacity = 1;
            _drill = null;
            return;
        }
        drill.Phase = DrillPhase.FadingIn;
        drill.Tween = Animate.Value(_content.Opacity, 1f, v => _content.Opacity = v).Duration(DrillFade).OnComplete(() =>
        {
            if (!ReferenceEquals(drill, _drill)) return;
            if (back)
            {
                drill.Phase = DrillPhase.ZoomingOut;
                ZoomBack(restore, animate: true);
            }
            _drill = null;
        }).Essential().Start();
    }

    /// <summary>Back to where the camera was on the level the user left, or the whole of it.</summary>
    private void ZoomBack(Level? restore, bool animate)
    {
        if (restore is not null) Camera.Set(restore.Scale, restore.Offset, animate);
        else Camera.Fit(animate: animate);
    }

    /// <summary>Ends a drill where it is: the new level shown, the camera where it goes.</summary>
    private void EndDrill()
    {
        if (_drill is not { } drill) return;
        drill.Tween.Cancel();
        if (drill.Phase < DrillPhase.Placing)
        {
            _content.Opacity = 1;
            Swap();
        }
        _content.Opacity = 1;
        _drill = null;
    }

    private static Rect? ItemBox(DiagramLayout layout, string id) =>
        layout.Containers.TryGetValue(id, out var c) ? c : layout.Nodes.TryGetValue(id, out var n) ? n : null;

    private static bool Starts(IReadOnlyList<string> path, IReadOnlyList<string> prefix)
    {
        if (prefix.Count > path.Count) return false;
        for (int i = 0; i < prefix.Count; i++)
            if (!string.Equals(path[i], prefix[i], StringComparison.Ordinal)) return false;
        return true;
    }

    private static bool SamePath(IReadOnlyList<string> a, IReadOnlyList<string> b) => a.Count == b.Count && Starts(a, b);

    private static string LevelKey(IReadOnlyList<string> path) => string.Join('\u001f', path);
}
