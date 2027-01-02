using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Rendering.Skia;
using HultUI.Tests.Shared;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>An animated picture plays wherever a window draws it, and only there.</summary>
public class AnimatedImageTests
{
    private static readonly int[] Palette = [0xFF0000, 0x00FF00, 0x0000FF];

    /// <summary>Red, green and blue, 100 ms each.</summary>
    private static SkiaAnimatedImageSource Lights(int? again = 0) => SkiaAnimatedImageSource.FromBytes(
        GifFile.Write(20, 20, Palette, again, [.. Enumerable.Range(0, 3).Select(i => GifFrame.Fill(i, 0, 0, 20, 20))]));

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private static SKColor PixelAt(HeadlessWindow window, int x, int y)
    {
        using var image = window.CapturePixels();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(x, y);
    }

    /// <summary>In its corner, at its own size.</summary>
    private static BoxElement Hold(Element content) => Box.New().AlignItems(AlignItems.FlexStart).Children(content);

    private static HeadlessSession Show(Element content, int width = 200, int height = 200)
    {
        var session = HeadlessSession.Create(width, height);
        session.Window.SetRoot(content);
        session.PumpFrame();
        return session;
    }

    [Fact]
    public void AnImagePlays_OnTheClock_WithAFrameOfTheWindowForEachChange()
    {
        using var source = Lights();
        using var session = Show(Hold(Image.New(source)));
        Assert.Equal(SKColors.Red, PixelAt(session.Window, 10, 10));
        Assert.Equal(new Size(20, 20), source.IntrinsicSize);

        int drawn = 0;
        session.Window.Window.FrameRendered += () => drawn++;
        for (int i = 0; i < 99; i++) session.PumpFrame(Ms(10));

        Assert.Equal(9, drawn);                     // at 100, 200, … 900 ms, and not in between
        Assert.Equal(0, source.CurrentFrame);
        session.PumpFrame(Ms(10));
        session.PumpFrame(Ms(100));
        Assert.Equal(SKColors.Blue, PixelAt(session.Window, 10, 10));
    }

    [Fact]
    public void ALongStep_LandsOnTheFrameOfThatTime()
    {
        using var source = Lights();
        using var session = Show(Hold(Image.New(source)));
        session.PumpFrame(Ms(250));
        Assert.Equal(2, source.CurrentFrame);
        session.PumpFrame(Ms(50));
        Assert.Equal(0, source.CurrentFrame);
        session.PumpFrame(TimeSpan.FromHours(1) + Ms(150));
        Assert.Equal(1, source.CurrentFrame);
        session.PumpFrame(Ms(40));
        Assert.Equal(1, source.CurrentFrame);
        session.PumpFrame(Ms(20));
        Assert.Equal(2, source.CurrentFrame);
    }

    [Fact]
    public void OneThatPlaysTwice_StopsOnItsLastFrame_AndSaysSo()
    {
        using var source = Lights(again: 1);
        int ended = 0;
        source.Ended += () => ended++;
        using var session = Show(Hold(Image.New(source)));

        for (int i = 0; i < 59; i++) session.PumpFrame(Ms(10));
        Assert.Equal(0, ended);
        Assert.True(source.IsPlaying);
        for (int i = 0; i < 20; i++) session.PumpFrame(Ms(10));
        Assert.Equal(1, ended);
        Assert.False(source.IsPlaying);
        Assert.Equal(SKColors.Blue, PixelAt(session.Window, 10, 10));
        Assert.False(AnimationManager.HasActiveAnimations);

        source.Play();                              // from the start, both plays again
        session.PumpFrame(Ms(0));
        Assert.Equal(SKColors.Red, PixelAt(session.Window, 10, 10));
        session.PumpFrame(TimeSpan.FromHours(1));
        Assert.Equal(2, ended);
        Assert.Equal(SKColors.Blue, PixelAt(session.Window, 10, 10));

        source.Plays = null;                        // on for ever
        for (int i = 0; i < 2; i++) session.PumpFrame(Ms(10));
        Assert.Equal(0, source.CurrentFrame);
        session.PumpFrame(Ms(100));
        Assert.Equal(1, source.CurrentFrame);
    }

