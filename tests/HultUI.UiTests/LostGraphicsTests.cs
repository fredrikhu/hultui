using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using HultUI.Core.Builders;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.WinForms;
using Xunit;

namespace HultUI.UiTests;

/// <summary>
/// Real windows that lose their graphics, as in a restart of the graphics driver, and draw themselves
/// again whole: the framework's drawing, an app's own GPU content, a video and a web page, with OpenGL
/// and with Vulkan. The losses are played (<see cref="Window.SimulateGraphicsLoss"/>): everything made
/// on the graphics is dropped and made again, as after a real one, but the driver itself stays well.
/// The checks are the probe's (<c>LossProbe.cs</c>), which runs in a process of its own because the
/// renderer is chosen once per process. What a window does while there are no graphics to have is
/// tested without one (HultUI.Headless.Tests, LostGraphicsTests).
/// </summary>
[Collection("ui")]
public sealed class LostGraphicsTests
{
    private const string OpenGL = "--renderer=default ";

    [UiFact]
    public void OnOpenGL_TheWindowAndTheAppsOwnContentComeBack() => Recovers(OpenGL + "--lose-graphics --losses=3");

    /// <summary>OpenGL has to be asked, which not every frame does: a window that comes to rest right
    /// after one that did not still finds out.</summary>
    [UiFact]
    public void OnOpenGL_AWindowThatCameToRestFindsOut() => Recovers("--lose-graphics-at-rest");

    /// <summary>A Vulkan driver says so at whichever call comes next, so each is tried.</summary>
    [VulkanProbeTests.VulkanUiFact]
    public void OnVulkan_TheWindowAndTheAppsOwnContentComeBack_WhereverTheLossShows()
    {
        foreach (string point in new[] { "submit", "acquire", "present" })
            Recovers($"--lose-graphics={point} --losses=3");
    }

    [MpvGLTests.MpvUiFact]
    public void OnOpenGL_AVideoComesBackWhereItWas() => VideoRecovers(OpenGL);

    [VulkanProbeTests.VulkanVideoUiFact]
    public void OnVulkan_AVideoComesBackWhereItWas() => VideoRecovers("");

    [UiFact]
    public void OnOpenGL_AWebPageComesBack() => Recovers(OpenGL + "--lose-graphics-page --losses=2");

    [VulkanProbeTests.VulkanUiFact]
    public void OnVulkan_AWebPageComesBack() => Recovers("--lose-graphics-page --losses=2");

    private static void Recovers(string arguments)
    {
        var run = VulkanProbeTests.RunProbe([], arguments);
        Assert.True(run.ExitCode == 0, $"{arguments}: exit {run.ExitCode}\n{run.Output}");
        Assert.Contains("probe: recovered", run.Output);
    }

    private static void VideoRecovers(string renderer)
    {
        string clip = Path.Combine(Path.GetTempPath(), $"hultui-loss-{Guid.NewGuid():N}.y4m");
        try
        {
            WriteMovingClip(clip);
            Recovers($"{renderer}--lose-graphics-video \"--clip={clip}\"");
        }
        finally { File.Delete(clip); }
    }

    /// <summary>
    /// Twelve seconds, 160x90 at 10 frames a second, as Y4M (every build of libmpv reads it): a ramp
    /// that moves sideways, so one frame can be told from the next.
    /// </summary>
    private static void WriteMovingClip(string path)
    {
        const int width = 160, height = 90, frames = 120;
        using var file = File.Create(path);
        file.Write("YUV4MPEG2 W160 H90 F10:1 Ip A1:1 C420jpeg\n"u8);
        var frame = new byte[width * height * 3 / 2];
        Array.Fill(frame, (byte)90, width * height, width * height / 4);
        Array.Fill(frame, (byte)170, width * height * 5 / 4, width * height / 4);
        for (int n = 0; n < frames; n++)
        {
            for (int i = 0; i < width * height; i++) frame[i] = (byte)(60 + (i % width + 8 * n) % width);
            file.Write("FRAME\n"u8);
            file.Write(frame);
        }
    }

