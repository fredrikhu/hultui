namespace HultUI.Godot.Tests;

public class HeldButtonsTests
{
    private const int Down = 1, Right = 3, Enter = 4;
    private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1 / 64.0);
    private readonly HeldButtons _held = new();

    /// <summary>How often a held key is pressed again in that time, a frame at a time.</summary>
    private int Repeats(double seconds, int key = Down)
    {
        int count = 0;
        for (double t = 0; t < seconds - 1e-9; t += Frame.TotalSeconds)
            if (_held.Repeat(Frame) is { } again)
            {
                Assert.Equal(key, again);
                count++;
            }
        return count;
    }

    [Fact]
    public void A_short_press_is_one_step_and_a_long_one_runs_on()
    {
        _held.Press(0, 12, Down, used: true, repeats: true);
        Assert.Equal(0, Repeats(0.48));
        Assert.Equal(1, Repeats(0.04));
        Assert.InRange(Repeats(1), 19, 21);
        _held.Release(0, 12);
        Assert.Equal(0, Repeats(2));
    }

    [Fact]
    public void A_long_frame_is_one_step()
    {
        _held.Press(0, 12, Down, used: true, repeats: true);
        Assert.Equal(Down, _held.Repeat(TimeSpan.FromSeconds(3)));
        // And the next is not made up for.
        Assert.Equal(0, Repeats(0.02));
        Assert.InRange(Repeats(0.5), 9, 11);
    }

    [Fact]
    public void What_confirms_or_was_not_used_is_not_pressed_again()
    {
        _held.Press(0, 0, Enter, used: true, repeats: false);
        Assert.Equal(0, Repeats(2));
        _held.Press(0, 12, Down, used: false, repeats: true);
        Assert.Equal(0, Repeats(2));
        Assert.Equal((Down, false), _held.Find(0, 12));
    }

    [Fact]
    public void The_last_one_pressed_repeats()
    {
        _held.Press(0, 12, Down, used: true, repeats: true);
        Assert.Equal(0, Repeats(0.4));
        _held.Press(0, 14, Right, used: true, repeats: true);
        Assert.Equal(0, Repeats(0.4, Right));
        Assert.InRange(Repeats(0.5, Right), 7, 9);
        // Letting go of the other changes nothing; of this one, neither goes on.
        _held.Release(0, 12);
        Assert.InRange(Repeats(0.5, Right), 9, 11);
        _held.Press(0, 12, Down, used: true, repeats: true);
        _held.Release(0, 12);
        Assert.Equal(0, Repeats(2));
        Assert.Equal((Right, true), _held.Find(0, 14));
    }

    [Fact]
    public void Each_gamepad_and_button_is_its_own()
    {
        _held.Press(0, 12, Down, used: true, repeats: true);
        _held.Release(1, 12);
        _held.Release(0, 1001);
        Assert.Equal((Down, true), _held.Find(0, 12));
        Assert.Null(_held.Find(1, 12));
        Assert.Null(_held.Find(0, 1001));
        Assert.InRange(Repeats(1), 9, 11);
        _held.Clear();
        Assert.Null(_held.Find(0, 12));
        Assert.Equal(0, Repeats(2));
    }
}
