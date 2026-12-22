using System.Globalization;
using HultUI.Core.Localization;

namespace HultUI.Media;

/// <summary>
/// The text <see cref="VideoPlayer"/> shows and says. English here; a translation derives from this,
/// overrides what it translates and is handed to <see cref="Strings.Use"/> beside the one for
/// <see cref="HultUIStrings"/>: <c>Strings.Use(new Svenska(), new MediaSvenska())</c>.
/// See docs/LOCALIZATION.md.
/// </summary>
public class MediaStrings : StringTable
{
    private static MediaStrings s_current = new();

    /// <summary>The table in use. Read it each time the text is shown, not once: the app may change it
    /// while it runs.</summary>
    public static MediaStrings Current => Volatile.Read(ref s_current);

    /// <inheritdoc/>
    protected internal sealed override void Install() => Volatile.Write(ref s_current, this);

    // ── The bar's buttons and sliders: their names, spoken and in tooltips ──

    /// <summary>Spoken name of the whole player.</summary>
    public virtual string Player => "Video player";
    /// <summary>The button while the media is paused, and what the keyboard's play key does.</summary>
    public virtual string Play => "Play";
    /// <summary>The button while the media plays, and what the keyboard's pause key does.</summary>
    public virtual string Pause => "Pause";
    /// <summary>The button that goes back by <see cref="VideoPlayer.JumpStep"/>.</summary>
    public virtual string BackBy(double seconds) => $"Back {seconds:0} s";
    /// <summary>The button that goes forward by <see cref="VideoPlayer.JumpStep"/>.</summary>
    public virtual string ForwardBy(double seconds) => $"Forward {seconds:0} s";
    /// <summary>The slider along the media.</summary>
    public virtual string Seek => "Seek";
    /// <summary>In place of the length when the media has none.</summary>
    public virtual string Live => "LIVE";
    /// <summary>The button that silences the sound, and what its key does.</summary>
    public virtual string Mute => "Mute";
    /// <summary>The same button while the sound is off.</summary>
    public virtual string Unmute => "Unmute";
    /// <summary>The slider beside it.</summary>
    public virtual string Volume => "Volume";
    /// <summary>The button whose menu has the speeds.</summary>
    public virtual string PlaybackSpeed => "Playback speed";
    /// <summary>The button whose menu has the subtitles.</summary>
    public virtual string Subtitles => "Subtitles";
    /// <summary>What that button shows.</summary>
    public virtual string SubtitlesLetters => "CC";
    /// <summary>The first item of the subtitle menu.</summary>
    public virtual string SubtitlesOff => "Off";
    /// <summary>The button whose menu has the sound tracks: what it shows, and its name.</summary>
    public virtual string Audio => "Audio";
    /// <summary>The button, and what its key does.</summary>
    public virtual string FullScreen => "Full screen";
    /// <summary>The same button in full screen.</summary>
    public virtual string ExitFullScreen => "Exit full screen";
    /// <summary>Spoken name of the still over the slider along the media.</summary>
    public virtual string Preview => "Preview";

    // ── Over the picture: shown and spoken ──

    /// <summary>The media could not be played. <paramref name="reason"/> is the decoder's own text, in
    /// English for the most part.</summary>
    public virtual string CannotPlay(string reason) => $"Cannot play: {reason}";
    /// <summary>Spoken once playback has waited a second for data.</summary>
    public virtual string Buffering => "Buffering";
    /// <summary>Shown while playback waits for data; <paramref name="fraction"/> of it, 0 to 1, is there.</summary>
    public virtual string BufferingAt(double fraction) => $"Buffering… {(int)(fraction * 100)}%";
    /// <summary>Shown until the media is open.</summary>
    public virtual string Opening => "Opening…";

    // ── The tracks in the menus ──

    /// <summary>A track the file says nothing of.</summary>
    public virtual string Track(int id) => $"Track {id}";
    /// <summary>
    /// The language of a track, or of a file of subtitles, by its English name ("Swedish") and by the
    /// code the media has for it ("sv", "swe").
    /// </summary>
    public virtual string TrackLanguage(string english, string code) => english;

