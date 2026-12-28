namespace HultUI.Core.Platform;

/// <summary>
/// How much larger than the OS scale a window draws: the app's own zoom
/// (<see cref="IPlatformWindow.UserScale"/>) times the desktop's text size
/// (<see cref="IPlatformWindow.TextScale"/>).
/// </summary>
internal static class WindowZoom
{
    /// <summary>Below the first the chrome stops being clickable; above the second a normal window
    /// holds almost nothing.</summary>
    public const float Min = 0.5f, Max = 3f;

    /// <summary>The two together, within the bounds each has alone.</summary>
    public static float Of(float userScale, float textScale) => Math.Clamp(userScale * textScale, Min, Max);
}
