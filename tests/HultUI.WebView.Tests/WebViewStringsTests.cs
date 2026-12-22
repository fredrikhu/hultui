using HultUI.Core.Builders;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Testing;
using HultUI.WebView.Testing;
using Xunit;
using static HultUI.Testing.MarkedScene;

namespace HultUI.WebView.Tests;

/// <summary>
/// What a web view shows by itself comes from <see cref="WebViewStrings"/> (plan 25, step 1.3b): shown in a
/// made-up language (<see cref="MarkedStrings"/>), all of it must carry its marks.
/// </summary>
public sealed class WebViewStringsTests
{
    private static FakeWebEngineView Show(MarkedScene scene, Uri page)
    {
        var engine = new FakeWebEngine();
        engine.Pages[page] = new FakePage(App("A page"), Color.White);
        var web = new WebViewController(engine);
        scene.Show(Flex.Column().Children(WebViewElement.New(web).FlexGrow(1)));
        web.Navigate(page);
        scene.Look();
        return engine.Views[0];
    }

    [Theory]
    [InlineData(WebScriptDialogKind.Alert, "https://a.test/page")]
    [InlineData(WebScriptDialogKind.Confirm, "about:blank")]
    [InlineData(WebScriptDialogKind.Prompt, "https://a.test/page")]
    [InlineData(WebScriptDialogKind.BeforeUnload, "https://a.test/page")]
    public void APagesDialog_IsInTheAppsLanguage(WebScriptDialogKind kind, string page)
    {
        using var _ = MarkedStrings.Use<WebViewStrings>();
        Assert.Empty(Foreign(MarkedScene.Play(scene =>
        {
            var view = Show(scene, new Uri(page));
            view.RaiseScriptDialog(kind, kind == WebScriptDialogKind.BeforeUnload ? "" : App("message"), kind == WebScriptDialogKind.Prompt ? App("Ann") : null);
            scene.Look();
            Assert.Contains(scene.OnScreen(), text => text == (kind == WebScriptDialogKind.BeforeUnload ? "drawn: «Leave»" : "drawn: «OK»"));
        })));
        string[] asked = kind switch
        {
            WebScriptDialogKind.BeforeUnload => [nameof(WebViewStrings.LeavePage), nameof(WebViewStrings.ChangesMayBeLost), nameof(WebViewStrings.Leave), nameof(WebViewStrings.Stay)],
            WebScriptDialogKind.Confirm => [nameof(WebViewStrings.PageSays)],
            _ => [nameof(WebViewStrings.SiteSays)],
        };
        Assert.Empty(asked.Intersect(MarkedStrings.NotAsked<WebViewStrings>()));
    }

    /// <summary>Why there is no page: the engine's own reason, or that there is none to give.</summary>
    [Fact]
    public void AnEngineThatCannotRun_SaysSoInTheAppsLanguage()
    {
        using var scene = new MarkedScene();
        using var _ = MarkedStrings.Use<WebViewStrings>();
        using var none = new WebViewController(new FakeWebEngine { Availability = new WebEngineAvailability(false) });
        using var reason = new WebViewController(new FakeWebEngine { Availability = WebEngineAvailability.Missing("no engine") });
        Assert.Equal("«Fake is not available.»", none.Error);
        Assert.Equal("no engine", reason.Error);
    }
}
