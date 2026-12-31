using HultUI.Core.Spelling;
using Xunit;

namespace HultUI.Core.Tests.Spelling;

/// <summary>Which words of a text a spell-checker is asked about (docs/design/SPELL-CHECK.md §3.3).</summary>
public class SpellingWordsTests
{
    private static string Words(string line)
    {
        var found = new List<(int Start, int Length)>();
        SpellingWords.Find(line, found);
        return string.Join(' ', found.Select(f => line.Substring(f.Start, f.Length)));
    }

    [Theory]
    [InlineData("Fix the colour, and test it.", "Fix the colour and test")]
    [InlineData("\"Quoted\" (in brackets), **bold**: done!", "Quoted brackets bold done")]
    [InlineData("a well-known half-finished thing", "well known half finished thing")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("Åsa köper smör på torget", "Åsa köper smör torget")]
    [InlineData("Привет, старый мир", "Привет старый мир")]
    public void ProseIsChecked_WordByWord(string line, string words) => Assert.Equal(words, Words(line));

    [Theory]
    [InlineData("see src/HultUI.Core/Foo.cs there", "see there")]
    [InlineData(@"in C:\Users\me now", "now")]
    [InlineData("mail someone@example.com today", "mail today")]
    [InlineData("https://example.com/recieve works", "works")]
    [InlineData("closes #228 and !41b", "closes and")]
    [InlineData("the snake_case name", "the name")]
    [InlineData("calls Recieve() twice", "calls twice")]
    [InlineData("sets Element.Languge here", "sets here")]
    [InlineData("pass --recieve or key:valeu", "pass")]
    [InlineData("List<strng> and x=abc", "and")]
    [InlineData("in C++ and R&D", "and")]
    [InlineData("about 15ms and version10", "about and")]
    public void PathsAddressesAndCode_AreNot(string line, string words) => Assert.Equal(words, Words(line));

    [Theory]
    [InlineData("the `recieve` call", "the call")]
    [InlineData("run `git comit -m` first", "run first")]
    [InlineData("two `aa` and `bb` here", "two and here")]
    [InlineData("the `opn end is code", "the")]
    [InlineData("a ```fenced word", "")]
    public void WhatIsBetweenBackticks_IsNot(string line, string words) => Assert.Equal(words, Words(line));

    [Theory]
    [InlineData("HultUI and NVDA on iPhone", "and")]
    [InlineData("Skia draws", "Skia draws")]   // may be a name, may be the start of a sentence
    public void ACapitalInsideAWord_IsAName(string line, string words) => Assert.Equal(words, Words(line));

    [Theory]
    [InlineData("it is 5 px or ms", "")]
    [InlineData("the cat", "the cat")]
    public void OneAndTwoLetters_AreTooShort(string line, string words) => Assert.Equal(words, Words(line));

    [Theory]
    [InlineData("Skia's fonts", "Skia fonts")]
    [InlineData("Skia’s fonts", "Skia fonts")]
    [InlineData("don't", "don't")]
    [InlineData("l'homme", "l'homme")]
    [InlineData("the users' own 'quoted' text", "the users own quoted text")]
    [InlineData("it's", "")]
    public void AnApostropheIsPartOfAWord_ButNotTheGenitive(string line, string words) => Assert.Equal(words, Words(line));

    [Theory]
    [InlineData("これは日本語です")]
    [InlineData("这是中文")]
    [InlineData("ภาษาไทย")]
    [InlineData("HultUIを使う")]
    public void ScriptsWithoutSpaces_AreLeftAlone(string line) => Assert.Equal("", Words(line));

    [Fact]
    public void TheEndOfASentence_IsNotADotInAName()
    {
        Assert.Equal("One Two", Words("One. Two"));
        Assert.Equal("", Words("One.Two"));
        Assert.Equal("see below", Words("see below:"));
    }

    [Fact]
    public void AWordIsAskedAbout_ComposedAndPlain()
    {
        Assert.Equal("don't", SpellingWords.Question("don’t"));
        Assert.Equal("smör", SpellingWords.Question("smo\u0308r"));
        Assert.Equal("spelling", SpellingWords.Question("spell\u00ADing"));
        // One word, however it is written.
        Assert.Equal("smo\u0308r spell\u00ADing", Words("smo\u0308r spell\u00ADing"));
    }
}