    /// <summary>HultUI inside a WinForms form, whose context is made by other code than a window's.</summary>
    [UiFact]
    public void AControlInAWinFormsForm_ComesBack()
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var guard = ForegroundGuard.Begin(member: nameof(AControlInAWinFormsForm_ComesBack));
                try { LoseAControlsGraphics(); }
                finally { EndHostedApplication(); }
            }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    private static void LoseAControlsGraphics()
    {
        var own = new OwnPicture();
        using var form = new QuietForm { ClientSize = new System.Drawing.Size(400, 200) };
        var control = new HultUIControl
        {
            Dock = DockStyle.Fill,
            RootFactory = () => Flex.Row().Width(Dimension.Percent(100)).Height(Dimension.Percent(100)).Children(
                Box.New().Width(Dimension.Percent(50)).Height(Dimension.Percent(100)).Background(Color.FromHex("#FF0000")),
                Image.New(own).Width(Dimension.Percent(50)).Height(Dimension.Percent(100))),
        };
        form.Controls.Add(control);
        form.Show();
        Assert.True(PumpUntil(() => own.Made == 1), "the control never drew");
        Settle();
        AssertDrawn(control, "before the loss");

        // By hand, HULTUI_UITESTS_REAL_LOSS=<seconds> waits that long for the driver to be restarted instead.
        int real = int.TryParse(Environment.GetEnvironmentVariable("HULTUI_UITESTS_REAL_LOSS"), out int seconds) ? seconds : 0;
        if (real == 0) control.Window!.SimulateGraphicsLoss();
        Assert.True(PumpUntil(() => own.Made == 2, Math.Max(real, 20)), "the app's own picture was not made again");
        Settle();
        Assert.Equal(1, own.Lost);
        AssertDrawn(control, "after the loss");

        // And again the ordinary way, in a new size: the new surface follows the control.
        form.ClientSize = new System.Drawing.Size(500, 260);
        Settle();
        AssertDrawn(control, "resized after the loss");
        Assert.Equal(2, own.Made);
    }

    /// <summary>A form that leaves the keyboard focus where it is.</summary>
    private sealed class QuietForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    private static bool PumpUntil(Func<bool> condition, int seconds = 20)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed.TotalSeconds > seconds) return false;
            System.Windows.Forms.Application.DoEvents();
            Thread.Sleep(5);
        }
        return true;
    }

    private static void Settle()
    {
        var clock = Stopwatch.StartNew();
        PumpUntil(() => clock.ElapsedMilliseconds > 300);
    }

    private static void AssertDrawn(HultUIControl control, string when)
    {
        // The control's context is the thread's current one: it is the only control, and it drew last.
        int width = control.ClientSize.Width, height = control.ClientSize.Height;
        var left = new byte[4];
        var right = new byte[4];
        glReadBuffer(0x0404 /* GL_FRONT */);
        glReadPixels(width / 4, height / 2, 1, 1, 0x1908, 0x1401, left);
        glReadPixels(width * 3 / 4, height / 2, 1, 1, 0x1908, 0x1401, right);
        Assert.True(left[0] > 247 && left[1] < 8 && left[2] < 8, $"{when}: the box was ({left[0]},{left[1]},{left[2]}), expected red");
        Assert.True(right[0] < 8 && right[1] > 247 && right[2] < 8,
            $"{when}: the app's own picture was ({right[0]},{right[1]},{right[2]}), expected green");
    }

    /// <summary>
    /// WinForms hosting keeps one application for the process, made with the first control and bound to
    /// its thread. This one's thread ends here, so it must not stay the current one for the tests after
    /// it; and for the same reason only one test in this process can host a control.
    /// </summary>
    private static void EndHostedApplication() =>
        (typeof(HultUIApplicationHost).GetField("_application", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetValue(null) as IDisposable)?.Dispose();

    /// <summary>An app's own picture: a texture it makes once, and again when it is told that it is lost.</summary>
    private sealed unsafe class OwnPicture : IGpuImageSource
    {
        private uint _texture;
        public int Made, Lost;
        public Size IntrinsicSize => new(32, 32);
        public bool IsLoaded => true;
        public string? AlternateText => null;

        public bool TryRenderFrame(IExternalGLSurface surface, out GpuFrame frame)
        {
            if (_texture == 0)
            {
                Made++;
                surface.RunExternalGL(() =>
                {
                    var green = new uint[32 * 32];
                    Array.Fill(green, 0xFF00FF00);
                    uint texture = 0;
                    glGenTextures(1, &texture);
                    glBindTexture(0x0DE1, texture);
                    glPixelStorei(0x0CF2 /* GL_UNPACK_ROW_LENGTH */, 0);
                    fixed (uint* pixels = green)
                        glTexImage2D(0x0DE1, 0, 0x8058, 32, 32, 0, 0x1908, 0x1401, pixels);
                    glTexParameteri(0x0DE1, 0x2801, 0x2601);
                    glTexParameteri(0x0DE1, 0x2800, 0x2601);
                    _texture = texture;
                });
            }
            frame = new GpuFrame(_texture, 32, 32, true);
            return true;
        }

        public void GraphicsLost(IExternalGLSurface surface)
        {
            Lost++;
            _texture = 0;   // gone with its context
        }
    }

    [DllImport("opengl32.dll")] private static extern void glReadBuffer(uint mode);
    [DllImport("opengl32.dll")] private static extern void glReadPixels(int x, int y, int width, int height, uint format, uint type, byte[] pixels);
    [DllImport("opengl32.dll")] private static extern unsafe void glGenTextures(int count, uint* textures);
    [DllImport("opengl32.dll")] private static extern void glBindTexture(uint target, uint texture);
    [DllImport("opengl32.dll")] private static extern void glPixelStorei(uint name, int value);
    [DllImport("opengl32.dll")] private static extern void glTexParameteri(uint target, uint name, int value);
    [DllImport("opengl32.dll")] private static extern unsafe void glTexImage2D(uint target, int level, int internalFormat, int width, int height, int border, uint format, uint type, void* pixels);
}