    [Fact]
    public void ScrolledOutOfView_ItStandsStill_AndGoesOnFromThere()
    {
        using var source = Lights();
        var view = ScrollView.New().Height(100).Children(Image.New(source), Box.New().Height(1000).FlexShrink(0));
        using var session = Show(Box.New().Children(view));
        session.PumpFrame(Ms(100));
        Assert.Equal(1, source.CurrentFrame);

        view.ScrollOffsetY = 500;
        session.PumpFrame(Ms(0));
        for (int i = 0; i < 5; i++) session.PumpFrame(Ms(100));
        Assert.InRange(source.CurrentFrame, 1, 2);  // the change that was due, at most
        int stood = source.CurrentFrame;
        Assert.False(AnimationManager.HasActiveAnimations);

        view.ScrollOffsetY = 0;
        session.PumpFrame(Ms(0));
        Assert.Equal(stood, source.CurrentFrame);
        session.PumpFrame(Ms(100));
        Assert.Equal((stood + 1) % 3, source.CurrentFrame);
    }

    [Fact]
    public void AMinimizedOrClosedWindow_PlaysNothing()
    {
        using var source = Lights();
        using var session = Show(Box.New());
        var other = session.CreateWindow("Other", 100, 100);
        other.SetRoot(Hold(Image.New(source)));
        session.PumpFrame(Ms(0));
        session.PumpFrame(Ms(100));
        Assert.Equal(1, source.CurrentFrame);

        other.Minimized = true;
        for (int i = 0; i < 5; i++) session.PumpFrame(Ms(100));
        Assert.False(AnimationManager.HasActiveAnimations);
        other.Minimized = false;
        session.PumpFrame(Ms(0));
        Assert.True(AnimationManager.HasActiveAnimations);

        other.Window.Close();
        for (int i = 0; i < 5; i++) session.PumpFrame(Ms(100));
        Assert.False(AnimationManager.HasActiveAnimations);
    }

    [Fact]
    public void InSeveralPlacesAndWindows_TheyShowTheSameFrame()
    {
        using var source = Lights();
        using var session = Show(Flex.Row().AlignItems(AlignItems.FlexStart).Children(Image.New(source), Image.New(source).Size(40, 40)));
        session.PumpFrame(Ms(100));
        var other = session.CreateWindow("Other", 100, 100);
        other.SetRoot(Hold(Image.New(source)));
        session.PumpFrame(Ms(0));
        session.PumpFrame(Ms(100));

        Assert.Equal(SKColors.Blue, PixelAt(session.Window, 10, 10));
        Assert.Equal(SKColors.Blue, PixelAt(session.Window, 50, 10));
        Assert.Equal(SKColors.Blue, PixelAt(other, 10, 10));
        session.PumpFrame(Ms(100));
        Assert.Equal(SKColors.Red, PixelAt(session.Window, 10, 10));
        Assert.Equal(SKColors.Red, PixelAt(other, 10, 10));
    }

    [Fact]
    public void ACanvas_ACrop_AFadedImageAndAnOverlay_PlayToo()
    {
        var box = new Rect(0, 0, 20, 20);
        foreach (var make in new Func<IImageSource, Element>[]
        {
            s => Canvas.New(ctx => ctx.DrawImage(s, box, box)).Size(20, 20),
            s => new ImageElement { Source = s, SourceRect = new Rect(5, 5, 10, 10) },
            s => Image.New(s).Opacity(0.5f),
        })
        {
            using var source = Lights();
            using var session = Show(Hold(make(source)));
            session.PumpFrame(Ms(100));
            session.PumpFrame(Ms(100));
            Assert.Equal(2, source.CurrentFrame);
            var pixel = PixelAt(session.Window, 5, 5);
            Assert.True(pixel.Blue > pixel.Red, $"{pixel}");
        }

        using var over = Lights();
        using var shown = Show(Box.New());
        var overlay = shown.Window.Window.ShowOverlay(Hold(Image.New(over)), 20, 20, dismissOnOutsideClick: false);
        shown.PumpFrame(Ms(0));
        for (int i = 0; i < 2; i++) shown.PumpFrame(Ms(100));
        Assert.Equal(SKColors.Blue, PixelAt(shown.Window, 30, 30));
        shown.Window.Window.CloseOverlay(overlay);
        for (int i = 0; i < 3; i++) shown.PumpFrame(Ms(100));
        Assert.False(AnimationManager.HasActiveAnimations);
    }

