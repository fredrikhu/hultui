using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Activation tokens for the programs an app starts: what a headless window hands out, so that an
/// app's launch code can be followed in a test, and how a token reaches a started program's
/// environment.
/// </summary>
public sealed class ActivationTokenTests
{
    [Fact]
    public void AHeadlessWindow_HandsOutTokens_AndRecordsWhatFor()
    {
        using var session = HeadlessSession.Create();

        Assert.Equal("headless-activation-1", session.Window.Window.RequestActivationToken("org.example.Editor"));
        Assert.Equal("headless-activation-2", session.Window.Window.RequestActivationToken());
        Assert.Equal(["org.example.Editor", null], session.Window.ActivationTokenRequests);
    }

    [Fact]
    public void ApplyTo_SetsBothVariables_OrRemovesBoth()
    {
        var environment = new Dictionary<string, string?>
        {
            ["XDG_ACTIVATION_TOKEN"] = "stale",
            ["DESKTOP_STARTUP_ID"] = "stale",
            ["PATH"] = "/usr/bin",
        };

        ActivationTokens.ApplyTo(environment, null);
        Assert.Equal(["PATH"], environment.Keys);

        ActivationTokens.ApplyTo(environment, "t");
        Assert.Equal("t", environment["XDG_ACTIVATION_TOKEN"]);
        Assert.Equal("t", environment["DESKTOP_STARTUP_ID"]);
        Assert.Equal(["XDG_ACTIVATION_TOKEN", "DESKTOP_STARTUP_ID"], ActivationTokens.EnvironmentVariables);
    }

    [Fact]
    public void TheSwitch_IsAnApplicationSetting_ThatAHeadlessSessionIgnores()
    {
        using var session = HeadlessSession.Create();

        session.Application.ActivationTokensEnabled = true;

        Assert.True(session.Application.ActivationTokensEnabled);
        Assert.Equal("headless-activation-1", session.Window.Window.RequestActivationToken());
    }
}
