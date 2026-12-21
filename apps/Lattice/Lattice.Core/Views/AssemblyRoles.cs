namespace Lattice.Core.Views;

/// <summary>
/// Tells tests, benchmarks and samples from the code they test, measure and show (plan 23 §4.10),
/// so that a solution's first view can leave them out. In order: what the assembly references (a
/// test framework, BenchmarkDotNet), the folder its file is in below the solution's (<c>tests</c>,
/// <c>samples</c> and the like), then its name (<c>.Tests</c>, <c>.Samples</c>).
/// </summary>
public static class AssemblyRoles
{
    private static readonly HashSet<string> TestFrameworks = new(StringComparer.OrdinalIgnoreCase)
    {
        "xunit.core", "xunit.v3.core", "nunit.framework", "Microsoft.VisualStudio.TestPlatform.TestFramework",
        "MSTest.TestFramework", "TUnit.Core",
    };

    private static readonly Dictionary<string, AssemblyRole> Folders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tests"] = AssemblyRole.Test, ["test"] = AssemblyRole.Test,
        ["benchmarks"] = AssemblyRole.Benchmark, ["benchmark"] = AssemblyRole.Benchmark, ["bench"] = AssemblyRole.Benchmark,
        ["samples"] = AssemblyRole.Sample, ["sample"] = AssemblyRole.Sample, ["examples"] = AssemblyRole.Sample,
        ["example"] = AssemblyRole.Sample, ["demos"] = AssemblyRole.Sample, ["demo"] = AssemblyRole.Sample,
    };

    /// <param name="root">The folder of the solution or project opened, or the folder opened; null
    /// when not known, and then the folders are not looked at.</param>
    public static AssemblyRole Of(AssemblyInfo assembly, string? root)
    {
        foreach (var r in assembly.References)
        {
            if (TestFrameworks.Contains(r)) return AssemblyRole.Test;
            if (r.Equals("BenchmarkDotNet", StringComparison.OrdinalIgnoreCase)) return AssemblyRole.Benchmark;
        }
        if (root is not null && FolderOf(assembly.Path, root) is { } folder && Folders.TryGetValue(folder, out var role)) return role;
        foreach (var part in assembly.Name.Split('.'))
        {
            if (Is(part, "Test", "Tests", "Specs") || part.EndsWith("Tests", StringComparison.Ordinal)) return AssemblyRole.Test;
            if (Is(part, "Benchmark", "Benchmarks", "Bench") || part.EndsWith("Benchmarks", StringComparison.Ordinal)) return AssemblyRole.Benchmark;
            if (Is(part, "Sample", "Samples", "Example", "Examples", "Demo", "Demos")) return AssemblyRole.Sample;
        }
        return AssemblyRole.Code;
    }

    // A whole part in any case; an ending ("UiTests") only as written, or "Contests" would be tests.
    private static bool Is(string part, params ReadOnlySpan<string> names)
    {
        foreach (var n in names)
            if (part.Equals(n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>The first folder of <paramref name="path"/> below <paramref name="root"/>, or null
    /// when it is not below it or right in it.</summary>
    private static string? FolderOf(string path, string root)
    {
        string rel;
        try { rel = Path.GetRelativePath(root, path); }
        catch (ArgumentException) { return null; }
        if (Path.IsPathRooted(rel) || rel.StartsWith("..", StringComparison.Ordinal)) return null;
        int cut = rel.IndexOfAny(['/', '\\']);
        return cut > 0 ? rel[..cut] : null;
    }
}
