using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// What a busy mark (<see cref="SpinnerElement"/>, an indeterminate <see cref="ProgressBarElement"/>, a
/// <see cref="ComboBoxElement"/> waiting for completions) does for a user who asked for less motion
/// (<see cref="Animation.Animate.ReducedMotion"/>): it stands still and fades slowly down and up. One that
/// only stood still would look stuck.
/// </summary>
internal static class BusyPulse
{
    /// <summary>One time down and up. Well under the three flashes a second of WCAG 2.3.1.</summary>
    internal const float Seconds = 2f;

    /// <summary><paramref name="color"/> at <paramref name="phase"/>, 0 to 1 of the way: whole at both ends.</summary>
    internal static Color At(float phase, Color color) =>
        color with { A = (byte)Math.Round(color.A * (0.7f + 0.3f * MathF.Cos(2f * MathF.PI * phase))) };
}
