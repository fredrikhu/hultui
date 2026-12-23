using HultUI.Core.Events;
using HultUI.Core.Threading;

namespace HultUI.Core.Animation;

public static class AnimationManager
{
    // The tweens of the application running now (see AnimationSet): the fields below are its,
    // swapped by Use when headless sessions run side by side.
    private static AnimationSet _set = new();
    private static List<ITween> _active = _set.Active;
    private static List<ITween> _pendingAdd = _set.PendingAdd;
    private static bool _ticking;

    public static bool HasActiveAnimations => _active.Count > 0 || _pendingAdd.Count > 0;

    // Whether a tween was added since the last step (or during it): it has its first step to take.
    private static bool _freshAdded;

    /// <summary>Whether tweens jump to their end (<see cref="Animate.ReducedMotion"/>); set by the
    /// application, whose tweens these are.</summary>
    internal static bool ReducedMotion => _set.ReducedMotion;

    /// <summary>Whether the completion of a tween that jumped is running.</summary>
    internal static bool CompletingJump { get; set; }

    /// <summary>Whether a tween has not had its first step yet: the frame loop steps it with the
    /// next frame it may draw, whatever else it waits for.</summary>
    internal static bool HasFreshTweens => _freshAdded || _pendingAdd.Count > 0;

    /// <summary>
    /// Seconds from the last step until a step can next change anything, the earliest of every
    /// active tween's: 0 when one is running or has not had its first step, what is left of the
    /// shortest delay when they all wait one out (a toast's hold, a tooltip's show delay, a
    /// player's auto-hide), and <see cref="float.PositiveInfinity"/> with none. The frame loop
    /// steps again then, and not every frame interval in between.
    /// </summary>
    internal static float NextChangeIn
    {
        get
        {
            if (_pendingAdd.Count > 0) return 0f;
            float soonest = float.PositiveInfinity;
            for (int i = 0; i < _active.Count; i++)
            {
                var tween = _active[i];
                if (tween.IsComplete) continue;
                float next = tween.NextChangeIn;
                if (next <= 0f) return 0f;
                if (next < soonest) soonest = next;
            }
            return soonest;
        }
    }

    internal static void Add(ITween tween)
    {
        if (_ticking)
            _pendingAdd.Add(tween);
        else
            _active.Add(tween);
        _freshAdded = true;
        // A tween started inside the frame loop's wait (an OLE drop, a WebView2 event) has its
        // first step due now, and nothing else may wake the loop for it.
        UIThread.WakeIfParked();
    }

    internal static void Remove(ITween tween)
    {
        tween.Cancel();
    }

    /// <summary>
    /// Cancels and drops every active and pending tween. Animation state is
    /// process-global; headless test sessions call this on teardown so tweens
    /// started in one test can never tick into the next.
    /// </summary>
    internal static void Reset()
    {
        foreach (var tween in _active) tween.Cancel();
        foreach (var tween in _pendingAdd) tween.Cancel();
        _active.Clear();
        _pendingAdd.Clear();
        _ticking = false;
        _freshAdded = false;
        _set.ReducedMotion = false;
    }

    /// <summary>The set the static state belongs to now: the one application's, in a process
    /// with one.</summary>
    internal static AnimationSet CurrentSet => _set;

    /// <summary>
    /// Makes <paramref name="set"/> the one Add, Tick and the frame loop's questions work on,
    /// keeping the current one's state in it; returns the set it replaced. Headless sessions that
    /// run side by side each own a set, so one session's frames neither step nor reset the
    /// other's tweens. Never called with one application.
    /// </summary>
    internal static AnimationSet Use(AnimationSet set)
    {
        var previous = _set;
        if (set == previous) return previous;
        previous.Ticking = _ticking;
        previous.FreshAdded = _freshAdded;
        _set = set;
        _active = set.Active;
        _pendingAdd = set.PendingAdd;
        _ticking = set.Ticking;
        _freshAdded = set.FreshAdded;
        return previous;
    }

    /// <summary><see cref="Reset()"/> for one set, current or not.</summary>
    internal static void Reset(AnimationSet set)
    {
        var previous = Use(set);
        Reset();
        Use(previous);
    }

    /// <summary>Steps every active tween by <paramref name="deltaSeconds"/>, one that has not
    /// been stepped yet included.</summary>
    public static void Tick(float deltaSeconds) => Step(deltaSeconds, deltaSeconds, delaysFromZero: false);

    /// <summary>
    /// The frame loop's step: every active tween by <paramref name="deltaSeconds"/>, the time
    /// since the loop's last step, and one that has not been stepped yet by that time but at
    /// most <paramref name="firstStepBound"/>, one display interval. The loop waits for its next
    /// deadline, which can be minutes away, so a tween started after it was idle (a hover
    /// transition, by the pointer) is not stepped by all of that and does not jump to its end;
    /// and its first frame shows an interval of it, not its start value again. Its frames
    /// come at most an interval off its start. One that starts with a delay (a timer) starts
    /// its clock at its first step instead: nothing is drawn while it waits, and stepped by an
    /// interval it would end up to an interval early. A host or a test that steps by the time
    /// since the last step, a tween's start included, uses <see cref="Tick(float)"/>.
    /// </summary>
    internal static void Tick(float deltaSeconds, float firstStepBound) =>
        Step(deltaSeconds, Math.Min(deltaSeconds, firstStepBound), delaysFromZero: true);

    private static void Step(float deltaSeconds, float firstStepSeconds, bool delaysFromZero)
    {
        _freshAdded = false;
        if (_active.Count == 0 && _pendingAdd.Count == 0)
            return;

        if (_pendingAdd.Count > 0)
        {
            _active.AddRange(_pendingAdd);
            _pendingAdd.Clear();
        }

        _ticking = true;
        for (int i = 0; i < _active.Count; i++)
        {
            var tween = _active[i];
            try
            {
                tween.Tick(tween.Started ? deltaSeconds
                    : delaysFromZero && tween.Delay > 0f ? 0f
                    : firstStepSeconds);
            }
            catch (Exception e) when (UnhandledExceptions.Catches(e))
            {
                // Over: it would throw again at every step.
                tween.Cancel();
                if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.Animation)) throw;
            }
        }
        _ticking = false;

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i].IsComplete)
                _active.RemoveAt(i);
        }

        // Added by a tween's step (a completion that chains the next): first steps to come, which
        // Add has marked (_freshAdded).
        if (_pendingAdd.Count > 0)
        {
            _active.AddRange(_pendingAdd);
            _pendingAdd.Clear();
        }
    }
}

/// <summary>One application's tweens and step state, while another application's are current
/// (<see cref="AnimationManager.Use"/>).</summary>
internal sealed class AnimationSet
{
    internal readonly List<ITween> Active = [];
    internal readonly List<ITween> PendingAdd = [];
    internal bool Ticking, FreshAdded;
    /// <summary>What the application's desktop says (<c>Application.DesktopReducedMotion</c>).</summary>
    internal bool ReducedMotion;
}
