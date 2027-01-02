using DriverReset;

// DriverReset --out=DIR [--seconds=60] [--simulate=3] [--only=gl-now,vk-now]   every variant, watched
// DriverReset --variant=gl-now --place=0 --log=FILE --seconds=60               one of them
string? Of(string name) => args.FirstOrDefault(a => a.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];

int seconds = int.Parse(Of("seconds") ?? "60");
if (Of("simulate") is { } after) Simulation.In(int.Parse(after));
if (Of("variant") is not { } name) return Watcher.Run(Of("out") ?? "out", seconds, Of("simulate"), Of("only")?.Split(','));

Log.To(Of("log") ?? $"{name}.log");
Log.Watch();
if (name == "stuck")
{
    // For trying the watcher: a message box, which is what the driver was suspected of.
    Log.Say($"READY");
    if (OperatingSystem.IsWindows()) Native.RefuseActivation();   // not in front of whoever works at the PC
    Log.Step("MessageBoxW", () => OperatingSystem.IsWindows() ? Native.MessageBox(0, "a box for the watcher", "stuck", 0) : 0);
    return 0;
}
try
{
    return new Trial(Variant.All.Single(v => v.Name == name), int.Parse(Of("place") ?? "0")).Run(seconds);
}
catch (Exception e)
{
    Log.Say($"THREW {e}");
    return 4;
}
