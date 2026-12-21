using System.Diagnostics;

namespace Lattice.Core.Reading;

/// <summary>What a load found.</summary>
/// <param name="Projects">The projects of a solution or project; empty for a folder or a DLL.</param>
/// <param name="Assemblies">The files read, by project path for a solution or project.</param>
public sealed record LoadResult(string Source, TypeGraph Graph, IReadOnlyList<ProjectEntry> Projects,
    IReadOnlyDictionary<string, string> Assemblies, IReadOnlyList<Problem> Problems, TimeSpan Elapsed);

/// <summary>
/// Opens what Lattice is given (plan 23 §1.1): a <c>.slnx</c>, <c>.sln</c> or project, whose
/// projects' built assemblies it finds; a folder of DLLs; or one DLL. Runs off the calling thread.
/// </summary>
public sealed class Loader(AssemblyCache? cache = null)
{
    private readonly AssemblyReader _reader = new(cache);

    public AssemblyCache Cache => _reader.Cache;

    /// <summary>Whether <paramref name="path"/> is something <see cref="LoadAsync"/> opens.</summary>
    public static bool CanOpen(string path) =>
        Directory.Exists(path) || (File.Exists(path) && (IsAssemblyFile(path) || ProjectList.CanRead(path)));

    /// <param name="askMsBuild">Whether to ask <c>dotnet msbuild</c> for the projects whose assembly
    /// is not under their <c>bin</c> folder.</param>
    public Task<LoadResult> LoadAsync(string path, CancellationToken cancel = default, bool askMsBuild = true) =>
        Task.Run(() => Load(path, askMsBuild, cancel), cancel);

    private async Task<LoadResult> Load(string path, bool askMsBuild, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        path = Path.GetFullPath(path);
        var problems = new List<Problem>();
        IReadOnlyList<ProjectEntry> projects = [];
        var assemblies = new Dictionary<string, string>(ProjectList.PathComparer);
        bool folder = Directory.Exists(path);

        if (folder)
        {
            foreach (var f in Directory.EnumerateFiles(path, "*.dll").Order(StringComparer.Ordinal)) assemblies[f] = f;
        }
        else if (IsAssemblyFile(path))
        {
            assemblies[path] = path;
        }
        else
        {
            projects = ProjectList.Read(path, problems);
            var missing = new List<ProjectEntry>();
            foreach (var p in projects)
            {
                if (OutputLocator.FindBuilt(p) is { } built) assemblies[p.Path] = built;
                else missing.Add(p);
            }
            if (missing.Count > 0 && askMsBuild)
                foreach (var (project, dll) in await OutputLocator.AskMsBuildAsync(missing, problems, cancel).ConfigureAwait(false))
                    assemblies[project] = dll;
            else
                foreach (var p in missing) problems.Add(new Problem(p.Path, "no built assembly under its bin folder"));
        }

        // In the project order, so the graph's order follows the solution's.
        var files = folder || projects.Count == 0
            ? assemblies.Values.ToList()
            : projects.Where(p => assemblies.ContainsKey(p.Path)).Select(p => assemblies[p.Path]).ToList();
        var read = _reader.Read(files, cancel);
        problems.AddRange(read.Problems);
        // A bin folder holds native libraries beside the managed ones; they are not worth a word.
        if (!folder) problems.AddRange(read.NotAssemblies);
        return new LoadResult(path, read.Graph, projects, assemblies, problems, clock.Elapsed);
    }

    private static bool IsAssemblyFile(string path) =>
        Path.GetExtension(path) is var ext && (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase));
}
