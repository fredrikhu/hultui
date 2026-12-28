using Tempo.Core;
using Tempo.Core.Reading;
using Xunit;

namespace Tempo.Tests;

/// <summary>
/// Parameters from BenchmarkDotNet's <c>FullName</c> and the job from its <c>DisplayInfo</c>
/// (TraceRead spike §1): the <c>Parameters</c> field is not escaped, so it is the last resort.
/// </summary>
public sealed class BenchmarkNamesTests
{
    private static List<Parameter> Params(string fullName, string field = "") =>
        BenchmarkNames.Parameters(fullName, "Ns", "Type", "Sum", field);

    [Fact]
    public void QuotedStrings_KeepTheirCommasAmpersandsAndEqualsSigns()
    {
        Assert.Equal([new Parameter("N", "100"), new Parameter("Label", "b c")], Params("Ns.Type.Sum(N: 100, Label: \"b c\")"));
        Assert.Equal([new Parameter("Text", "a, b=c&d"), new Parameter("N", "3")], Params("Ns.Type.Sum(Text: \"a, b=c&d\", N: 3)", "Text=a, b=c&d&N=3"));
        Assert.Equal([new Parameter("Text", "say \"hi\"")], Params("Ns.Type.Sum(Text: \"say \\\"hi\\\"\")"));
    }

    [Fact]
    public void BracketsAndCharacters_AreValuesWhole()
    {
        Assert.Equal([new Parameter("Sizes", "[1, 2, 3]"), new Parameter("C", "','")], Params("Ns.Type.Sum(Sizes: [1, 2, 3], C: ',')"));
        Assert.Equal([new Parameter("Kind", "Dictionary<Int32, String>")], Params("Ns.Type.Sum(Kind: Dictionary<Int32, String>)"));
    }

    [Fact]
    public void AValueWithABareComma_StaysOneValue()
    {
        Assert.Equal([new Parameter("When", "Monday, 1 June"), new Parameter("N", "2")], Params("Ns.Type.Sum(When: Monday, 1 June, N: 2)"));
    }

    [Fact]
    public void AGenericClass_IsFoundByItsPrefix_NotItsFirstParenthesis()
    {
        var p = BenchmarkNames.Parameters("Ns.Box<(Int32, Int32)>.Sum(N: 1)", "Ns", "Box<(Int32, Int32)>", "Sum", "N=1");
        Assert.Equal([new Parameter("N", "1")], p);
    }

    [Fact]
    public void WithoutParentheses_TheParametersFieldIsSplit()
    {
        Assert.Empty(Params("Ns.Type.Sum"));
        Assert.Equal([new Parameter("N", "100"), new Parameter("Label", "a")], Params("Ns.Type.Sum", "N=100&Label=a"));
    }

    [Theory]
    [InlineData("ParamsBench.Sum: ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3) [N=100, Label=a]", true, "ShortRun(IterationCount=3, LaunchCount=1, WarmupCount=3)")]
    [InlineData("ParamsBench.Sum: DefaultJob [Sizes=[1, 2], Label=a]", true, "DefaultJob")]
    [InlineData("ParamsBench.Sum: Job-ABCDEF(Runtime=.NET 11.0)", false, "Job-ABCDEF(Runtime=.NET 11.0)")]
    [InlineData("ParamsBench.'Sum it up': DefaultJob", false, "DefaultJob")]
    [InlineData("", false, null)]
    public void TheJob_IsWhatFollowsTheMethod_WithoutTheParameters(string displayInfo, bool hasParameters, string? job)
    {
        Assert.Equal(job, BenchmarkNames.Job(displayInfo, "ParamsBench", "'Sum it up'", "Sum", hasParameters));
    }

    [Fact]
    public void ADescription_LosesTheQuotesRoundIt()
    {
        Assert.Equal("Sum it up", BenchmarkNames.Title("'Sum it up'", "Sum"));
        Assert.Equal("Sum", BenchmarkNames.Title(null, "Sum"));
        Assert.Equal("Sum", BenchmarkNames.Title("Sum", "Sum"));
    }
}
