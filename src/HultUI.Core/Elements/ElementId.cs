namespace HultUI.Core.Elements;

public readonly record struct ElementId(ulong Value)
{
    private static ulong _next;

    public static ElementId New() => new(Interlocked.Increment(ref _next));

    /// <summary>Hands out no id below <paramref name="first"/> from now on. For the performance suite,
    /// whose counts must not depend on what ran before: an AT-SPI object's path has its element's id
    /// in it, so its string is longer once the ids have another digit.</summary>
    internal static void SkipTo(ulong first)
    {
        if (_next < first) _next = first;
    }
}
