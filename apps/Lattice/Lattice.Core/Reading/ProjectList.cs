using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Lattice.Core.Reading;

/// <summary>A project a solution or a project's references name.</summary>
/// <param name="Name">The project file's name without its extension.</param>
/// <param name="Path">The full path of the project file.</param>
/// <param name="AssemblyName">Its <c>AssemblyName</c> when the file sets it plainly, else its file
/// name; null when the file sets it from properties only MSBuild can work out.</param>
public sealed record ProjectEntry(string Name, string Path, string? AssemblyName);

/// <summary>
/// The projects of a <c>.slnx</c>, a <c>.sln</c>, or a project and the projects it references,
/// transitively (plan 23 §4.1). Parsed as files: nothing is evaluated, so a reference written with
/// MSBuild properties is skipped.
/// </summary>
public static partial class ProjectList
{
    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj"];

    /// <summary>Whether <paramref name="path"/> names a solution or project this reads.</summary>
    public static bool CanRead(string path)
    {
        string ext = System.IO.Path.GetExtension(path);
        return ext.Equals(".slnx", StringComparison.OrdinalIgnoreCase) || ext.Equals(".sln", StringComparison.OrdinalIgnoreCase)
            || IsProject(path);
    }

    /// <summary>The projects of the solution or project at <paramref name="path"/>, in the file's
    /// order, then each one's references after it; every project once.</summary>
    public static IReadOnlyList<ProjectEntry> Read(string path, List<Problem>? problems = null)
    {
        path = System.IO.Path.GetFullPath(path);
        string ext = System.IO.Path.GetExtension(path);
        IEnumerable<string> roots;
        bool follow;
        if (ext.Equals(".slnx", StringComparison.OrdinalIgnoreCase)) (roots, follow) = (FromSlnx(path), false);
        else if (ext.Equals(".sln", StringComparison.OrdinalIgnoreCase)) (roots, follow) = (FromSln(path), false);
        else if (IsProject(path)) (roots, follow) = ([path], true);
        else throw new ArgumentException($"not a solution or project file: {path}", nameof(path));

        // A solution lists its projects, references included; a project needs following.
        var seen = new HashSet<string>(PathComparer);
        var result = new List<ProjectEntry>();
        var queue = new Queue<string>(roots);
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            if (!seen.Add(p)) continue;
            if (!File.Exists(p))
            {
                problems?.Add(new Problem(p, "the project file is not there"));
                continue;
            }
            XDocument doc;
            try { doc = XDocument.Load(p); }
            catch (XmlException ex)
            {
                problems?.Add(new Problem(p, "the project file could not be read: " + ex.Message));
                continue;
            }
            result.Add(new ProjectEntry(System.IO.Path.GetFileNameWithoutExtension(p), p, AssemblyNameOf(doc, p)));
            if (follow)
                foreach (var r in References(doc, p)) queue.Enqueue(r);
        }
        return result;
    }

    internal static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static bool IsProject(string path) =>
        ProjectExtensions.Any(e => System.IO.Path.GetExtension(path).Equals(e, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> FromSlnx(string path)
    {
        var dir = System.IO.Path.GetDirectoryName(path)!;
        var doc = XDocument.Load(path);
        foreach (var p in doc.Descendants().Where(e => e.Name.LocalName == "Project"))
            if (p.Attribute("Path")?.Value is { Length: > 0 } rel && IsProject(rel))
                yield return Combine(dir, rel);
    }

    // Project("{FAE04EC0-…}") = "Name", "src\Name\Name.csproj", "{…}"; solution folders have no
    // project file, so the extension filters them out.
    [GeneratedRegex("""^\s*Project\("[^"]*"\)\s*=\s*"[^"]*"\s*,\s*"(?<path>[^"]+)"\s*,""", RegexOptions.Multiline)]
    private static partial Regex SlnProject();

    private static IEnumerable<string> FromSln(string path)
    {
        var dir = System.IO.Path.GetDirectoryName(path)!;
        foreach (Match m in SlnProject().Matches(File.ReadAllText(path)))
            if (m.Groups["path"].Value is var rel && IsProject(rel))
                yield return Combine(dir, rel);
    }

    private static IEnumerable<string> References(XDocument doc, string path)
    {
        var dir = System.IO.Path.GetDirectoryName(path)!;
        foreach (var r in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
            if (r.Attribute("Include")?.Value is { Length: > 0 } rel && !rel.Contains("$(") && IsProject(rel))
                yield return Combine(dir, rel);
    }

    private static string? AssemblyNameOf(XDocument doc, string path)
    {
        var set = doc.Descendants().Where(e => e.Name.LocalName == "AssemblyName").Select(e => e.Value.Trim()).LastOrDefault(v => v.Length > 0);
        if (set is null) return System.IO.Path.GetFileNameWithoutExtension(path);
        return set.Contains("$(") ? null : set;
    }

    /// <summary>A path from a project or solution file, written with either slash.</summary>
    private static string Combine(string dir, string relative) =>
        System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, relative.Replace('\\', System.IO.Path.DirectorySeparatorChar).Replace('/', System.IO.Path.DirectorySeparatorChar)));
}
