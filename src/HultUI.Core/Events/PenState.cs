namespace HultUI.Core.Events;

/// <summary>
/// How a pen is held at one moment: how hard it presses, how it leans, which end is down and which of
/// its buttons are held. On every event a pen makes (<see cref="PointerEvent.Pen"/>), the moves among
/// them, so a stroke can change its width along the way. docs/PEN.md.
/// </summary>
/// <remarks>What a pen cannot measure is 0, but for the pressure of a pen with no pressure sensor, which
/// is 0.5 while it touches.</remarks>
public sealed record PenState
{
    /// <summary>A pen held upright in the air, no button held.</summary>
    public static PenState Hovering { get; } = new();

    /// <summary>The tip touches the surface. False while the pen is held over it, and during a click of
    /// a barrel button in the air.</summary>
    public bool IsInContact { get; init; }

    /// <summary>How hard the tip presses, from 0 to 1. 0 while the pen does not touch.</summary>
    public float Pressure { get; init; }

    /// <summary>How far the pen leans to the right, in degrees from -90 to 90; negative to the left.</summary>
    public float TiltX { get; init; }

    /// <summary>How far the pen leans towards the user, in degrees from -90 to 90; negative away.</summary>
    public float TiltY { get; init; }

    /// <summary>How far the pen is turned round its own length, clockwise, in degrees from 0 up to 360.</summary>
    public float Twist { get; init; }

    /// <summary>The wheel or slider on the side of an airbrush pen, from 0 to 1.</summary>
    public float TangentialPressure { get; init; }

    /// <summary>The eraser end is down, or pointing down. A press with it is still
    /// <see cref="PointerEvent.LeftButton"/>: a button is clicked with either end.</summary>
    public bool IsEraser { get; init; }

    /// <summary>The buttons held on the pen's barrel.</summary>
    public PenButtons Buttons { get; init; }
}

/// <summary>The buttons on a pen's barrel (<see cref="PenState.Buttons"/>).</summary>
[Flags]
public enum PenButtons
{
    None = 0,
    /// <summary>The only one, or the one nearest the tip.</summary>
    Barrel = 1,
    /// <summary>The next one up.</summary>
    SecondBarrel = 2,
    /// <summary>The third, on the few pens that have it.</summary>
    ThirdBarrel = 4,
}
