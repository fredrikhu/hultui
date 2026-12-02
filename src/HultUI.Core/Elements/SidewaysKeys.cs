namespace HultUI.Core.Elements;

/// <summary>Which keys move the rows of a <see cref="VirtualListElement{T}"/> sideways, where they
/// are wider than the list (<see cref="VirtualListElement{T}.RowWidth"/>):
/// <see cref="VirtualListElement{T}.SidewaysKeys"/>.</summary>
public enum SidewaysKeys : byte
{
    /// <summary>None: the wheel, the bar and a finger move them. The default.</summary>
    None,
    /// <summary>Left and Right, with no modifier held.</summary>
    Arrows,
    /// <summary>Left and Right with Shift held, for a list whose rows take the plain arrows (a
    /// tree's rows fold and unfold with them).</summary>
    ShiftArrows,
}
