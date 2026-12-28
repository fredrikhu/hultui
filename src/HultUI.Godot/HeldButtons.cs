namespace HultUI.Godot;

/// <summary>
/// The buttons and sticks of the gamepads that are held down, each with the key it stands for, and when a held one counts as
/// pressed again: Godot repeats a keyboard's keys and not these. Plain values in and out, so it is tested without the
/// engine.
/// </summary>
internal sealed class HeldButtons
{
    /// <summary>As a keyboard: a press is one step, and one that stays runs on.</summary>
    internal const double SecondsToFirstRepeat = 0.5, SecondsBetweenRepeats = 0.05;

    private readonly List<(int Device, int Button, int Key, bool Used)> _held = [];
    private (int Device, int Button, int Key)? _repeating;
    private double _wait;

    /// <param name="device">Which gamepad.</param>
    /// <param name="button">The button's number, or a stick's axis as one that is no button's.</param>
    /// <param name="key">What it stands for, as the caller numbers it.</param>
    /// <param name="used">Whether HultUI used the press. What it did not use is not pressed again.</param>
    /// <param name="repeats">Whether it is a key that repeats.</param>
    public void Press(int device, int button, int key, bool used, bool repeats)
    {
        Release(device, button);
        _held.Add((device, button, key, used));
        // The last one pressed, as on a keyboard.
        _repeating = used && repeats ? (device, button, key) : null;
        _wait = SecondsToFirstRepeat;
    }

    /// <summary>What <see cref="Press"/> was told of it; null when it is not held.</summary>
    public (int Key, bool Used)? Find(int device, int button)
    {
        foreach (var held in _held)
            if (held.Device == device && held.Button == button) return (held.Key, held.Used);
        return null;
    }

    public void Release(int device, int button)
    {
        _held.RemoveAll(h => h.Device == device && h.Button == button);
        if (_repeating is { } r && r.Device == device && r.Button == button) _repeating = null;
    }

    public void Clear()
    {
        _held.Clear();
        _repeating = null;
    }

    /// <summary>Time passes. The key that is pressed again now, at most one a frame: after a long frame a menu must not
    /// run through what the player has not seen.</summary>
    public int? Repeat(TimeSpan elapsed)
    {
        if (_repeating is not { } repeating) return null;
        _wait -= elapsed.TotalSeconds;
        if (_wait > 0) return null;
        // Kept to the beat, but nothing is made up for.
        _wait = _wait > -SecondsBetweenRepeats ? _wait + SecondsBetweenRepeats : SecondsBetweenRepeats;
        return repeating.Key;
    }
}
