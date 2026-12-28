using Lattice.Core;
using Lattice.Core.Reading;
using Xunit;

namespace Lattice.Tests;

/// <summary>Solutions and projects as files, finding what they built, and opening each kind of input.</summary>
public sealed class ProjectTests
{
    private static readonly string Tests = typeof(ProjectTests).Assembly.Location;
    private static readonly string Core = typeof(TypeGraph).Assembly.Location;

    private static string Csproj(string body = "") => $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{body}</PropertyGroup></Project>""";

    private static string Refs(params string[] includes) =>
        $"""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>{string.Concat(includes.Select(i => $"""<ProjectReference Include="{i}" />"""))}</ItemGroup></Project>""";

    [Fact]
    public void ASlnx_ListsItsProjects_InFoldersOrNot()
    {
        using var dir = new TempDir();
        dir.File("src/A/A.csproj", Csproj());
        dir.File("src/B/B.csproj", Csproj("<AssemblyName>Bee</AssemblyName>"));
        dir.File("tests/T/T.fsproj", Csproj());
        var sln = dir.File("All.slnx", """
            <Solution>
              <Folder Name="/src/">
                <Project Path="src/A/A.csproj" />
                <Project Path="src\B\B.csproj" />
                <File Path="README.md" />
              </Folder>
              <Project Path="tests/T/T.fsproj" />
            </Solution>
            """);
        var projects = ProjectList.Read(sln);
        Assert.Equal(["A", "B", "T"], projects.Select(p => p.Name));
        Assert.Equal(["A", "Bee", "T"], projects.Select(p => p.AssemblyName));
        Assert.All(projects, p => Assert.True(File.Exists(p.Path)));
    }

    [Fact]
    public void ASln_ListsItsProjects_NotItsSolutionFolders()
    {
        using var dir = new TempDir();
        dir.File("src/A/A.csproj", Csproj());
        dir.File("src/B/B.vbproj", Csproj());
        var sln = dir.File("Old.sln", """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "src", "src", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "A", "src\A\A.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            Project("{F184B08F-C81C-45F6-A57F-5ABD9991F28F}") = "B", "src\B\B.vbproj", "{33333333-3333-3333-3333-333333333333}"
            EndProject
            Global
            EndGlobal
            """);
        Assert.Equal(["A", "B"], ProjectList.Read(sln).Select(p => p.Name));
    }

    [Fact]
    public void AProject_BringsWhatItReferences_Transitively_AndOnce()
    {
        using var dir = new TempDir();
        var app = dir.File("App/App.csproj", Refs("../Ui/Ui.csproj", "../Data/Data.csproj", "$(Shared)/X.csproj", "../Gone/Gone.csproj"));
        dir.File("Ui/Ui.csproj", Refs("../Data/Data.csproj"));
        dir.File("Data/Data.csproj", Csproj("<AssemblyName>$(Prefix).Data</AssemblyName>"));
        var problems = new List<Problem>();
        var projects = ProjectList.Read(app, problems);
        Assert.Equal(["App", "Ui", "Data"], projects.Select(p => p.Name));
        Assert.Null(projects[2].AssemblyName); // only MSBuild knows it
        Assert.Contains(problems, p => p.Subject.EndsWith("Gone.csproj", StringComparison.Ordinal));
    }

    [Fact]
    public void TheBuiltAssembly_IsReleaseBeforeDebug_ThenTheNewest_NeverARefAssembly()
    {
        using var dir = new TempDir();
        var proj = dir.File("P/P.csproj", Csproj());
        var entry = ProjectList.Read(proj)[0];
        Assert.Null(OutputLocator.FindBuilt(entry));

        var debug = dir.File("P/bin/Debug/net11.0/P.dll", "x");
        Assert.Equal(debug, OutputLocator.FindBuilt(entry));
        var older = dir.File("P/bin/Release/net10.0/P.dll", "x");
        var rid = dir.File("P/bin/Release/net11.0/win-x64/P.dll", "x");
        var reference = dir.File("P/bin/Release/net11.0/ref/P.dll", "x");
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(rid, DateTime.UtcNow.AddHours(-1));
        File.SetLastWriteTimeUtc(reference, DateTime.UtcNow);
        Assert.Equal(rid, OutputLocator.FindBuilt(entry));

        Assert.Null(OutputLocator.FindBuilt(entry with { AssemblyName = null }));
    }

    [Fact]
    public async Task MsBuild_SaysWhereAProjectsAssemblyGoes()
    {
        var repo = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repo, "HultUI.slnx"))) repo = Path.GetDirectoryName(repo)!;
        var project = Path.Combine(repo, "apps", "Lattice", "Lattice.Core", "Lattice.Core.csproj");
        using var dir = new TempDir();
        var broken = dir.File("Broken/Broken.csproj", "<Project");

        var problems = new List<Problem>();
        var found = await OutputLocator.AskMsBuildAsync(
            [new ProjectEntry("Lattice.Core", project, null), new ProjectEntry("Broken", broken, null)], problems);

        // Built in Release (as CI tests) it is there; built only in Debug, MSBuild still names it.
        Assert.True(found.TryGetValue(project, out var dll)
            ? dll.EndsWith(Path.Combine("Release", "net11.0", "Lattice.Core.dll"), StringComparison.OrdinalIgnoreCase)
            : problems.Any(p => p.Subject == project && p.Message.Contains("Lattice.Core.dll")),
            string.Join("; ", problems.Select(p => p.Message)));
        Assert.Contains(problems, p => p.Subject == broken && p.Message.StartsWith("MSBuild could not say", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASolution_OpensWithItsProjectsBuiltAssemblies()
    {
        using var dir = new TempDir();
        dir.File("Core/Core.csproj", Csproj("<AssemblyName>Lattice.Core</AssemblyName>"));
        dir.File("Tests/Tests.csproj", Csproj("<AssemblyName>Lattice.Tests</AssemblyName>"));
        dir.File("Unbuilt/Unbuilt.csproj", Csproj());
        Directory.CreateDirectory(Path.Combine(dir.Path, "Core/bin/Release/net11.0"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "Tests/bin/Debug/net11.0"));
        File.Copy(Core, Path.Combine(dir.Path, "Core/bin/Release/net11.0/Lattice.Core.dll"));
        File.Copy(Tests, Path.Combine(dir.Path, "Tests/bin/Debug/net11.0/Lattice.Tests.dll"));
        var sln = dir.File("S.slnx", """<Solution><Project Path="Tests/Tests.csproj" /><Project Path="Core/Core.csproj" /><Project Path="Unbuilt/Unbuilt.csproj" /></Solution>""");

        var result = await new Loader().LoadAsync(sln, askMsBuild: false);
        Assert.Equal(["Lattice.Tests", "Lattice.Core"], result.Graph.Assemblies.Select(a => a.Name)); // the solution's order
        Assert.Equal(3, result.Projects.Count);
        Assert.Contains(result.Problems, p => p.Subject.EndsWith("Unbuilt.csproj", StringComparison.Ordinal));
        Assert.False(result.Graph.Find("Lattice.Core", "Lattice.Core.TypeGraph")!.IsExternal);
    }

    [Fact]
    public async Task AFolder_OpensItsAssemblies_QuietAboutNativeOnes()
    {
        using var dir = new TempDir();
        File.Copy(Core, Path.Combine(dir.Path, "Lattice.Core.dll"));
        File.Copy(Tests, Path.Combine(dir.Path, "Lattice.Tests.dll"));
        dir.File("libnative.dll", "native code, not .NET");
        dir.File("readme.txt", "-");

        var result = await new Loader().LoadAsync(dir.Path);
        Assert.Equal(["Lattice.Core", "Lattice.Tests"], result.Graph.Assemblies.Select(a => a.Name));
        Assert.Empty(result.Problems);

        var one = await new Loader().LoadAsync(Path.Combine(dir.Path, "Lattice.Core.dll"));
        Assert.Equal("Lattice.Core", Assert.Single(one.Graph.Assemblies).Name);
        Assert.True(Loader.CanOpen(dir.Path));
        Assert.False(Loader.CanOpen(Path.Combine(dir.Path, "readme.txt")));
    }
}
