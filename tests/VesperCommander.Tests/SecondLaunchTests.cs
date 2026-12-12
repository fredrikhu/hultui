using Xunit;

namespace VesperCommander.Tests;

/// <summary>A second launch folded into the running window: its folder opens as a tab, and the
/// window comes forward with the token the launch was given — on Wayland the only thing that lets a
/// window in the background be raised.</summary>
public class SecondLaunchTests
{
    [Fact]
    public void ALaunchsFolderOpensAsATab_AndTheWindowIsRaisedWithItsToken()
    {
        using var t = new DiffViewTests.Fixture();
        t.Open();
        var folder = Directory.CreateDirectory(Path.Combine(t.Left, "handed-over")).FullName;
        int raised = t.Session.Window.RaiseCount;

        t.App.OpenPathAsTab(folder, "token-from-the-launcher");
        t.Session.PumpFrames(2);

        Assert.Equal(folder, t.Dir(t.Field<char>("_active")));
        Assert.Equal(raised + 1, t.Session.Window.RaiseCount);
        Assert.Equal("token-from-the-launcher", t.Session.Window.LastRaiseToken);
    }

    [Fact]
    public void AFolderThatIsNotThereOpensNothing_AndRaisesNothing()
    {
        using var t = new DiffViewTests.Fixture();
        t.Open();
        int raised = t.Session.Window.RaiseCount;

        t.App.OpenPathAsTab(Path.Combine(t.Left, "gone"), "token");

        Assert.Equal(raised, t.Session.Window.RaiseCount);
    }
}
