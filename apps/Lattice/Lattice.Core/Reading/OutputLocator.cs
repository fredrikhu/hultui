using System.Diagnostics;

namespace Lattice.Core.Reading;

/// <summary>
/// Finds the assembly each project builds (plan 23 §4.1): under the usual
/// <c>bin/&lt;Configuration&gt;/&lt;tfm&gt;[/&lt;rid&gt;]/</c> first, Release before Debug and the newest
/// of several; for the rest, <c>dotnet msbuild -getProperty:TargetPath</c>, several at once. The
/// spike measured about 270 ms a project for that, so it is the fallback, not the first try.
/// </summary>
public static class OutputLocator
{
    private static readonly string[] Configurations = ["Release", "Debug"];

    /// <summary>The project's built assembly under its <c>bin</c> folder, or null.</summary>
    public static string? FindBuilt(ProjectEntry project)
    {
        if (project.AssemblyName is not { } name) return null;
        var bin = Path.Combine(Path.GetDirectoryName(project.Path)!, "bin");
        if (!Directory.Exists(bin)) return null;
        foreach (var configuration in Configurations)
        {
            var dir = FindChild(bin, configuration);
            if (dir is null) continue;
            var found = new List<FileInfo>();
            foreach (var tfm in Directory.EnumerateDirectories(dir))
            {
                // bin/Release/net11.0/Name.dll, and bin/Release/net11.0/win-x64/Name.dll; never a
                // ref/ folder's reference assembly.
                Add(found, Path.Combine(tfm, name + ".dll"));
                foreach (var rid in Directory.EnumerateDirectories(tfm))
                    if (!Path.GetFileName(rid).Equals("ref", StringComparison.OrdinalIgnoreCase))
                        Add(found, Path.Combine(rid, name + ".dll"));
            }
            if (found.Count > 0) return found.MaxBy(f => f.LastWriteTimeUtc)!.FullName;
        }
        return null;
    }

    private static string? FindChild(string dir, string name)
    {
        // Configuration folders are written as the project spells them: Release, release.
        foreach (var d in Directory.EnumerateDirectories(dir))
            if (Path.GetFileName(d).Equals(name, StringComparison.OrdinalIgnoreCase)) return d;
        return null;
    }

    private static void Add(List<FileInfo> found, string path)
    {
        var f = new FileInfo(path);
        if (f.Exists) found.Add(f);
    }

    /// <summary>
    /// Asks MSBuild where each project's assembly goes (its <c>TargetPath</c> in Release) and
    /// returns the ones that exist there, by project path. A project MSBuild cannot evaluate, or
    /// whose assembly is not built, is left out and named in <paramref name="problems"/>.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, string>> AskMsBuildAsync(IReadOnlyList<ProjectEntry> projects, List<Problem> problems,
        CancellationToken cancel = default, string dotnet = "dotnet", int parallel = 4)
    {
        var result = new Dictionary<string, string>(ProjectList.PathComparer);
        var gate = new SemaphoreSlim(Math.Max(1, parallel));
        var tasks = projects.Select(async p =>
        {
            await gate.WaitAsync(cancel).ConfigureAwait(false);
            try { return (p, Answer: await TargetPathAsync(p.Path, dotnet, cancel).ConfigureAwait(false)); }
            finally { gate.Release(); }
        }).ToList();
        foreach (var (p, answer) in await Task.WhenAll(tasks).ConfigureAwait(false))
        {
            if (answer.Path is { } path && File.Exists(path)) result[p.Path] = path;
            else if (answer.Path is { } missing) problems.Add(new Problem(p.Path, $"not built: no {Path.GetFileName(missing)} at {Path.GetDirectoryName(missing)}"));
            else problems.Add(new Problem(p.Path, "MSBuild could not say where its assembly goes" + (answer.Error is { Length: > 0 } e ? ": " + e : "")));
        }
        return result;
    }

    private static async Task<(string? Path, string? Error)> TargetPathAsync(string project, string dotnet, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(dotnet)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(project)!,
        };
        foreach (var a in new[] { "msbuild", project, "-nologo", "-getProperty:TargetPath", "-p:Configuration=Release", "-nodeReuse:false" })
            start.ArgumentList.Add(a);
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        // A one-off evaluation should leave no MSBuild node running behind it (-nodeReuse:false).
        using var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start()) return (null, "dotnet did not start");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return (null, ex.Message);
        }
        using var kill = cancel.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        });
        var output = process.StandardOutput.ReadToEndAsync(cancel);
        var error = process.StandardError.ReadToEndAsync(cancel);
        await process.WaitForExitAsync(cancel).ConfigureAwait(false);
        string text = (await output.ConfigureAwait(false)).Trim();
        string err = (await error.ConfigureAwait(false)).Trim();
        if (process.ExitCode != 0 || text.Length == 0)
            return (null, FirstLine(err.Length > 0 ? err : text));
        // One property asked for: MSBuild prints its value alone.
        return (text.Split('\n')[^1].Trim(), null);
    }

    private static string FirstLine(string s)
    {
        int nl = s.IndexOf('\n');
        return (nl < 0 ? s : s[..nl]).Trim();
    }
}
