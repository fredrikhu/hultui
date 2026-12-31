using HultUI.Core.Spelling;
using Xunit;

namespace HultUI.Core.Tests.Spelling;

/// <summary>Which dictionaries serve a language (docs/design/SPELL-CHECK.md §3.4).</summary>
public class SpellingLanguagesTests
{
    // What Windows lists with English alone, in short.
    private static readonly string[] English = ["en-029", "en-AU", "en-CA", "en-GB", "en-US", "en-ZA"];

    [Theory]
    [InlineData("en-GB", "en-GB")]
    [InlineData("en-gb", "en-GB")]
    [InlineData("en_GB", "en-GB")]
    [InlineData("en-029", "en-029")]
    public void ItsOwnDictionary_AloneWhenThereIsOne(string tag, string expected) =>
        Assert.Equal([expected], SpellingLanguages.For(tag, English));

    [Theory]
    [InlineData("en-SE")]
    [InlineData("en")]
    public void EnglishWithNoneOfItsOwn_IsRightInAmericanAndInBritish(string tag) =>
        Assert.Equal(["en-US", "en-GB"], SpellingLanguages.For(tag, English));

    [Fact]
    public void APlainEnglishDictionary_ComesAfterThoseTwo()
    {
        // Aspell's "en" is American: it marks "colour".
        Assert.Equal(["en-US", "en-GB"], SpellingLanguages.For("en-SE", ["en", "en-GB", "en-US"]));
        Assert.Equal(["en-GB"], SpellingLanguages.For("en", ["en", "en-GB"]));
        Assert.Equal(["en"], SpellingLanguages.For("en-SE", ["en", "en-AU"]));
    }

    [Fact]
    public void ALanguageThatIsNotThere_HasNone()
    {
        Assert.Empty(SpellingLanguages.For("sv-SE", English));
        Assert.Empty(SpellingLanguages.For("", English));
        Assert.Empty(SpellingLanguages.For("en", []));
        // Not a language that begins alike.
        Assert.Empty(SpellingLanguages.For("e", English));
    }

    [Fact]
    public void ADictionaryWithoutARegion_ServesThemAll() =>
        Assert.Equal(["sv"], SpellingLanguages.For("sv-FI", ["en-US", "sv", "sv-SE"]));

    [Fact]
    public void AnotherRegionsServes_WhenItIsTheOnlyOne() =>
        Assert.Equal(["sv-SE"], SpellingLanguages.For("sv-FI", ["en-US", "sv-SE"]));

    [Fact]
    public void OfManyRegions_TheLanguagesMainOneServes()
    {
        Assert.Equal(["de-DE"], SpellingLanguages.For("de-LI", ["de-AT", "de-CH", "de-DE"]));
        Assert.Equal(["pt-BR", "pt-PT"], SpellingLanguages.For("pt-AO", ["pt-PT", "pt-BR"]));
        // The main one is not there: the first that is.
        Assert.Equal(["de-AT"], SpellingLanguages.For("de-LI", ["de-AT", "de-CH"]));
    }

    [Fact]
    public void AnotherScript_IsAnotherSpelling()
    {
        Assert.Equal(["sr-Latn-RS"], SpellingLanguages.For("sr-Latn-ME", ["sr-Cyrl-RS", "sr-Latn-RS"]));
        Assert.Empty(SpellingLanguages.For("sr-Latn-ME", ["sr-Cyrl-RS"]));
    }

    [Fact]
    public void AUsersLanguages_EachOnceAndInTheirOrder() =>
        Assert.Equal(["sv-SE", "en-US", "en-GB"], SpellingLanguages.ForAll(["sv-SE", "en-SE", "en-US", "ja", "en-GB"], [.. English, "sv-SE"]));
}