    // ── Subtitle timing and sound sync ──

    /// <summary>The subtitle menu's item that opens the timing.</summary>
    public virtual string SubtitleTimingItem => "Timing…";
    /// <summary>The audio menu's item that opens the sync.</summary>
    public virtual string SoundSyncItem => "Sync…";
    /// <summary>The strip's title, and its slider's name.</summary>
    public virtual string SubtitleTiming => "Subtitle timing";
    /// <summary>The strip's title, and its slider's name.</summary>
    public virtual string SoundSync => "Sound sync";
    /// <summary>The slider's left end.</summary>
    public virtual string Earlier => "Earlier";
    /// <summary>The slider's right end.</summary>
    public virtual string Later => "Later";
    /// <summary>What to do about the usual trouble with subtitles.</summary>
    public virtual string SubtitleTimingHint => "Words show before they are said? Move toward Later.";
    /// <summary>What to do about the usual trouble with sound.</summary>
    public virtual string SoundSyncHint => "Hear voices before lips move? Move toward Later.";
    /// <summary>The button that takes the offset away.</summary>
    public virtual string Reset => "Reset";
    /// <summary>That button's spoken name.</summary>
    public virtual string ResetToInSync => "Reset to in sync";
    /// <summary>No offset: shown and spoken.</summary>
    public virtual string InSync => "In sync";
    /// <summary>Shown and spoken: how much later than in the file the subtitles show.</summary>
    public virtual string SubtitlesLater(double seconds) => $"Subtitles show {LaterBy(seconds)}";
    /// <summary>Shown and spoken: how much earlier than in the file the subtitles show.</summary>
    public virtual string SubtitlesEarlier(double seconds) => $"Subtitles show {EarlierBy(seconds)}";
    /// <summary>Shown and spoken: how much later than in the file the sound plays.</summary>
    public virtual string SoundLater(double seconds) => $"Sound plays {LaterBy(seconds)}";
    /// <summary>Shown and spoken: how much earlier than in the file the sound plays.</summary>
    public virtual string SoundEarlier(double seconds) => $"Sound plays {EarlierBy(seconds)}";
    /// <summary>The offset beside the menu's item.</summary>
    public virtual string LaterBy(double seconds) => $"{Offset(seconds)} s later";
    /// <summary>The offset beside the menu's item.</summary>
    public virtual string EarlierBy(double seconds) => $"{Offset(seconds)} s earlier";

    private static string Offset(double seconds) => seconds.ToString("0.0#", CultureInfo.InvariantCulture);

    // ── What the player's keys do (VideoPlayer.Shortcuts), for a list of keys in an app ──

    /// <summary>What Space does.</summary>
    public virtual string PlayOrPause => "Play or pause";
    /// <summary>What Left does.</summary>
    public virtual string BackALittle => "Back a little";
    /// <summary>What Right does.</summary>
    public virtual string ForwardALittle => "Forward a little";
    /// <summary>What J does.</summary>
    public virtual string JumpBack => "Jump back";
    /// <summary>What L does.</summary>
    public virtual string JumpForward => "Jump forward";
    /// <summary>What Up does.</summary>
    public virtual string Louder => "Louder";
    /// <summary>What Down does.</summary>
    public virtual string Quieter => "Quieter";
    /// <summary>What G does.</summary>
    public virtual string SubtitlesEarlierKey => "Subtitles earlier";
    /// <summary>What H does.</summary>
    public virtual string SubtitlesLaterKey => "Subtitles later";
    /// <summary>What Home does.</summary>
    public virtual string ToTheStart => "To the start";
    /// <summary>What End does.</summary>
    public virtual string ToTheEnd => "To the end";
    /// <summary>What the digits do.</summary>
    public virtual string ToThatTenth => "To that tenth of the media";
}
