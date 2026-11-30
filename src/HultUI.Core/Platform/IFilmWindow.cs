namespace HultUI.Core.Platform;

/// <summary>
/// A platform window that acts on the film it shows (docs/design/TV-VIDEO.md §6 and §7): the display
/// kept awake while one plays, and on Android its frames paced for it. The window tells it; a video
/// that covers at least half of the window is the film, a smaller one a preview that changes nothing.
/// UI thread.
/// </summary>
internal interface IFilmWindow
{
    /// <summary>A film plays over most of the window at this rate, or none does any more (null).</summary>
    void FilmFrameRateChanged(double? framesPerSecond);

    /// <summary>A film is playing over most of the window (true): the display stays awake, though
    /// nobody touches anything. False: the system's own idle rules again.</summary>
    void KeepDisplayAwake(bool awake);
}
