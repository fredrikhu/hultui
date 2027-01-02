using HultUI.Core.Elements;

namespace HultUI.Core.Builders;

/// <summary>A slider with two handles: <c>RangeSlider.New(from, to, 0, 500).OnValueChanged((low, high) => …)</c>.</summary>
public static class RangeSlider
{
    public static RangeSliderElement New(double low, double high, double min = 0, double max = 100,
        [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        RangeSliderElement.New(low, high, min, max, file, line);
}
