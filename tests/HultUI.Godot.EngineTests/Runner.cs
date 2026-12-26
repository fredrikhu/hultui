using System.Reflection;
using Godot;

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
                + $"{RenderingServer.GetCurrentRenderingMethod()} on {RenderingServer.GetCurrentRenderingDriverName()}; display {DisplayServer.GetName()}; "
                + $"window {GetWindow().Size}; HDR 2D {GetViewport().UseHdr2D}");
            bool window = DisplayServer.GetName() != "headless", alone = Arg("alone") == "yes";
            string[] filters = (Arg("filter") ?? "").Split(',');
            // Without a display the window is 64 by 64, whatever the project says.
            if (!window) GetWindow().Size = new Vector2I(1000, 700);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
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
        GD.Print($"{(failed == 0 && passed > 0 ? "TESTS OK" : "TESTS FAILED")}: {passed} passed, {failed} failed, {skipped} skipped");
        GetTree().Quit(failed == 0 && passed > 0 ? 0 : 1);
    }
}

public sealed class CheckFailed(string message) : Exception(message);
