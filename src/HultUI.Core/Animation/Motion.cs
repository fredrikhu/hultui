namespace HultUI.Core.Animation;

/// <summary>
/// How an element comes and goes: what <see cref="Elements.Element.Enter"/> and
/// <see cref="Elements.Element.Exit"/> take. <c>default</c> is none.
/// </summary>
public readonly record struct Motion
{
    private Motion(float seconds) => Seconds = seconds;

    /// <summary>How long it takes. 0 is no motion.</summary>
    public float Seconds { get; }

    /// <summary>Fades in or out over <paramref name="seconds"/>. 0 is no motion.</summary>
    public static Motion Fade(float seconds)
    {
        if (!(seconds >= 0f) || float.IsInfinity(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "A fade takes 0 seconds or more.");
        return new Motion(seconds);
    }

    internal bool IsNone => Seconds <= 0f;

    /// <summary>How the framework's own popups leave: as long as a dialog takes to fade in.</summary>
    internal static readonly Motion Popup = Fade(0.12f);
}
