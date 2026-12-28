using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Reactivity;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// What a hot reload shows (docs/HOT-RELOAD.md). <c>dotnet watch</c> replaces the code and then calls
/// <see cref="HotReloadHandler"/> on a thread of its own. Here the test does both: <see cref="_code"/>
/// stands for the code, a plain field that nothing subscribes to, so the screen can learn of its change
/// from the handler alone.
/// </summary>
public class HotReloadTests
{
    private string _code = "old";
    private int _fails;

    private void Reload(HeadlessSession session, string code = "new")
    {
        _code = code;
        var agent = new Thread(() =>
        {
            HotReloadHandler.ClearCache(null);
            HotReloadHandler.UpdateApplication(null);
        });
        agent.Start();
        agent.Join();
        session.PumpFrame();
    }

    private static HeadlessSession Show(Element root)
    {
        var session = HeadlessSession.Create(300, 200);
        session.Window.SetRoot(root);
        session.PumpFrame();
        return session;
    }

    private static void Sees(HeadlessSession session, string text) => Assert.NotNull(session.Window.FindByText(text));

    private sealed class Built(Func<Element> build) : Component
    {
        public override Element Build() => build();
    }

    [Fact]
    public void AComponent_BuildsWithTheNewCode_AndKeepsItsState()
    {
        var count = new Signal<int>(0);
        using var session = Show(new Built(() => TextB.New($"{_code} {count.Value}")).Mount());
        count.Value = 7;
        session.PumpFrame();
        Sees(session, "old 7");

        Reload(session);

        Sees(session, "new 7");
    }

    [Fact]
    public void AComponentInsideAnother_BuildsToo()
    {
        var inner = new Built(() => TextB.New(_code));
        using var session = Show(new Built(() => Flex.Column().Children(inner.Mount())).Mount());

        Reload(session);

        Sees(session, "new");
    }

    /// <summary>The state a card was made from is what it was; what the code makes of it is not.</summary>
    [Fact]
    public void KeptElements_AreMadeAgain()
    {
        var cards = new KeptElements<int>();
        int builds = 0, made = 0;
        var again = new Signal<int>(0);
        using var session = Show(new Built(() =>
        {
            _ = again.Value;
            cards.Begin(++builds);
            if (cards.TryKeep("card", 1, out var kept)) return Flex.Column().Children(kept);
            made++;
            return Flex.Column().Children(cards.Made("card", 1, TextB.New(_code)));
        }).Mount());

        Reload(session);
        Sees(session, "new");
        Assert.Equal(2, made);

        // And kept again from then on.
        again.Value++;
        session.PumpFrame();
        Assert.Equal((3, 2), (builds, made));
    }

    [Fact]
    public void AComputed_IsComputedAgain_ForTheComponentAndTheEffectThatReadIt()
    {
        int computed = 0;
        var label = new Computed<string>(() => { computed++; return _code; });
        var longer = new Computed<string>(() => label.Value + "!");
        string? told = null;
        using var effect = new Effect(() => told = longer.Value);
        using var session = Show(new Built(() => TextB.New(longer.Value)).Mount());
        Assert.Equal(1, computed);

        Reload(session);

        Sees(session, "new!");
        Assert.Equal("new!", told);
        Assert.Equal(2, computed);
    }

    /// <summary>The boundary around the root's component: no build makes it again.</summary>
    [Fact]
    public void AFallbackAroundTheRoot_GivesWayToTheMendedContent()
    {
        using var session = Show(ErrorBoundary.New(() => new Built(Content).Mount(), (e, _) => TextB.New($"Failed: {e.Message}")));
        Sees(session, "old");
        Reload(session, "broken");
        Sees(session, "Failed: broken");

        Reload(session, "mended");

        Sees(session, "mended");
    }

    /// <summary>The build around the boundary has tried the content; it is not tried a second time.</summary>
    [Fact]
    public void AFallbackInsideAComponent_TriesTheContentOnce()
    {
        using var session = Show(new Built(() =>
            ErrorBoundary.New(Content, (e, _) => TextB.New($"Failed: {e.Message}"))).Mount());
        Reload(session, "broken");
        Sees(session, "Failed: broken");
        int before = _fails;

        Reload(session, "broken again");
        Sees(session, "Failed: broken again");
        Assert.Equal(before + 1, _fails);

        Reload(session, "mended");
        Sees(session, "mended");
    }

    private Element Content()
    {
        if (!_code.StartsWith("broken", StringComparison.Ordinal)) return TextB.New(_code);
        _fails++;
        throw new InvalidOperationException(_code);
    }
}
