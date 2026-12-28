using System.Reflection;
using Godot;
using HultUI.Rendering.Skia;
using HultUI.Testing;

namespace HultUI.Godot.EngineTests;

/// <summary>A test: a method of a class derived from <see cref="Stage"/>, with a stage of its own.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EngineTestAttribute : Attribute
{
    /// <summary>Needs a window: it looks at pixels, or asks the system something. Skipped with --headless.</summary>
    public bool Window { get; init; }

    /// <summary>Changes the clipboard or the pointer. Only on a desktop of its own (alone.py).</summary>
    public bool Alone { get; init; }
}

/// <summary>Runs every test, or those with <c>-- --filter=part of a name</c> (or of any of several, with commas), prints
/// what failed and quits.</summary>
public partial class Runner : Node
{
    public static string? Arg(string name) =>
        OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];

    /// <summary>Set by the test that ends the game: that it did is the result.</summary>
    public static bool QuitExpected { get; set; }

    public override void _ExitTree()
    {
        if (QuitExpected) GD.Print("TESTS OK: the game ended");
    }

    /// <summary>HultUI draws in memory until it has the shaders, and on the card after. Not in the middle of a test.</summary>
    private async Task UntilDrawnWhereItStays()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var first = new HultUIControl { RootFactory = () => HultUI.Core.Builders.Box.New() };
        AddChild(first);
        // For the speed tests also how the game runs meanwhile, and two seconds of it with nothing to wait for.
        bool speed = Arg("filter")?.Contains("Speed") == true;
        List<double> took = [];
        double last = 0;
        do
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            took.Add(clock.Elapsed.TotalMilliseconds - last);
            last = clock.Elapsed.TotalMilliseconds;
        }
        while (took.Count < 3 || HultUIApplicationHost.CardIsComing || (speed && clock.Elapsed.TotalSeconds < 2));
        GD.Print($"TESTS drawn {(HultUIApplicationHost.Card is null ? "in memory" : $"on the card, after {clock.Elapsed.TotalSeconds:0.0} s and {took.Count} frames")}");
        // The first few are the game's own start.
        if (speed) GD.Print($"TESTS those frames: {took.Skip(10).Order().ElementAt((took.Count - 10) / 2):0.0} ms in the middle, the longest "
            + string.Join(", ", took.Skip(10).OrderDescending().Take(5).Select(t => $"{t:0.0}")));
        first.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    // Godot 4.8 breaks one rule itself on Intel's UHD 770, also where HultUI draws in memory: it loads its textures on a queue
    // that only copies, and they are not in the state for that. HultUI and Skia have no such queue.
    private static bool IsGodotsOwn((string Kind, int Id, string Text) said) =>
        said.Id == 1334 && said.Text.Contains("D3D12_COMMAND_LIST_TYPE_COPY", StringComparison.Ordinal);

    /// <summary>With <c>rules=yes</c>, that Godot, Skia and HultUI together broke no rule of Direct3D 12 or OpenGL since the
    /// last call. Godot itself turns Direct3D 12's layer on (--gpu-validation) and prints nothing it says. With Vulkan it
    /// prints all, and run.py reads it.</summary>
    private static void CheckRules()
    {
        if (Arg("rules") != "yes") return;
        if (HultUIApplicationHost.Card?.Context is SkiaOpenGLContext context)
        {
            context.Use();
            var wrong = Heard("ours");
            context.Done();
            // Godot's own is on this thread, unless it draws on another.
            if (RenderingServer.IsOnRenderThread()) wrong.AddRange(Heard("Godot's"));
            if (wrong.Count > 0) throw new CheckFailed("OpenGL: " + string.Join("\n      ", wrong));
            return;

            List<string> Heard(string whose)
            {
                if (!OpenGLMessages.Listen(context.Function)) throw new CheckFailed("this OpenGL says nothing of what is wrong");
                return [.. OpenGLMessages.Take(context.Function).Select(said => $"{whose}: {said}")];
            }
        }
        if (RenderingServer.GetCurrentRenderingDriverName() != "d3d12") return;
        nint device = (nint)RenderingServer.GetRenderingDevice().GetDriverResource(RenderingDevice.DriverResource.LogicalDevice, default, 0);
        var said = Direct3DMessages.Take(device) ?? throw new CheckFailed("the debug layer is not on");
        if (said.Count >= 1024) throw new CheckFailed("the debug layer kept no more than 1,024 messages");
        said.RemoveAll(IsGodotsOwn);
        var broken = Direct3DMessages.Broken(said);
        if (broken.Count > 0) throw new CheckFailed("Direct3D 12: " + string.Join("\n      ", broken));
    }

    public override async void _Ready()
    {
        int failed = 0, passed = 0, skipped = 0;
        string running = "no test";
        // A test that waits for ever must not: the exit code says so.
        GetTree().CreateTimer(double.Parse(Arg("limit") ?? "100"), processAlways: true, ignoreTimeScale: true).Timeout += () =>
        {
            GD.PrintErr($"TIMEOUT in {running}");
            System.Environment.Exit(3);
        };
        try
        {
            if (Arg("hdr") == "yes") GetViewport().UseHdr2D = true;
            if (Arg("stretch") is { } stretch) GetWindow().ContentScaleMode = Enum.Parse<global::Godot.Window.ContentScaleModeEnum>(stretch.Replace("_", ""), ignoreCase: true);
            GD.Print($"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}; Godot {Engine.GetVersionInfo()["string"]}; "
                + $"{RenderingServer.GetCurrentRenderingMethod()} on {RenderingServer.GetCurrentRenderingDriverName()}, {RenderingServer.GetVideoAdapterName()}; display {DisplayServer.GetName()}; "
                + $"window {GetWindow().Size}; HDR 2D {GetViewport().UseHdr2D}");
            bool window = DisplayServer.GetName() != "headless", alone = Arg("alone") == "yes";
            HultUIApplicationHost.UseGraphicsCard = Arg("gpu") != "no";
            GodotCard.OnSharedQueues = Arg("shared") == "yes";
            string[] filters = (Arg("filter") ?? "").Split(',');
            // Without a display the window is 64 by 64, whatever the project says.
            if (!window) GetWindow().Size = new Vector2I(1000, 700);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await UntilDrawnWhereItStays();
            CheckRules();
            foreach (var type in Assembly.GetExecutingAssembly().GetTypes().Where(t => t.IsSubclassOf(typeof(Stage)) && !t.IsAbstract).OrderBy(t => t.Name))
            foreach (var method in type.GetMethods())
            {
                if (method.GetCustomAttribute<EngineTestAttribute>() is not { } test) continue;
                string name = $"{type.Name}.{method.Name}";
                if (!filters.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
                if ((test.Window && !window) || (test.Alone && !alone)) { skipped++; continue; }
                running = name;
                var stage = (Stage)Activator.CreateInstance(type)!;
                AddChild(stage);
                try
                {
                    await stage.Settle();
                    await (Task)method.Invoke(stage, null)!;
                    await stage.Clear();
                    CheckRules();
                    passed++;
                    if (Arg("verbose") == "yes") GD.Print($"ok   {name}");
                }
                catch (Exception e)
                {
                    failed++;
                    e = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
                    string where = string.Join(" < ", (e.StackTrace ?? "").Split('\n').Where(l => l.Contains(".cs:line")).Take(3)
                        .Select(l => l[(l.LastIndexOfAny(['\\', '/']) + 1)..].Trim()));
                    GD.Print($"FAIL {name}: {(e is CheckFailed ? "" : e.GetType().Name + ": ")}{e.Message} ({where})");
                }
                Engine.TimeScale = 1;
                GetTree().Paused = false;
                GetWindow().ContentScaleFactor = 1;
                stage.QueueFree();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr(e.ToString());
            failed++;
        }
        GD.Print($"{(failed == 0 && passed + skipped > 0 ? "TESTS OK" : "TESTS FAILED")}: {passed} passed, {failed} failed, {skipped} skipped");
        GetTree().Quit(failed == 0 && passed + skipped > 0 ? 0 : 1);
    }
}

public sealed class CheckFailed(string message) : Exception(message);