    [Fact]
    public void ForLessMotion_ItShowsItsFirstFrame_UntilAskedToPlay()
    {
        using var source = Lights();
        using var session = HeadlessSession.Create(200, 200, options: new HeadlessOptions { ReducedMotion = true });
        session.Window.SetRoot(Hold(Image.New(source)));
        session.PumpFrame();
        for (int i = 0; i < 4; i++) session.PumpFrame(Ms(100));
        Assert.Equal(SKColors.Red, PixelAt(session.Window, 10, 10));
        Assert.False(source.IsPlaying);
        Assert.False(AnimationManager.HasActiveAnimations);

        source.Play();
        session.PumpFrame(Ms(100));
        Assert.Equal(SKColors.Lime, PixelAt(session.Window, 10, 10));
        source.Pause();
        for (int i = 0; i < 4; i++) session.PumpFrame(Ms(100));
        Assert.Equal(1, source.CurrentFrame);
    }

    [Fact]
    public void TurningLessMotionOffAndOn_StartsAndStopsIt_WithNothingElseDrawn()
    {
        using var source = Lights();
        using var session = HeadlessSession.Create(200, 200, options: new HeadlessOptions { ReducedMotion = true });
        session.Window.SetRoot(Hold(Image.New(source)));
        for (int i = 0; i < 3; i++) session.PumpFrame(Ms(100));
        Assert.Equal(0, source.CurrentFrame);

        session.SetReducedMotion(false);
        session.PumpFrame(Ms(0));
        session.PumpFrame(Ms(0));
        session.PumpFrame(Ms(100));
        Assert.Equal(1, source.CurrentFrame);

        session.SetReducedMotion(true);
        for (int i = 0; i < 4; i++) session.PumpFrame(Ms(100));
        Assert.Equal(1, source.CurrentFrame);
    }

    [Fact]
    public void AFrameSetByHand_IsDrawn_ThoughItIsPaused()
    {
        using var source = Lights();
        source.Pause();
        using var session = Show(Hold(Image.New(source)));
        for (int i = 0; i < 3; i++) session.PumpFrame(Ms(100));
        Assert.Equal(0, source.CurrentFrame);

        source.CurrentFrame = 2;
        session.PumpFrame(Ms(0));
        Assert.Equal(SKColors.Blue, PixelAt(session.Window, 10, 10));
        source.CurrentFrame = 1;
        session.PumpFrame(Ms(0));
        Assert.Equal(SKColors.Lime, PixelAt(session.Window, 10, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.CurrentFrame = 3);
    }

    [Fact]
    public void APageOfPdf_HasTheFrameOfThatMoment_AndStartsNothing()
    {
        using var source = Lights();
        using var session = Show(Box.New());
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".pdf");
        try
        {
            session.PumpUntilCompleted(session.Window.Window.SavePdf(path, Hold(Image.New(source))));
            Assert.False(AnimationManager.HasActiveAnimations);
            Assert.NotEmpty(File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DisposedWhereItIsShown_ItDrawsNothing()
    {
        var source = Lights();
        using var session = Show(Hold(Image.New(source)));
        session.PumpFrame(Ms(100));
        source.Dispose();
        session.PumpFrame(Ms(100));
        Assert.False(source.IsLoaded);
        Assert.False(source.IsPlaying);
        Assert.False(AnimationManager.HasActiveAnimations);
        source.Dispose();
    }

    [Fact]
    public void TheRenderLog_SaysWhichFrameIsPainted()
    {
        using var source = Lights();
        using var session = HeadlessSession.Create(200, 200, options: HeadlessOptions.DeterministicRecording());
        session.Window.SetRoot(Hold(Image.New(source)));
        session.PumpFrame();
        session.PumpFrame(Ms(100));
        Assert.Contains("frame=1", session.Window.RenderLog!.ToString());
    }
}
