using Xunit;
using static HultUI.Platform.SDL3.WindowDisplayChoice;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>
/// <c>HULTUI_WINDOW_DISPLAY</c> over a display list shaped like the development desk's: the
/// primary at the origin and a second monitor to its left at a negative x. The primary is listed
/// second, so that an index, <c>left</c> and <c>primary</c> cannot pass by agreeing by accident.
/// </summary>
public class WindowDisplayChoiceTests
{
    private static readonly Display[] Desk = [new(7, -2560), new(3, 0)];
    private const uint Primary = 3;

    [Theory]
    [InlineData("left", 7u)]
    [InlineData("LEFT", 7u)]
    [InlineData(" Right ", 3u)]
    [InlineData("primary", 3u)]
    [InlineData("0", 7u)]
    [InlineData("1", 3u)]
    public void NamesADisplay(string value, uint expected) =>
        Assert.Equal(expected, Pick(value, Desk, Primary));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("2")]
    [InlineData("-1")]
    [InlineData("middle")]
    public void LeavesTheChoiceToSdl(string? value) =>
        Assert.Null(Pick(value, Desk, Primary));

    [Fact]
    public void NoDisplaysLeavesTheChoiceToSdl() =>
        Assert.Null(Pick("left", [], Primary));

    [Fact]
    public void ASingleDisplayIsBothEnds()
    {
        Display[] one = [new(1, 0)];
        Assert.Equal(1u, Pick("left", one, 1));
        Assert.Equal(1u, Pick("right", one, 1));
    }
}
