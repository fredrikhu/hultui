namespace HultUI.Platform.SDL3;

/// <summary>
/// Which display <c>HULTUI_WINDOW_DISPLAY</c> names, kept apart from the SDL calls that list
/// the displays so it can be tested without any. <see cref="SDL3Window"/> lists them and
/// creates the window centred on the answer.
/// </summary>
internal static class WindowDisplayChoice
{
    /// <summary>One display as SDL lists it: its id and the left edge of its bounds.</summary>
    internal readonly record struct Display(uint Id, int Left);

    /// <summary>
    /// The display <paramref name="value"/> names, or null to leave the choice to SDL.
    /// <c>left</c> and <c>right</c> (any case) are the displays furthest that way, <c>primary</c>
    /// the primary one, and a number is an index into SDL's list, from 0. Anything else, or a
    /// number past the end of the list, is null.
    /// </summary>
    /// <param name="displays">The displays in SDL's order.</param>
    internal static uint? Pick(string? value, IReadOnlyList<Display> displays, uint primary)
    {
        if (string.IsNullOrWhiteSpace(value) || displays.Count == 0) return null;
        switch (value.Trim().ToLowerInvariant())
        {
            case "primary":
                return primary;
            case "left":
            {
                var best = displays[0];
                foreach (var d in displays) if (d.Left < best.Left) best = d;
                return best.Id;
            }
            case "right":
            {
                var best = displays[0];
                foreach (var d in displays) if (d.Left > best.Left) best = d;
                return best.Id;
            }
            default:
                return int.TryParse(value, out var index) && index >= 0 && index < displays.Count
                    ? displays[index].Id
                    : null;
        }
    }
}
