using System.Runtime.CompilerServices;
using HultUI.Core.Elements;

namespace HultUI.Core.Builders;

/// <summary>A segmented switch: <c>Segmented.New(["Unified", "Split"], view).Changed(i => SetView(i))</c>.</summary>
public static class Segmented
{
    public static SegmentedElement New(IReadOnlyList<string> labels, int selectedIndex = -1,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        SegmentedElement.New(labels, selectedIndex, file, line);

    /// <summary>Of segments with a picture, a tooltip, or ones that cannot be chosen.</summary>
    // First, so that [new() { … }] is a list of these: a bare new() fits a string too.
    [OverloadResolutionPriority(1)]
    public static SegmentedElement New(IReadOnlyList<SegmentItem> items, int selectedIndex = -1,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        SegmentedElement.New(items, selectedIndex, file, line);
}
