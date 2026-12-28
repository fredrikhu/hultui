using Aperture.Theme;
using HultUI.Core.Events;

namespace Aperture;

/// <summary>
/// What a build takes from the window's size. Nearly everything on screen follows the window
/// through layout, so a window dragged through its widths has nothing to build for most of them;
/// each step used to build the whole window, about 70 KB, to find that out.
///
/// <para>Each build notes what it read off the size: every card width it asked
/// <see cref="VisibleCards"/> about (the walk's columns, a shelf's pages), and a hero's box and
/// the artwork step that sizes its picture. A resize works the same out at the new size and builds
/// only when an answer changed. A new reader of the window's size belongs here, or a window that
/// stops at that size shows the last build's answer; WindowFitTests walks the views through the
/// widths against a full build.</para>
///
/// <para>The library's height needs no build: the rows a taller window brings in are made as they
/// come into view, and each asks for the next page (<see cref="GridRowFor"/>). What a build did
/// for a shorter one, a cursor kept on screen, is done without it.</para>
/// </summary>
public sealed partial class ApertureApp
{
    private float _fitWidth, _fitHeight;
    private bool _fitFullscreen;

    /// <summary>The card widths the last build asked <see cref="VisibleCards"/> about.</summary>
    private readonly List<float> _fitCardWidths = [];

    /// <summary>Whether the last build drew a hero, and the shape of its picture.</summary>
    private bool _fitHero;
    private double? _fitHeroAspect;

    /// <summary>The library grid's row height, when the last build built one.</summary>
    private float _fitGridStride;

    /// <summary>Whether the last build put the library's chips in a strip of their own, when it built
    /// the library's bar (<see cref="LibraryChipsInAStrip"/>).</summary>
    private bool? _fitLibraryStrip;

    /// <summary>How what lies over the film was laid out for the player's height, when the last build
    /// built the player (<see cref="FollowPlayerHeight"/>).</summary>
    private PlayerFit? _fitPlayer;

    private void StartWindowFit()
    {
        if (Halide.FitTo(_window.LayoutWidth)) ForgetWhatIsKept();
        _fitWidth = _window.LayoutWidth;
        _fitHeight = _window.LayoutHeight;
        _fitFullscreen = _window.IsFullscreen;
        _fitCardWidths.Clear();
        _fitHero = false;
        _fitHeroAspect = null;
        _fitGridStride = 0f;
        _fitLibraryStrip = null;
        _fitPlayer = null;
    }

    /// <summary>Whether a build at the window's size now would read anything else off it than the
    /// last build did.</summary>
    private bool WindowFitChanged()
    {
        float width = _window.LayoutWidth, height = _window.LayoutHeight;
        if (_window.IsFullscreen != _fitFullscreen) return true;
        // A phone's cards and margins are fitted to the width (Halide.FitTo), and its window takes
        // another width by a turn, a split screen or a font size, not by a drag.
        if (Halide.Phone && width != _fitWidth) return true;
        if (_fitLibraryStrip is bool strip && LibraryChipsInAStrip(width) != strip) return true;
        foreach (float cardWidth in _fitCardWidths)
            if (CardsAcross(cardWidth, width) != CardsAcross(cardWidth, _fitWidth)) return true;
        return _fitHero && (HeroHeightAt(height) != HeroHeightAt(_fitHeight)
            || HeroAsk(_fitHeroAspect, width, height) != HeroAsk(_fitHeroAspect, _fitWidth, _fitHeight));
    }

    // ── Over the film, in a low window ───────────────────────────────────

    /// <summary>The player's height as last laid out. Less than the window's on Android, whose status and
    /// navigation bars the player keeps clear of: 23 of the 180 units of a phone on its side.</summary>
    private float _playerHeight;
    private float PlayerHeight => _playerHeight > 0f ? _playerHeight : _window.LayoutHeight;

    /// <summary>The player was laid out at another height: a build follows if it would lay out what is
    /// over the film in another way. By the layout and not by the window's size, which the system's bars
    /// coming and going does not change.</summary>
    private void FollowPlayerHeight(LayoutChangedEvent e)
    {
        if (!e.SizeChanged) return;
        _playerHeight = e.Box.Height;
        if (_fitPlayer is { } fit && PlayerFitsIn(_playerHeight) != fit) MarkViewDirty();
    }

    /// <summary>What a height leaves room for over the film: whether the card for what is up
    /// next is the low one, and whether the title strip gives way to what is open over the bar.</summary>
    private readonly record struct PlayerFit(bool LowCard, bool TitleGivesWay);

    /// <summary>The title strip's height, except in a narrow window, where it is taller.</summary>
    private const float TitleStripHeight = 56f;

    /// <summary>The up-next card's height with its still or its buttons one over the other, and the low
    /// one's: two lines of text. The player's timing strip, as low as it gets, with the space under it.</summary>
    private const float UpNextCardHeight = 112f, LowUpNextCardHeight = 50f, LowTimingHeight = 86f;

    /// <summary>
    /// A phone on its side at a font size of 2.0 has a window 457 x 206 (a small phone, 390 x 180), and
    /// the player's bar takes 92 of it. The up-next card covered the title strip's buttons there, and
    /// the player's timing strip lay under them. Not in a narrow window, which is an upright phone's and
    /// has the height.
    /// </summary>
    private PlayerFit PlayerFitsIn(float height)
    {
        if (_videoPlayer is not { } player || Halide.Narrow) return default;
        float room = height - TitleStripHeight;
        if (_upNext is not null)
        {
            room -= UpNextCardBottom;
            return new PlayerFit(room < UpNextCardHeight, room < LowUpNextCardHeight);
        }
        if (SkipShows && room - UpNextCardBottom < SkipButtonHeight) return new PlayerFit(false, true);
        return new PlayerFit(false, player.IsTimingOpen && room - player.ControlsHeight < LowTimingHeight);
    }

    /// <summary>Where the up-next card's foot is: over the player's controls, which are two or three rows
    /// on a phone. The card lay on them.</summary>
    private float UpNextCardBottom => MathF.Max(Halide.S6 + Halide.S5, (_videoPlayer?.ControlsHeight ?? 0f) + Halide.S1);

    /// <summary>The phone's sizes moved: every part builds again, and every card kept from build to
    /// build is let go of, as it was made as wide as fitted before.</summary>
    private void ForgetWhatIsKept()
    {
        _parts.Invalidate();
        _homeShelfGroup.Invalidate();
        foreach (var shelf in _homeShelfParts.Values)
        {
            shelf.Cards.Clear();
            shelf.Extra.Clear();
        }
        foreach (var cards in _discoverCards.Values) cards.Clear();
        _downloadCards.Clear();
        _gridCards.Clear();
        _gridList.Current?.InvalidateRows();
        DropKeptPage();
    }

    /// <summary>What a build of the library does for a window that changed under the cursor.</summary>
    private void FollowWindowWithoutBuild()
    {
        if (_fitGridStride > 0f) RevealGridCursor(_cursorPerRow, _fitGridStride, always: true);
    }

    private static int CardsAcross(float cardWidth, float windowWidth)
    {
        float content = windowWidth - Halide.RailWidth - Halide.PageSide * 2;
        return Math.Max(1, (int)((content + Halide.PosterGap) / (cardWidth + Halide.PosterGap)));
    }
}
