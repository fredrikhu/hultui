using HultUI.Core.Animation;
using HultUI.Core.Elements;
using Xunit;

namespace HultUI.Core.Tests.Animation;

/// <summary>
/// Tweens for a user who asked the desktop for less motion (docs/ANIMATIONS.md, "Less motion"): each
/// goes to its end with no value between and completes, timers wait their time, and what is
/// <see cref="TweenBuilder{T}.Essential"/> plays. On an animation set of the test's own.
/// </summary>
[Collection("Animation")]
public sealed class ReducedMotionTests : IDisposable
{
    private readonly AnimationSet _before = AnimationManager.CurrentSet, _set = new() { ReducedMotion = true };

    public ReducedMotionTests() => AnimationManager.Use(_set);

    public void Dispose() => AnimationManager.Use(_before);

    private readonly List<float> _drawn = [];
    private int _completed;

    private TweenBuilder<float> Tween(float from = 0f, float to = 1f) =>
        Animate.Value(from, to, _drawn.Add).Duration(1f).Ease(Easing.Linear).OnComplete(() => _completed++);

    [Fact]
    public void ATween_GoesToItsEnd_WithNoValueBetween_AndCompletes()
    {
        Tween().Start();
        AnimationManager.Tick(0.016f);
        AnimationManager.Tick(0.016f);

        Assert.Equal([1f], _drawn);
        Assert.Equal(1, _completed);
        Assert.False(AnimationManager.HasActiveAnimations);
    }

    [Fact]
    public void AnElementsProperty_IsAtItsEnd_BeforeTheNextFrame()
    {
        var box = new BoxElement { Opacity = 0f };

        // As from a build, whose frame draws the element before any tween is stepped.
        Animate.Opacity(box, 0f, 1f).Duration(1f).OnComplete(() => _completed++).Start();
        Assert.Equal(1f, box.Opacity);

        AnimationManager.Tick(0.016f);
        Assert.Equal(1, _completed);
    }

    [Fact]
    public void ADelay_IsWaitedOut()
    {
        Tween().Delay(0.5f).Start();

        AnimationManager.Tick(0.4f);
        Assert.Empty(_drawn);
        AnimationManager.Tick(0.2f);
        Assert.Equal([1f], _drawn);
        Assert.Equal(1, _completed);
    }

    [Fact]
    public void ATimer_WaitsItsTime()
    {
        Animate.After(2f, () => _completed++);

        AnimationManager.Tick(1.9f);
        Assert.Equal(0, _completed);
        AnimationManager.Tick(0.2f);
        Assert.Equal(1, _completed);
    }

    [Fact]
    public void AnEssentialTween_Plays()
    {
        Tween().Essential().Start();

        AnimationManager.Tick(0.25f);
        AnimationManager.Tick(0.25f);
        Assert.Equal([0.25f, 0.5f], _drawn);
        Assert.Equal(0, _completed);
    }

    [Theory]
    [InlineData(3, false, 1f)]
    [InlineData(1, true, 1f)]
    [InlineData(2, true, 0f)]   // there and back
    public void ARepeatedTween_GoesWhereItsLastCycleEnds(int cycles, bool yoyo, float end)
    {
        var tween = Tween().Repeat(cycles);
        (yoyo ? tween.Yoyo() : tween).Start();
        AnimationManager.Tick(0.016f);

        Assert.Equal([end], _drawn);
        Assert.Equal(1, _completed);
    }

    /// <summary>An element that pulses or drifts for good stands still, at the value it goes to.</summary>
    [Fact]
    public void AnEndlessLoopOfAnElement_Rests()
    {
        var box = new BoxElement();
        Animate.Opacity(box, 0.2f, 0.8f).Duration(1f).Loop().Yoyo().Start();

        for (int i = 0; i < 10; i++)
        {
            AnimationManager.Tick(0.3f);
            Assert.Equal(0.8f, box.Opacity);
        }
        Assert.False(AnimationManager.HasActiveAnimations);
    }

    /// <summary>One that writes what its app says may be a clock, and has no end to go to.</summary>
    [Fact]
    public void AnEndlessLoopOfTheApps_GoesOn()
    {
        var loop = Tween().Loop().Start();

        AnimationManager.Tick(0.25f);
        AnimationManager.Tick(0.25f);
        Assert.Equal([0.25f, 0.5f], _drawn);
        loop.Cancel();
    }

    [Fact]
    public void ATweenUnderWay_GoesToItsEnd_WhenTheUserAsks()
    {
        _set.ReducedMotion = false;
        Tween().Start();
        AnimationManager.Tick(0.25f);

        _set.ReducedMotion = true;
        AnimationManager.Tick(0.016f);
        AnimationManager.Tick(0.016f);

        Assert.Equal([0.25f, 1f], _drawn);
        Assert.Equal(1, _completed);
    }

    /// <summary>Two tweens that start each other as they complete are how an app without a loop pulses.
    /// Jumping, they would go to and fro at every frame, a flicker of 30 a second.</summary>
    [Fact]
    public void TweensThatStartEachOther_KeepTheirPace()
    {
        void Out() => Animate.Value(1f, 0f, _drawn.Add).Duration(0.5f).OnComplete(In).Start();
        void In() => Animate.Value(0f, 1f, _drawn.Add).Duration(0.5f).OnComplete(Out).Start();
        In();

        for (int i = 0; i < 120; i++) AnimationManager.Tick(1 / 60f);   // two seconds

        Assert.InRange(_drawn.Count, 3, 6);
    }
}
