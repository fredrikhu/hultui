using Xunit;

namespace HultUI.Platform.SDL3.Tests;

/// <summary>Startup ids on X11: the window's user time travels at the end of the id, where
/// focus-stealing prevention reads it. No X server needed.</summary>
public sealed class X11ActivationTests
{
    [Fact]
    public void AStartupId_CarriesTheTime()
    {
        string id = X11Activation.MakeStartupId(4242, 7, 123456);

        Assert.Equal("HultUI-4242-7_TIME123456", id);
        Assert.Equal(123456u, X11Activation.TimeOf(id));
    }

    [Theory]
    [InlineData("a_TIMEb_TIME77", 77u)]
    [InlineData("no-time", null)]
    [InlineData("x_TIME", null)]
    [InlineData("x_TIME-5", null)]
    [InlineData("x_TIME12a", null)]
    [InlineData("x_TIME99999999999", null)]
    public void TimeOf_ReadsTheLastTime_AndNothingElse(string startupId, uint? time) =>
        Assert.Equal(time, X11Activation.TimeOf(startupId));
}
