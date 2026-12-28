using HultUI.Core.Reactivity;
using Xunit;

namespace HultUI.Core.Tests.Reactivity;

/// <summary>
/// A computed that throws is behind its inputs, not dead: whoever reads it gets the exception,
/// and the change that mends it reaches them. It stayed marked dirty, which says "the readers
/// know", so no later change told anyone and an effect over it never ran again.
/// </summary>
[Collection("Reactive")]
public class ComputedFailureTests
{
    private static Computed<int> Halved(Signal<int> source) => new(() =>
        source.Value % 2 == 0 ? source.Value / 2 : throw new InvalidOperationException($"{source.Value} is odd"));

    [Fact]
    public void AnEffect_SeesTheValuesAfterTheOneThatThrew()
    {
        var source = new Signal<int>(2);
        var half = Halved(source);
        var seen = new List<int>();
        using var effect = new Effect(() => seen.Add(half.Value));

        Assert.Throws<InvalidOperationException>(() => source.Value = 3);
        source.Value = 8;
        source.Value = 10;

        Assert.Equal([1, 4, 5], seen);
    }

    [Fact]
    public void AnEffect_RunsAgain_WhenTheValueComesBackToWhatItWas()
    {
        var source = new Signal<int>(2);
        var half = Halved(source);
        var seen = new List<int>();
        using var effect = new Effect(() => seen.Add(half.Value));

        Assert.Throws<InvalidOperationException>(() => source.Value = 3);
        source.Value = 2;

        Assert.Equal([1, 1], seen);
    }

    [Fact]
    public void AnEffectThatCatches_IsRunForTheThrow_AndForTheRecovery()
    {
        var source = new Signal<int>(2);
        var half = Halved(source);
        var seen = new List<string>();
        using var effect = new Effect(() =>
        {
            try { seen.Add($"{half.Value}"); }
            catch (InvalidOperationException e) { seen.Add(e.Message); }
        });

        source.Value = 3;
        source.Value = 5;
        source.Value = 8;

        Assert.Equal(["1", "3 is odd", "5 is odd", "4"], seen);
    }

    [Fact]
    public void AComputedOverOneThatThrew_RecoversWithIt()
    {
        var source = new Signal<int>(2);
        var half = Halved(source);
        var text = new Computed<string>(() => $"half is {half.Value}");
        string seen = "";
        using var effect = new Effect(() => seen = text.Value);

        Assert.Throws<InvalidOperationException>(() => source.Value = 3);
        source.Value = 12;

        Assert.Equal("half is 6", seen);
    }

    [Fact]
    public void EveryReadOfAFailedComputed_TriesAgain()
    {
        bool broken = true;
        int runs = 0;
        var value = new Computed<int>(() =>
        {
            runs++;
            return broken ? throw new InvalidOperationException() : 7;
        });

        Assert.Throws<InvalidOperationException>(() => value.Value);
        Assert.Throws<InvalidOperationException>(() => value.Value);
        broken = false;

        Assert.Equal(7, value.Value);
        Assert.Equal(7, value.Value);
        Assert.Equal(3, runs);
    }
}
