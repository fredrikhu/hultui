using HultUI.Core.Accessibility;
using HultUI.Headless;
using HultUIApp._1;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;
using static HultUI.Headless.HeadlessExpect;

// The app runs on the test's own thread, so one test at a time.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace HultUITests._1;

public class MainViewTests
{
    [Fact]
    public void AClickIsCounted()
    {
        using var session = HeadlessSession.Create(title: "HultUIApp.1");
        session.Window.SetRoot(new MainView().Mount());

        session.GetByRole(AccessibilityRole.Button, "Click me").Click();

        Expect(session.GetByText("Clicked once")).ToBeVisible();
    }

    [Fact]
    public void EveryoneCanUseIt()
    {
        using var session = HeadlessSession.Create(title: "HultUIApp.1");
        session.Window.SetRoot(new MainView().Mount());
        session.PumpFrame();

        // Contrast, names, sizes and the keyboard, as far as a program can check them.
        Assert.Empty(session.Window.AuditAccessibility());
    }
}
