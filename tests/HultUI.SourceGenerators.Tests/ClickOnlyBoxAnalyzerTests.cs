using System.Collections.Immutable;
using HultUI.Core.Elements;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace HultUI.SourceGenerators.Tests;

/// <summary>
/// HULTUI004 finds a box that is a button for the mouse alone. The tests that matter most are again the
/// ones asserting silence: a list's rows, a backdrop and a box the app gave the keyboard another way are
/// right as they are.
/// </summary>
public class ClickOnlyBoxAnalyzerTests
{
    // ──── Shapes that must be reported ────

    [Theory]
    [InlineData("var card = Box.New().OnClick(_ => Open());")]
    [InlineData("var card = Flex.Row(gap: 4).Width(20).OnClick(e => { e.StopPropagation = true; Open(); }).Children(Text.New(\"a\"));")]
    [InlineData("var card = Box.New(); card.OnClick(_ => Open());")]
    [InlineData("Action<ClickEvent> open = _ => Open(); Box.New().OnClick(open);")]
    public void ABoxWithAClickHandler_IsReported(string body)
    {
        var d = Assert.Single(Analyze(body));
        Assert.Equal("HULTUI004", d.Id);
        Assert.Contains("Pressable", d.GetMessage());
        Assert.Contains("On<ClickEvent>", d.GetMessage());
        Assert.Equal("OnClick", d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan));
    }

    /// <summary>Another element of the member that is focusable says nothing of this one.</summary>
    [Fact]
    public void AFocusableNeighbour_DoesNotHideIt() =>
        Assert.Single(Analyze("""
            var field = Box.New();
            field.IsFocusable = true;
            var card = Box.New().Pressable(Open);
            var other = Box.New().OnClick(_ => Open());
            """));

    /// <summary>A method that no list makes its rows with.</summary>
    [Fact]
    public void AMethodBesideAListsRows_IsReported() =>
        Assert.Single(AnalyzeInClass("""
            Element List() => VirtualListElement<int>.New().RenderWith((i, _) => Row(i));
            Element Row(int i) => Box.New().OnClick(_ => Open());
            Element Header() => Box.New().OnClick(_ => Open());
            """));

    // ──── Shapes that must stay quiet ────

    [Theory]
    [InlineData("Box.New().Pressable(Open);")]
    [InlineData("Box.New().Pressable(Open).OnClick(_ => Open());")]
    [InlineData("Box.New().OnClick(_ => Open()).Width(20).Pressable(Open);")]
    [InlineData("var card = Box.New().OnClick(_ => Open()); card.Width(20).Pressable(Open);")]
    [InlineData("var card = Box.New().OnClick(_ => Open()); card.IsFocusable = true;")]
    [InlineData("var card = Box.New(); card.IsFocusable = true; card.Width(20).OnClick(_ => Open());")]
    [InlineData("BoxElement card; card = Box.New().OnClick(_ => Open()); card.IsFocusable = true;")]
    public void ABoxWithTheKeyboard_IsNotReported(string body) => Assert.Empty(Analyze(body));

    [Theory]
    [InlineData("Button.New(\"Save\").OnClick(_ => Open());")]
    [InlineData("Text.New(\"Save\").OnClick(_ => Open());")]
    [InlineData("ScrollView.Vertical().OnClick(_ => Open());")]
    [InlineData("Box.New().On<ClickEvent>(_ => Open());")]
    public void WhatIsNoBoxOrNoButton_IsNotReported(string body) => Assert.Empty(Analyze(body));

    /// <summary>A click kept from what is under it: no one presses that.</summary>
    [Theory]
    [InlineData("e => e.StopPropagation = true")]
    [InlineData("e => { e.StopPropagation = true; e.Handled = true; }")]
    [InlineData("_ => { }")]
    public void AHandlerThatOnlyEndsTheClick_IsNotReported(string handler) => Assert.Empty(Analyze($"Box.New().OnClick({handler});"));

    /// <summary>Each row a Tab stop is the mistake <c>Pressable</c> would be there.</summary>
    [Theory]
    [InlineData("Element List() => VirtualListElement<int>.New().RenderWith((i, _) => Box.New().OnClick(_ => Open()));")]
    [InlineData("Element List() => VirtualListElement<int>.New().RenderWith((i, _) => Row(i)); Element Row(int i) => Box.New().OnClick(_ => Open());")]
    [InlineData("Element List() => VirtualListElement<int>.New().RenderWith(Row); Element Row(int i) { var r = Box.New(); r.OnClick(_ => Open()); return r; }")]
    [InlineData("Element List() => VirtualListElement<int>.New().RenderWith((i, _) => Row(i)); Element Row(int i) { if (i == 0) return Folder(i); return i > 5 ? Leaf(i) : Leaf(-i); } "
        + "Element Folder(int i) => Leaf(i).Width(20); BoxElement Leaf(int i) => Box.New().OnClick(_ => Open());")]
    [InlineData("Element List() { return VirtualListElement<int>.New().RenderWith(i => Row(i)); Element Row(int i) => Box.New().OnClick(_ => Open()); }")]
    public void AListsRows_AreNotReported(string members) => Assert.Empty(AnalyzeInClass(members));

    /// <summary>What the rows' method only puts in a row is a button in many places: said once, where it is made.</summary>
    [Fact]
    public void AMethodARowUses_IsReported() =>
        Assert.Single(AnalyzeInClass("""
            Element List() => VirtualListElement<int>.New().RenderWith((i, _) => Row(i));
            Element Row(int i) { var row = Box.New(); row.AddChild(Icon()); return row; }
            Element Icon() => Box.New().OnClick(_ => Open());
            """));

    /// <summary>One of a set whose container has the keys.</summary>
    [Theory]
    [InlineData("Box.New().AccessibleRole(AccessibilityRole.TreeItem).OnClick(_ => Open());", 0)]
    [InlineData("var row = Box.New().OnClick(_ => Open()); row.Role = AccessibilityRole.ListItem;", 0)]
    [InlineData("var tab = Box.New().OnClick(_ => Open()); tab.AccessibleRole(AccessibilityRole.Tab);", 0)]
    [InlineData("Box.New().AccessibleRole(AccessibilityRole.Button).OnClick(_ => Open());", 1)]
    public void AnItemOfASet_IsNotReported(string body, int reported) => Assert.Equal(reported, Analyze(body).Length);

    // ──── Harness ────

    private static ImmutableArray<Diagnostic> Analyze(string body) => AnalyzeInClass($$"""
        public void Run()
        {
        {{body}}
        }
        """);

    private static ImmutableArray<Diagnostic> AnalyzeInClass(string members)
    {
        var source = $$"""
            using System;
            using HultUI.Core.Accessibility;
            using HultUI.Core.Builders;
            using HultUI.Core.Elements;
            using HultUI.Core.Events;

            public class Harness
            {
                {{members}}

                private static void Open() { }
            }
            """;

        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            [CSharpSyntaxTree.ParseText(source)],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        // A snippet that does not compile would analyze to nothing, and every absence asserted above
        // would pass for the wrong reason.
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        return compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ClickOnlyBoxAnalyzer()))
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
    }

    private static readonly PortableExecutableReference[] References =
    [
        MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Element).Assembly.Location),
        .. Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")
            .Select(p => MetadataReference.CreateFromFile(p)),
    ];
}
