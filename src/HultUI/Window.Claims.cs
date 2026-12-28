using HultUI.Core.Elements;
using HultUI.Core.Platform;

namespace HultUI;

// What an element asks of the window for as long as it is shown (IWindowClaimHost): the display at a film's
// frame rate, the display kept awake, and to hear when it leaves by an exit that unmounts nothing.
public sealed partial class Window
{
    /// <summary>
    /// The platform's hook for <see cref="SetContentFrameRate"/>: the frame rate of the video a window
    /// shows over most of itself, null when none does. On Android <c>HultUIActivity</c> sets it and
    /// matches the display to the rate (a TV's mode, a phone's seamless rate); elsewhere nothing
    /// listens. docs/design/TV-VIDEO.md §5.
    /// </summary>
    internal static Action<double?>? ContentFrameRateChanged { get; set; }

    private Element? _contentRateOwner;
    private double? _contentRate;

    /// <summary>The frame rate this window last asked the platform to match, for the tests.</summary>
    internal double? ContentFrameRate => _contentRate;

    /// <summary>
    /// A video this window shows over most of itself plays at <paramref name="framesPerSecond"/>, or no
    /// longer (null). The last video to say a rate is the one matched; a null from any other is
    /// ignored, so a second, small player going away leaves the film's rate alone. A video that leaves
    /// by an exit that unmounts nothing is told (<see cref="ReleaseClaimsOfElementsNotShown"/>).
    /// </summary>
    internal void SetContentFrameRate(Element owner, double? framesPerSecond)
    {
        if (framesPerSecond is null)
        {
            if (!ReferenceEquals(owner, _contentRateOwner)) return;
            _contentRateOwner = null;
        }
        else _contentRateOwner = owner;
        if (_contentRate == framesPerSecond) return;
        _contentRate = framesPerSecond;
        ContentFrameRateChanged?.Invoke(framesPerSecond);
        (PlatformWindow as IFilmWindow)?.FilmFrameRateChanged(framesPerSecond);
    }

    private readonly HashSet<Element> _awakeOwners = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether a video asked this window to keep the display awake, for the tests.</summary>
    internal bool KeepsDisplayAwake => _awakeOwners.Count > 0;

    /// <summary>
    /// A film plays over most of this window (<paramref name="awake"/> true), or <paramref name="owner"/>
    /// no longer plays one. While any does, the platform keeps the display awake; once none does, the
    /// system's idle rules apply again, so a TV sleeps over a paused film and an editor lets the monitor
    /// sleep. docs/design/TV-VIDEO.md §7.
    /// </summary>
    internal void SetKeepsDisplayAwake(Element owner, bool awake)
    {
        bool before = _awakeOwners.Count > 0;
        if (awake) _awakeOwners.Add(owner);
        else _awakeOwners.Remove(owner);
        bool after = _awakeOwners.Count > 0;
        if (after != before) (PlatformWindow as IFilmWindow)?.KeepDisplayAwake(after);
    }

    /// <summary>The elements to tell when they leave the window by an exit that unmounts nothing
    /// (<see cref="IWindowClaimHost.TellWhenGone"/>): a combo box with a completion pending, a spinner
    /// or an indeterminate progress bar while it turns.</summary>
    private readonly HashSet<Element> _goneWatchers = new(ReferenceEqualityComparer.Instance);

    void IWindowClaimHost.TellWhenGone(Element owner, bool tell)
    {
        if (tell) _goneWatchers.Add(owner);
        else _goneWatchers.Remove(owner);
    }

    /// <summary>
    /// The elements that asked for a film's frame rate or the display kept awake, or to hear of their
    /// going, and are no longer shown, after an exit that unmounts nothing (<see cref="SetRoot"/>, an
    /// overlay's close): each is told (<see cref="IWindowClaimant.LeftWindow"/>), and what it did not
    /// take back goes. Held, such a video kept its whole tree, its player and the player's GPU renderer
    /// for the window's life, a TV at the film's rate and its display awake. Nothing when nothing asked.
    /// </summary>
    private void ReleaseClaimsOfElementsNotShown()
    {
        if (_goneWatchers.Count > 0)
        {
            List<Element>? left = null;
            foreach (var owner in _goneWatchers)
                if (!IsShownInWindow(owner)) (left ??= new()).Add(owner);
            if (left is not null)
                foreach (var owner in left)
                    if (_goneWatchers.Remove(owner)) (owner as IWindowClaimant)?.LeftWindow();
        }
        if (_contentRateOwner is { } rateOwner && !IsShownInWindow(rateOwner))
        {
            (rateOwner as IWindowClaimant)?.LeftWindow();
            SetContentFrameRate(rateOwner, null);
        }
        if (_awakeOwners.Count == 0) return;
        List<Element>? gone = null;
        foreach (var owner in _awakeOwners)
            if (!IsShownInWindow(owner)) (gone ??= new()).Add(owner);
        if (gone is null) return;
        foreach (var owner in gone)
        {
            (owner as IWindowClaimant)?.LeftWindow();
            SetKeepsDisplayAwake(owner, false);
        }
    }
}
