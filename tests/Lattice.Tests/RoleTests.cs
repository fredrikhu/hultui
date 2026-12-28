using Lattice.Core;
using Lattice.Core.Reading;
using Lattice.Core.Views;
using Xunit;

namespace Lattice.Tests;

/// <summary>Telling tests, benchmarks and samples from the code (plan 23 §4.10).</summary>
public sealed class RoleTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "solution");

    private static AssemblyInfo Asm(string name, string? path = null, params string[] references) =>
        new(name, path ?? Path.Combine(Root, name + ".dll"), Guid.Empty, new Version(1, 0), 1) { References = references };

    private static string Under(params string[] parts) => Path.Combine([Root, .. parts]);

    [Theory]
    [InlineData("xunit.core", AssemblyRole.Test)]
    [InlineData("xunit.v3.core", AssemblyRole.Test)]
    [InlineData("nunit.framework", AssemblyRole.Test)]
    [InlineData("Microsoft.VisualStudio.TestPlatform.TestFramework", AssemblyRole.Test)]
    [InlineData("TUnit.Core", AssemblyRole.Test)]
    [InlineData("BenchmarkDotNet", AssemblyRole.Benchmark)]
    [InlineData("System.Runtime", AssemblyRole.Code)]
    public void WhatItReferences_SaysWhatItIs(string reference, AssemblyRole role) =>
        Assert.Equal(role, AssemblyRoles.Of(Asm("Contoso", null, "System.Runtime", reference), Root));

    [Fact]
    public void TheFolderBelowTheSolution_SaysWhatItIs()
    {
        Assert.Equal(AssemblyRole.Test, AssemblyRoles.Of(Asm("Smoke", Under("tests", "Smoke", "bin", "Smoke.dll")), Root));
        Assert.Equal(AssemblyRole.Sample, AssemblyRoles.Of(Asm("Verify", Under("Samples", "Verify", "bin", "Verify.dll")), Root));
        Assert.Equal(AssemblyRole.Benchmark, AssemblyRoles.Of(Asm("Speed", Under("benchmarks", "Speed", "bin", "Speed.dll")), Root));
        Assert.Equal(AssemblyRole.Code, AssemblyRoles.Of(Asm("Core", Under("src", "Core", "bin", "Core.dll")), Root));

        // Only below the solution's folder: one above it, or no folder known, says nothing.
        string inSamples = Path.Combine(Path.GetTempPath(), "samples", "solution");
        Assert.Equal(AssemblyRole.Code,
            AssemblyRoles.Of(Asm("Core", Path.Combine(inSamples, "src", "Core", "bin", "Core.dll")), inSamples));
        Assert.Equal(AssemblyRole.Code, AssemblyRoles.Of(Asm("Core", Under("tests", "Core.dll")), Under("tests")));
        Assert.Equal(AssemblyRole.Code, AssemblyRoles.Of(Asm("Core", Under("tests", "Core", "Core.dll")), null));
    }

    [Theory]
    [InlineData("Lattice.Tests", AssemblyRole.Test)]
    [InlineData("HultUI.UiTests", AssemblyRole.Test)]
    [InlineData("Contoso.Test", AssemblyRole.Test)]
    [InlineData("Contoso.Specs", AssemblyRole.Test)]
    [InlineData("Contoso.Benchmarks", AssemblyRole.Benchmark)]
    [InlineData("ParserBenchmarks", AssemblyRole.Benchmark)]
    [InlineData("HultUI.Samples.Fluent", AssemblyRole.Sample)]
    [InlineData("Contoso.Demo", AssemblyRole.Sample)]
    [InlineData("Contoso.Contests", AssemblyRole.Code)]
    [InlineData("Contoso.Testing", AssemblyRole.Code)]
    [InlineData("Latest", AssemblyRole.Code)]
    public void ItsName_SaysWhatItIs(string name, AssemblyRole role) => Assert.Equal(role, AssemblyRoles.Of(Asm(name), Root));

    [Fact]
    public void AnAssemblyRead_KnowsWhatItReferences()
    {
        var graph = new AssemblyReader().Read([typeof(RoleTests).Assembly.Location, typeof(TypeGraph).Assembly.Location]).Graph;
        var tests = graph.Assemblies.Single(a => a.Name == "Lattice.Tests");
        Assert.Contains("xunit.core", tests.References);
        Assert.Contains("Lattice.Core", tests.References);
        Assert.Equal(AssemblyRole.Test, AssemblyRoles.Of(tests, null));
        Assert.Equal(AssemblyRole.Code, AssemblyRoles.Of(graph.Assemblies.Single(a => a.Name == "Lattice.Core"), null));
    }

    [Fact]
    public void TheFirstView_LeavesOutTestsAndSamples_UnlessThereIsNothingElse()
    {
        var graph = ViewTests.Graph(["App|App.Ui.Window", "App.Tests|App.Tests.WindowTests", "App.Samples|App.Samples.Hello"],
            [("App.Tests|App.Tests.WindowTests", "App|App.Ui.Window", RefKind.Calls, 1)]);
        var first = LatticeApp.FirstView(graph);
        Assert.Equal(["asm:App.Samples", "asm:App.Tests"], first.Excluded.Order(StringComparer.Ordinal));
        Assert.All(LatticeView.Build(graph, first).Nodes, n => Assert.Equal("asm:App", n.Container));

        var onlyTests = ViewTests.Graph(["App.Tests|App.Tests.WindowTests"], []);
        Assert.Empty(LatticeApp.FirstView(onlyTests).Excluded);
    }

    [Fact]
    public void ASavedView_LeavesOutATestProjectAddedSince()
    {
        var graph = ViewTests.Graph(["App|App.Ui.Window", "App.Tests|App.Tests.WindowTests"], []);
        var saved = SavedView.From(ViewSettings.Initial(graph), [], graph);
        saved.Assemblies = ["App"];
        Assert.Contains("asm:App.Tests", saved.ToSettings(LatticeApp.FirstView(graph)).Excluded);
    }
}
