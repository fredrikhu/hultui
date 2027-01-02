using HultUI.Core.Elements;
using Xunit;

namespace HultUI.Core.Tests.Elements;

/// <summary>What a text is indented with, by its lines (<see cref="TextIndent.Of"/>).</summary>
public class TextIndentTests
{
    [Theory]
    [InlineData("", null)]
    [InlineData("one line", null)]
    [InlineData("if x:\n    y\n    z\n", "    ")]
    [InlineData("a:\n  - b\n  - c\n    d: e\n", "  ")]
    [InlineData("f() {\n\tg();\n\tif (x) {\n\t\th();\n\t}\n}\n", "\t")]
    [InlineData("class A\n   b\n   c\n      d\nend\n", "   ")]
    // Every line is as far in as the others: nothing says by what.
    [InlineData("        a\n        b\n        c\n", null)]
    // A part of a file, whose first line is well in.
    [InlineData("        if (a)\n        {\n            b();\n        }\n", "    ")]
    // The " * " of a comment is no step of one.
    [InlineData("/*\n * a\n * b\n */\nvoid f()\n{\n    g();\n}\n", "    ")]
    // Blank lines, with and without white space in them, are passed over.
    [InlineData("a\n\n    b\n\n    c\n  \n        d\n", "    ")]
    [InlineData("a\r\n\r\n  b\r\n    c\r\n\r\n", "  ")]
    // Lined up by hand, further than any step.
    [InlineData("call(one,\n                 two,\n                 three)\n  x\n", null)]
    // A stray tab among spaces.
    [InlineData("a\n    b\n    c\n\td\n", "    ")]
    public void TheStepIsTheLinesOwn(string text, string? step) => Assert.Equal(step, TextIndent.Of(text));

    [Theory]
    [InlineData("")]
    [InlineData("\t\t")]
    [InlineData(" \t")]
    [InlineData("--")]
    public void AnIndentIsOneTab_OrSpaces(string step) =>
        Assert.Throws<ArgumentException>(() => new TextAreaElement().Indent = step);
}
